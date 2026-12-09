using System.Text.Json;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>One stored metric point as the metric reads need it (TOBS-155). A null or unknown
/// <paramref name="Kind"/> (a point stored before the kind was recorded) reads as a gauge. <paramref name="Series"/>
/// names the time series the point belongs to within its service (TOBS-158): build it with
/// <see cref="MetricReadings.SeriesKey"/>, which a tier only ever compares with keys it built itself.</summary>
public readonly record struct StoredMetricPoint(
    string Name, Guid ServiceId, double Value, long TimeUnixNano, string? Kind, string Series = "");

/// <summary>
/// The one definition of a metric reading (TOBS-155, TOBS-158), shared by every tier that serves
/// <see cref="IObservabilityStore.GetLatestMetricsAsync"/> and <see cref="IObservabilityStore.GetMetricSeriesAsync"/>,
/// so the tiers cannot pick different values out of the same rows. Pure and unit tested without a database.
/// <para>
/// A metric is made of time series: one per service, environment, instance (<c>service.instance.id</c>) and data
/// point attribute set, each a run of points over time. A reading is taken at one instant: the newest timestamp in
/// scope (the service's newest point in the window for the latest read, the newest point in the bucket for a series).
/// It combines the latest point of every series that is live at that instant, so instances and services that report
/// at different times all count, not only whichever reported last. A series is live when its latest point at or
/// before the instant is at most <see cref="Staleness"/> older than it: an instance that stopped reporting drops out
/// of readings taken after that, rather than counting forever with its last value. Points that tie within one series
/// (the same export delivered twice) are averaged, so a redelivery cannot double a counter.
/// </para>
/// <para>
/// The series' points are combined by the metric's kind. A <see cref="MetricKinds.Sum"/> (counter or up/down counter)
/// is additive across attribute sets and instances by definition, so they are added: the total. A
/// <see cref="MetricKinds.Gauge"/> is averaged: a gauge's series need not partition anything (per-core utilization,
/// per-disk temperature), so adding them can invent a value no part ever had, while the mean stays within the range
/// of what was reported and keeps the gauge's unit and scale. Points of both kinds (one name sent as different types)
/// are averaged. Values are added in ascending order, so the floating-point result does not depend on row order either.
/// </para>
/// <para>
/// Non-finite points (NaN, +/-Infinity) are left out of a reading whenever a finite point is in it. The latest read
/// reports a non-finite value only when every live series' latest point is non-finite (TOBS-149); a series skips
/// non-finite points entirely, and a bucket with no finite point reads null, not 0.
/// </para>
/// <para>
/// Both reductions only ever use each series' newest points in scope (TOBS-163): <see cref="Latest"/> the points at
/// the series' newest instant in the window, <see cref="Series"/> the finite points at the series' newest finite
/// instant in each bucket (<see cref="Bucketing"/>) and before the window. A store therefore selects just those rows
/// in the database, every point tied at that instant included, and passes them here: the answer is the same as from
/// every point, and the rows read are bounded by series times buckets rather than by points. The store's grouping may
/// be finer than <see cref="SeriesKey"/> (rows of one series split over several groups only add rows), never coarser.
/// </para>
/// </summary>
public static class MetricReadings
{
    /// <summary>
    /// How long a series stays live after its latest point (TOBS-158): five minutes, the lookback Prometheus applies to
    /// an instant query, and five times the OpenTelemetry SDKs' default 60 s export interval, so a live instance always
    /// has a point inside it. A sender exporting less often than this counts only in readings taken within five
    /// minutes of its last point.
    /// </summary>
    public static readonly TimeSpan Staleness = TimeSpan.FromMinutes(5);

    /// <summary><see cref="Staleness"/> in Unix nanoseconds, the unit the points are stamped in.</summary>
    public static long StalenessNano => Staleness.Ticks * 100;

