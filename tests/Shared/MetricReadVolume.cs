using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// TOBS-163: the metric reads select in the database only the rows <see cref="MetricReadings"/> uses (each series'
/// newest points, per bucket for a series), so the rows handed to .NET are bounded by series times buckets rather than
/// by points. This holds the synthetic high-volume metric the tiers are checked against, the reference selection in
/// plain C# that the stores' SQL must return row for row, and the shared assertions.
/// </summary>
public static class MetricReadVolume
{
    /// <summary>A gauge and a sum, so both combine rules run over the same series layout.</summary>
    public const string Load = "volume.load";
    public const string Requests = "volume.requests";

    public const int Buckets = 12;

    private static readonly long Second = (long)TimeSpan.FromSeconds(1).TotalNanoseconds;
    private static readonly long Minute = 60 * Second;

    /// <summary>The window the reads are taken over: 30 minutes and an odd 7 ns, so the last bucket takes the remainder
    /// of an uneven division.</summary>
    public static TimeWindow Window { get; } = new(1_800_000_000L * 1_000_000_000L, 1_800_000_000L * 1_000_000_000L + 30 * Minute + 7);

    /// <summary>The generated points, and how many series each metric name has and how many points were stored twice.</summary>
    public sealed record Volume(IReadOnlyList<IngestedMetric> Points, Guid[] Services, int SeriesPerName, int Duplicates);

    /// <summary>
    /// 2 services x 2 environments (one unset) x 3 instances (one the unknown instance) x 4 attribute sets = 48 series
    /// per name, each reporting every 10 s (at its own phase) from 6 minutes before the window to a minute after it:
    /// about 18,600 points. Some series stop mid-window, some start late, some go quiet for longer than the staleness
    /// interval and come back, some report NaN, and some exports are stored twice with a different value.
    /// </summary>
    public static Volume Generate(Guid projectId)
    {
        Guid[] services = [Guid.NewGuid(), Guid.NewGuid()];
        Guid?[] environments = [null, Guid.NewGuid()];
        string[] instances = ["instance-1", "instance-2", Synthetic.UnknownInstance];
        Dictionary<string, string>[] attributeSets =
        [
            [],
            new() { ["route"] = "/a" },
            new() { ["route"] = "/b", ["code"] = "200" },
            new() { ["code"] = "500" },
        ];

        var points = new List<IngestedMetric>();
        var duplicates = 0;
        var (start, end) = (Window.StartUnixNano, Window.EndUnixNano);
        foreach (var name in new[] { Load, Requests })
        {
            var k = 0;
            foreach (var service in services)
                foreach (var environment in environments)
                    foreach (var instance in instances)
                        foreach (var attributes in attributeSets)
                        {
                            var phase = k * 137_000_000L + k; // each series on its own clock, some exactly on a bucket edge
                            var from = k % 11 == 5 ? start + 12 * Minute : start - 6 * Minute;
                            var to = k % 7 == 3 ? start + 10 * Minute : end + Minute;
                            var n = 0;
                            for (var t = from + phase; t < to; t += 10 * Second, n++)
                            {
                                if (k % 13 == 4 && t >= start + 14 * Minute && t < start + 21 * Minute)
                                    continue; // quiet for longer than the staleness interval, then back
                                var value = k % 9 == 2 && n % 37 == 0 ? double.NaN : Math.Round(k * 1.5 + n * 0.125, 3);
                                points.Add(Point(projectId, service, environment, instance, attributes, name, value, t));
                                if (k % 5 == 0 && n % 25 == 0)
                                {
                                    // The same export stored twice, the copy a different value: the series averages them.
                                    points.Add(Point(projectId, service, environment, instance, attributes, name, value + 1, t));
                                    duplicates++;
                                }
                            }
                            k++;
                        }
        }
        return new Volume(points, services, services.Length * environments.Length * instances.Length * attributeSets.Length,
            duplicates);
    }

