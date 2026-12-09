using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-163: the tiers hand <see cref="MetricReadings"/> only each series' newest points (per bucket for a series
/// read), selected in the database. That is only sound if the reducer gives the same answer from that selection as from
/// every point, whatever the window, bucketing, ties, gaps and non-finite values. These check it against the reference
/// selection the store tests hold the SQL to, row for row.
/// </summary>
public sealed class MetricReadingsSelectionTests
{
    private static readonly long Minute = (long)TimeSpan.FromMinutes(1).TotalNanoseconds;

    [Fact]
    public void The_high_volume_metric_reads_the_same_from_its_selection()
    {
        var volume = MetricReadVolume.Generate(Guid.NewGuid());
        var all = volume.Points.Select(MetricReadVolume.Stored).ToList();
        var window = MetricReadVolume.Window;

        Assert.Equal(
            MetricReadings.Latest(MetricReadVolume.LatestScope(all, window)),
            MetricReadings.Latest(MetricReadVolume.LatestSelection(all, window)));
        foreach (var name in new[] { MetricReadVolume.Load, MetricReadVolume.Requests })
            foreach (var buckets in new[] { 0, 1, 7, MetricReadVolume.Buckets, 500, 1000 })
            {
                var scoped = all.Where(p => p.Name == name).ToList();
                Assert.Equal(
                    MetricReadings.Series(MetricReadVolume.SeriesScope(scoped, window), window, buckets),
                    MetricReadings.Series(MetricReadVolume.SeriesSelection(scoped, window, buckets), window, buckets));
            }
    }

    [Fact]
    public void Random_metrics_read_the_same_from_their_selection()
    {
        var random = new Random(163);
        Guid[] services = [Guid.NewGuid(), Guid.NewGuid()];
        string[] series = ["a", "b", "c", "d"];
        double[] odd = [double.NaN, double.PositiveInfinity, double.NegativeInfinity];
        for (var run = 0; run < 400; run++)
        {
            // A window of a few staleness intervals, points around it on a coarse clock so ties and bucket edges are common.
            var start = random.Next(0, 3) * Minute;
            var window = new TimeWindow(start, start + random.Next(1, 25) * Minute + random.Next(0, 3));
            var points = Enumerable.Range(0, random.Next(0, 60)).Select(_ => new StoredMetricPoint(
                    random.Next(2) == 0 ? "m" : "n",
                    services[random.Next(services.Length)],
                    random.Next(10) == 0 ? odd[random.Next(odd.Length)] : random.Next(0, 8) * 0.5,
                    start - 7 * Minute + random.Next(0, 40) * (Minute / 2),
                    random.Next(3) switch { 0 => MetricKinds.Sum, 1 => MetricKinds.Gauge, _ => null },
                    series[random.Next(series.Length)]))
                .ToList();
            var buckets = random.Next(0, 12);

            Assert.Equal(
                MetricReadings.Latest(MetricReadVolume.LatestScope(points, window)),
                MetricReadings.Latest(MetricReadVolume.LatestSelection(points, window)));
            foreach (var name in new[] { "m", "n" })
                foreach (var service in new Guid?[] { null, services[0] })
                {
                    var scoped = points.Where(p => p.Name == name && (service is null || p.ServiceId == service)).ToList();
                    Assert.Equal(
                        MetricReadings.Series(MetricReadVolume.SeriesScope(scoped, window), window, buckets),
                        MetricReadings.Series(MetricReadVolume.SeriesSelection(scoped, window, buckets), window, buckets));
                }
        }
    }

    [Fact]
    public void The_selection_is_one_row_per_series_and_bucket_not_one_per_point()
    {
        var volume = MetricReadVolume.Generate(Guid.NewGuid());
        var all = volume.Points.Select(MetricReadVolume.Stored).ToList();
        var window = MetricReadVolume.Window;

        Assert.InRange(MetricReadVolume.LatestSelection(all, window).Count, 1, 2 * volume.SeriesPerName + volume.Duplicates);
        var load = all.Where(p => p.Name == MetricReadVolume.Load).ToList();
        Assert.InRange(
            MetricReadVolume.SeriesSelection(load, window, MetricReadVolume.Buckets).Count,
            1, volume.SeriesPerName * (MetricReadVolume.Buckets + 1) + volume.Duplicates);
        Assert.True(load.Count > 9_000, $"only {load.Count} points generated");
    }
}