    /// <summary>
    /// The series a stored point belongs to within its metric and service (TOBS-158): the environment and instance it
    /// was reported from and its data point attributes, as one canonical string. Attribute order does not matter, and
    /// the encoding is unambiguous whatever the keys and values contain. Every point with no
    /// <c>service.instance.id</c> shares the unknown instance, so such senders can only be told apart by environment
    /// and attributes.
    /// </summary>
    public static string SeriesKey(string? environmentId, string? instanceId, IEnumerable<KeyValuePair<string, string>>? attributes)
    {
        var parts = new List<string?> { environmentId, instanceId };
        if (attributes is not null)
            foreach (var (key, value) in attributes.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                parts.Add(key);
                parts.Add(value);
            }
        return JsonSerializer.Serialize(parts);
    }

    /// <summary>The latest reading per (name, service): the latest point of each of its series live at the service's
    /// newest point in scope, combined by <see cref="Combine"/>. Ordered by name, then service id.</summary>
    public static IReadOnlyList<MetricLatest> Latest(IEnumerable<StoredMetricPoint> points)
    {
        // Per (name, service), each series' newest point(s).
        var groups = new Dictionary<(string Name, Guid ServiceId), Dictionary<string, (long T, List<StoredMetricPoint> At)>>();
        foreach (var p in points)
        {
            if (!groups.TryGetValue((p.Name, p.ServiceId), out var series))
                groups[(p.Name, p.ServiceId)] = series = new Dictionary<string, (long, List<StoredMetricPoint>)>(StringComparer.Ordinal);
            if (!series.TryGetValue(p.Series, out var cur) || p.TimeUnixNano > cur.T)
                series[p.Series] = (p.TimeUnixNano, [p]);
            else if (p.TimeUnixNano == cur.T)
                cur.At.Add(p);
        }

        var stale = StalenessNano;
        return groups
            .Select(g =>
            {
                var at = g.Value.Values.Max(s => s.T);
                var live = g.Value.Values.Where(s => at - s.T <= stale).Select(s => Collapse(s.At)).ToList();
                var (value, kind, count) = Combine(live);
                return new MetricLatest(g.Key.Name, g.Key.ServiceId, value, at, kind, count);
            })
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .ThenBy(m => m.ServiceId)
            .ToList();
    }

    /// <summary>
    /// Dense buckets over the window: each one the reading at the newest finite point in it, combining the latest
    /// finite point of every series (of every service passed in) live at that instant by <see cref="Combine"/>, or null
    /// when the bucket holds no finite point. The points are expected to be one metric name, filtered to the service
    /// when one is asked for. Points older than the window start only carry a series into the first readings: a store
    /// passes the <see cref="Staleness"/> before the window too, so the first buckets count every live instance.
    /// </summary>
    public static IReadOnlyList<MetricBucket> Series(IEnumerable<StoredMetricPoint> points, TimeWindow window, int buckets)
    {
        (buckets, var width) = Bucketing(window, buckets);
        var at = new long?[buckets];
        var bySeries = new Dictionary<(Guid ServiceId, string Series), List<StoredMetricPoint>>();
        foreach (var p in points)
        {
            // A non-finite point has no place on a chart (TOBS-149).
            if (!double.IsFinite(p.Value))
                continue;
            if (!bySeries.TryGetValue((p.ServiceId, p.Series), out var run))
                bySeries[(p.ServiceId, p.Series)] = run = [];
            run.Add(p);
            if (p.TimeUnixNano < window.StartUnixNano)
                continue;
            var b = (int)Math.Clamp((p.TimeUnixNano - window.StartUnixNano) / width, 0, buckets - 1);
            if (at[b] is not { } t || p.TimeUnixNano > t)
                at[b] = p.TimeUnixNano;
        }

        // Each series ordered by time, so the latest point at or before an instant is a binary search away.
        var runs = bySeries.Values.Select(r => r.OrderBy(p => p.TimeUnixNano).ToArray()).ToList();
        var stale = StalenessNano;
        var series = new List<MetricBucket>(buckets);
        for (var i = 0; i < buckets; i++)
        {
            double? value = null;
            if (at[i] is { } instant)
            {
                var live = new List<StoredMetricPoint>();
                foreach (var run in runs)
                    if (LatestAtOrBefore(run, instant) is { } latest && instant - latest[0].TimeUnixNano <= stale)
                        live.Add(Collapse(latest));
                value = Combine(live).Value;
            }
            series.Add(new MetricBucket(window.StartUnixNano + (long)i * width, value));
        }
        return series;
    }