    private static IngestedMetric Point(Guid projectId, Guid service, Guid? environment, string instance,
        Dictionary<string, string> attributes, string name, double value, long t) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = projectId,
        ServiceId = service,
        EnvironmentId = environment,
        Name = name,
        Kind = name == Requests ? MetricKinds.Sum : MetricKinds.Gauge,
        InstanceId = instance,
        Attributes = new Dictionary<string, string>(attributes),
        Value = value,
        TimeUnixNano = t,
        ReceiptId = "volume",
        ReceivedAt = DateTimeOffset.FromUnixTimeMilliseconds(t / 1_000_000),
    };

    /// <summary>A stored document as the reads see it, its series built as the Postgres floor builds it.</summary>
    public static StoredMetricPoint Stored(IngestedMetric m) => new(
        m.Name, m.ServiceId, m.Value, m.TimeUnixNano, m.Kind,
        MetricReadings.SeriesKey(m.EnvironmentId?.ToString(), m.InstanceId, m.Attributes));

    /// <summary>The points a latest read is taken from, before any selection: those in the window.</summary>
    public static List<StoredMetricPoint> LatestScope(IEnumerable<StoredMetricPoint> points, TimeWindow window) =>
        points.Where(p => p.TimeUnixNano >= window.StartUnixNano && p.TimeUnixNano < window.EndUnixNano).ToList();

    /// <summary>The points a series read is taken from, before any selection: those in the window and the staleness
    /// interval before it.</summary>
    public static List<StoredMetricPoint> SeriesScope(IEnumerable<StoredMetricPoint> points, TimeWindow window) =>
        points
            .Where(p => p.TimeUnixNano >= window.StartUnixNano - MetricReadings.StalenessNano && p.TimeUnixNano < window.EndUnixNano)
            .ToList();

    /// <summary>The rows a latest read selects: per name and series, the points at its newest instant in the window.</summary>
    public static List<StoredMetricPoint> LatestSelection(IEnumerable<StoredMetricPoint> points, TimeWindow window) =>
        LatestScope(points, window)
            .GroupBy(p => (p.Name, p.ServiceId, p.Series))
            .SelectMany(Newest)
            .ToList();

    /// <summary>The rows a series read selects from one metric's points (already filtered to the service asked for): per
    /// series, the finite points at its newest finite instant in each bucket and in the staleness interval before the
    /// window.</summary>
    public static List<StoredMetricPoint> SeriesSelection(IEnumerable<StoredMetricPoint> points, TimeWindow window, int buckets)
    {
        var (count, width) = MetricReadings.Bucketing(window, buckets);
        return SeriesScope(points, window)
            .Where(p => double.IsFinite(p.Value))
            .GroupBy(p => (p.ServiceId, p.Series,
                Bucket: p.TimeUnixNano < window.StartUnixNano ? -1 : Math.Min((p.TimeUnixNano - window.StartUnixNano) / width, count - 1)))
            .SelectMany(Newest)
            .ToList();
    }

    private static IEnumerable<StoredMetricPoint> Newest(IEnumerable<StoredMetricPoint> group)
    {
        var all = group.ToList();
        var newest = all.Max(p => p.TimeUnixNano);
        return all.Where(p => p.TimeUnixNano == newest);
    }

    /// <summary>
    /// Asserts a tier's metric reads over a seeded <see cref="Volume"/>: the rows it selects are exactly the reference
    /// selection (so bounded by series times buckets, not points), and the readings are the ones the reducer gives over
    /// every point in scope.
    /// </summary>
    public static async Task AssertBoundedAndExactAsync(
        IObservabilityStore reads, Guid projectId, Volume volume,
        Func<TimeWindow, Task<List<StoredMetricPoint>>> latestRows,
        Func<string, TimeWindow, int, Guid?, Task<List<StoredMetricPoint>>> seriesRows)
    {
        var all = volume.Points.Select(Stored).ToList();

        var latest = await latestRows(Window);
        AssertSameRows(LatestSelection(all, Window), latest);
        Assert.True(latest.Count <= 2 * volume.SeriesPerName + volume.Duplicates,
            $"latest read {latest.Count} rows for {2 * volume.SeriesPerName} series");
        Assert.True(latest.Count * 50 < all.Count, $"latest read {latest.Count} of {all.Count} points");
        Assert.Equal(MetricReadings.Latest(LatestScope(all, Window)), await reads.GetLatestMetricsAsync(projectId, Window));

        foreach (var name in new[] { Load, Requests })
            foreach (var service in new Guid?[] { null, volume.Services[0] })
            {
                var scoped = all.Where(p => p.Name == name && (service is null || p.ServiceId == service)).ToList();
                var series = service is null ? volume.SeriesPerName : volume.SeriesPerName / volume.Services.Length;

                var rows = await seriesRows(name, Window, Buckets, service);
                AssertSameRows(SeriesSelection(scoped, Window, Buckets), rows);
                Assert.True(rows.Count <= series * (Buckets + 1) + volume.Duplicates,
                    $"{name} series read {rows.Count} rows for {series} series x {Buckets + 1} buckets");
                Assert.True(rows.Count * 4 < scoped.Count, $"{name} series read {rows.Count} of {scoped.Count} points");
                Assert.Equal(
                    MetricReadings.Series(SeriesScope(scoped, Window), Window, Buckets),
                    await reads.GetMetricSeriesAsync(projectId, name, Window, Buckets, service));
            }

        // Other bucketings split the window elsewhere: one bucket, more buckets than points per series, an uneven count.
        foreach (var buckets in new[] { 1, 7, 500 })
        {
            var scoped = all.Where(p => p.Name == Requests).ToList();
            AssertSameRows(SeriesSelection(scoped, Window, buckets), await seriesRows(Requests, Window, buckets, null));
            Assert.Equal(
                MetricReadings.Series(SeriesScope(scoped, Window), Window, buckets),
                await reads.GetMetricSeriesAsync(projectId, Requests, Window, buckets));
        }
    }

    private static void AssertSameRows(List<StoredMetricPoint> expected, List<StoredMetricPoint> actual)
    {
        static List<StoredMetricPoint> Ordered(IEnumerable<StoredMetricPoint> rows) => rows
            .OrderBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.ServiceId).ThenBy(p => p.Series, StringComparer.Ordinal)
            .ThenBy(p => p.TimeUnixNano).ThenBy(p => p.Value).ToList();
        Assert.Equal(Ordered(expected), Ordered(actual));
    }
}
