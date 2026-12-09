using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>One stored metric point as the metric reads need it (TOBS-155). A null or unknown
/// <paramref name="Kind"/> (a point stored before the kind was recorded) reads as a gauge.</summary>
public readonly record struct StoredMetricPoint(string Name, Guid ServiceId, double Value, long TimeUnixNano, string? Kind);

/// <summary>
/// The one definition of a metric reading (TOBS-155), shared by every tier that serves
/// <see cref="IObservabilityStore.GetLatestMetricsAsync"/> and <see cref="IObservabilityStore.GetMetricSeriesAsync"/>,
/// so the tiers cannot pick different values out of the same rows. Pure and unit tested without a database.
/// <para>
/// A reading is taken at one instant: the newest timestamp in scope (the window for the latest read, the bucket for a
/// series). Every point at that instant is combined, never one picked by row order. An SDK stamps every attribute set
/// of a metric with the same collection time, so a metric with several attribute sets always ties there, and which
/// row a store returned first was what decided the value before.
/// </para>
/// <para>
/// The points are combined by the metric's kind. A <see cref="MetricKinds.Sum"/> (counter or up/down counter) is
/// additive across attribute sets by definition, so they are added: the total. A <see cref="MetricKinds.Gauge"/> is
/// averaged: a gauge's attribute sets need not partition anything (per-core utilization, per-disk temperature), so
/// adding them can invent a value no part ever had, while the mean stays within the range of what was reported and
/// keeps the gauge's unit and scale. Points of both kinds at one instant (one name sent as different types) are
/// averaged. Values are added in ascending order, so the floating-point result does not depend on row order either.
/// </para>
/// <para>
/// Non-finite points (NaN, +/-Infinity) are left out of a reading whenever a finite point shares its instant. The
/// latest read reports a non-finite value only when every point at the newest instant is non-finite (TOBS-149); a
/// series skips non-finite points entirely, and a bucket with no finite point reads null, not 0.
/// </para>
/// </summary>
public static class MetricReadings
{
    /// <summary>The latest reading per (name, service): the points at the newest timestamp of each, combined by
    /// <see cref="Combine"/>. Ordered by name, then service id.</summary>
    public static IReadOnlyList<MetricLatest> Latest(IEnumerable<StoredMetricPoint> points)
    {
        var newest = new Dictionary<(string Name, Guid ServiceId), (long T, List<StoredMetricPoint> At)>();
        foreach (var p in points)
        {
            var key = (p.Name, p.ServiceId);
            if (!newest.TryGetValue(key, out var cur) || p.TimeUnixNano > cur.T)
                newest[key] = (p.TimeUnixNano, [p]);
            else if (p.TimeUnixNano == cur.T)
                cur.At.Add(p);
        }
        return newest
            .Select(kv =>
            {
                var (value, kind, count) = Combine(kv.Value.At);
                return new MetricLatest(kv.Key.Name, kv.Key.ServiceId, value, kv.Value.T, kind, count);
            })
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .ThenBy(m => m.ServiceId)
            .ToList();
    }

    /// <summary>Dense buckets over the window: each one the finite points at the newest timestamp in it, combined by
    /// <see cref="Combine"/>, or null when the bucket holds no finite point. The points are expected to be one metric
    /// name, already filtered to the window (and service, when one is asked for).</summary>
    public static IReadOnlyList<MetricBucket> Series(IEnumerable<StoredMetricPoint> points, TimeWindow window, int buckets)
    {
        buckets = Math.Clamp(buckets, 1, 500);
        var width = Math.Max(1, (window.EndUnixNano - window.StartUnixNano) / buckets);
        var at = new long[buckets];
        var tied = new List<StoredMetricPoint>?[buckets];
        foreach (var p in points)
        {
            // A non-finite point has no place on a chart (TOBS-149).
            if (!double.IsFinite(p.Value))
                continue;
            var b = (int)Math.Clamp((p.TimeUnixNano - window.StartUnixNano) / width, 0, buckets - 1);
            if (tied[b] is null || p.TimeUnixNano > at[b])
            {
                tied[b] = [p];
                at[b] = p.TimeUnixNano;
            }
            else if (p.TimeUnixNano == at[b])
                tied[b]!.Add(p);
        }
        var series = new List<MetricBucket>(buckets);
        for (var i = 0; i < buckets; i++)
            series.Add(new MetricBucket(window.StartUnixNano + (long)i * width, tied[i] is { } t ? Combine(t).Value : null));
        return series;
    }

    /// <summary>
    /// Combines the points of one metric that share an instant (see the type's remarks): the finite ones when there
    /// are any, otherwise all of them; added for a sum, averaged for a gauge. Returns the value, the kind whose rule
    /// applied and how many points went into it.
    /// </summary>
    public static (double Value, string Kind, int Points) Combine(IReadOnlyCollection<StoredMetricPoint> atInstant)
    {
        if (atInstant.Count == 0)
            throw new ArgumentException("A reading needs at least one point.", nameof(atInstant));

        var finite = atInstant.Where(p => double.IsFinite(p.Value)).ToList();
        var used = finite.Count > 0 ? finite : [.. atInstant];
        var kind = used.All(p => p.Kind == MetricKinds.Sum) ? MetricKinds.Sum : MetricKinds.Gauge;
        var values = used.Select(p => p.Value).Order().ToArray();

        if (finite.Count == 0)
        {
            // Only non-finite values: IEEE arithmetic gives an order-free answer (NaN if any NaN or both infinities,
            // otherwise the one infinity), and the mean of infinities is the same infinity.
            var total = 0.0;
            foreach (var v in values) total += v;
            return (total, kind, values.Length);
        }

        if (kind == MetricKinds.Sum)
        {
            var sum = 0.0;
            foreach (var v in values) sum += v;
            return (sum, kind, values.Length);
        }

        // The mean as an offset from the smallest value: exact when every value is the same (0.1 three times reads
        // 0.1, not 0.10000000000000002), and it cannot overflow where the plain sum of large values would.
        var pivot = values[0];
        var offset = 0.0;
        foreach (var v in values) offset += v - pivot;
        return (pivot + offset / values.Length, kind, values.Length);
    }
}