    /// <summary>
    /// How <see cref="Series"/> divides a window: the bucket count clamped to 1..500, each bucket
    /// <c>WidthNano</c> wide (at least 1 ns), a point at <c>t</c> in bucket <c>(t - start) / WidthNano</c> and the
    /// remainder of an uneven division in the last bucket. A store that selects rows per bucket (TOBS-163) buckets them
    /// with this, so it splits the window exactly where the reduction does.
    /// </summary>
    public static (int Buckets, long WidthNano) Bucketing(TimeWindow window, int buckets)
    {
        buckets = Math.Clamp(buckets, 1, 500);
        return (buckets, Math.Max(1, (window.EndUnixNano - window.StartUnixNano) / buckets));
    }

    /// <summary>
    /// Combines the points a reading takes, one per live series (see the type's remarks): the finite ones when there
    /// are any, otherwise all of them; added for a sum, averaged for a gauge. Returns the value, the kind whose rule
    /// applied and how many points went into it.
    /// </summary>
    public static (double Value, string Kind, int Points) Combine(IReadOnlyCollection<StoredMetricPoint> points)
    {
        if (points.Count == 0)
            throw new ArgumentException("A reading needs at least one point.", nameof(points));

        var finite = points.Where(p => double.IsFinite(p.Value)).ToList();
        var used = finite.Count > 0 ? finite : [.. points];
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

        return (Mean(values), kind, values.Length);
    }

    // The points of one series that share its latest instant, as the one point the series contributes. A series has
    // one point per instant unless the same export was stored twice, so they are averaged whatever the kind: a
    // redelivered counter reads once, not twice. Finite points win over non-finite ones, as in Combine.
    private static StoredMetricPoint Collapse(IReadOnlyList<StoredMetricPoint> tied)
    {
        if (tied.Count == 1)
            return tied[0];
        var finite = tied.Where(p => double.IsFinite(p.Value)).Select(p => p.Value).Order().ToArray();
        double value;
        if (finite.Length > 0)
            value = Mean(finite);
        else
        {
            value = 0.0;
            foreach (var v in tied.Select(p => p.Value).Order()) value += v;
        }
        var kind = tied.All(p => p.Kind == MetricKinds.Sum) ? MetricKinds.Sum : MetricKinds.Gauge;
        return tied[0] with { Value = value, Kind = kind };
    }

    // The mean of finite values sorted ascending, as an offset from the smallest: exact when every value is the same
    // (0.1 three times reads 0.1, not 0.10000000000000002), and it cannot overflow where the plain sum of large values
    // would.
    private static double Mean(double[] ascending)
    {
        var pivot = ascending[0];
        var offset = 0.0;
        foreach (var v in ascending) offset += v - pivot;
        return pivot + offset / ascending.Length;
    }

    // The points of a time-ordered run at its latest instant not after `instant`, or null when it has none by then.
    private static List<StoredMetricPoint>? LatestAtOrBefore(StoredMetricPoint[] run, long instant)
    {
        int lo = 0, hi = run.Length - 1, found = -1;
        while (lo <= hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (run[mid].TimeUnixNano <= instant) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (found < 0)
            return null;
        var t = run[found].TimeUnixNano;
        var tied = new List<StoredMetricPoint> { run[found] };
        for (var j = found - 1; j >= 0 && run[j].TimeUnixNano == t; j--)
            tied.Add(run[j]);
        return tied;
    }
}
