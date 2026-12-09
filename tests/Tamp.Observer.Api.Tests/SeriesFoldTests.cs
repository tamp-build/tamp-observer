using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-165: the one series fold every tier serves the span and operation series with, checked without a database.
/// </summary>
public sealed class SeriesFoldTests
{
    private static long[] Hist(params (long Duration, int Count)[] samples)
    {
        var h = LatencyHistogram.Empty();
        foreach (var (d, n) in samples)
            for (var i = 0; i < n; i++) LatencyHistogram.Observe(h, d);
        return h;
    }

    [Fact]
    public void Rows_fold_into_dense_buckets_with_the_last_taking_the_remainder()
    {
        // 1000 / 3 = width 333: [999, 1000) lies past the third even boundary and folds into the last bucket.
        var fold = new SeriesFold(new TimeWindow(0, 1000), 3);
        fold.Add(0, 1, 0, Hist((10, 1)), 10, bytes: 5);
        fold.Add(700, 1, 0, Hist((100, 1)), 100);
        fold.Add(999, 1, 1, Hist((300, 1)), 300, bytes: 7);
        fold.Add(-50, 2, 0, Hist((10, 2)), 10); // before the start: the first bucket, as every tier clamps

        var series = fold.Series();

        Assert.Equal([0L, 333, 666], series.Select(b => b.StartUnixNano));
        Assert.Equal([3L, 0, 2], series.Select(b => b.Count));
        Assert.Equal([0L, 0, 1], series.Select(b => b.ErrorCount));
        Assert.Equal([5L, 0, 7], series.Select(b => b.Bytes));
        Assert.Equal(300, series[2].P95Nano); // the estimate, bounded by the slowest span the bucket saw
        Assert.Equal((5L, 1L), (fold.Total, fold.TotalErrors));
    }

    [Fact]
    public void Each_bucket_p95_and_the_overall_p95_are_the_bounded_histogram_estimate()
    {
        var fold = new SeriesFold(new TimeWindow(0, 200), 2);
        var early = Hist((1_500_000, 19), (2_100_000, 1));
        var late = Hist((40_000, 10));
        fold.Add(10, 20, 0, early, 2_100_000);
        fold.Add(150, 10, 0, late, 40_000);

        var all = LatencyHistogram.Empty();
        LatencyHistogram.AddInto(all, early);
        LatencyHistogram.AddInto(all, late);
        var series = fold.Series();
        Assert.Equal((long)LatencyHistogram.Percentile(early, 0.95, 2_100_000), series[0].P95Nano);
        Assert.Equal((long)LatencyHistogram.Percentile(late, 0.95, 40_000), series[1].P95Nano);
        Assert.Equal((long)LatencyHistogram.Percentile(all, 0.95, 2_100_000), fold.OverallP95());
    }

    [Fact]
    public void Banded_rows_fold_as_the_same_durations_in_a_histogram_would()
    {
        // DuckDB hands over spans already put in a histogram band; the answer must equal the rollup rows' (TOBS-159).
        var window = new TimeWindow(0, 100);
        var banded = new SeriesFold(window, 1);
        var rolled = new SeriesFold(window, 1);
        foreach (var (duration, n) in new[] { (900L, 3), (5_000L, 4), (70_000L, 2) })
        {
            banded.AddBand(0, LatencyHistogram.Bucketize(duration), n, 1, duration);
            rolled.Add(0, n, 1, Hist((duration, n)), duration);
        }

        Assert.Equal(rolled.Series(), banded.Series());
        Assert.Equal(rolled.OverallP95(), banded.OverallP95());
    }

    [Fact]
    public void An_empty_fold_is_a_dense_series_of_zeros()
    {
        var series = new SeriesFold(new TimeWindow(0, 100), 4).Series();

        Assert.Equal(4, series.Count);
        Assert.All(series, b => Assert.Equal((0L, 0L, 0L, 0L), (b.Count, b.ErrorCount, b.P95Nano, b.Bytes)));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(48, 48)]
    [InlineData(501, SeriesFold.MaxBuckets)]
    public void The_bucket_count_is_clamped(int asked, int folded) =>
        Assert.Equal(folded, new SeriesFold(new TimeWindow(0, 1_000_000), asked).Buckets);

    [Fact]
    public void Operations_fold_per_operation_and_rank_as_the_top_operations()
    {
        var fold = new OperationSeriesFold(new TimeWindow(0, 1000), 4);
        fold.Add("GET /a", 10, 2, 1, Hist((100, 1), (300, 1)), 300);
        fold.Add("GET /a", 800, 1, 0, Hist((200, 1)), 200);
        fold.Add("GET /b", 600, 1, 0, Hist((50, 1)), 50);
        fold.Add("GET /B", 300, 1, 0, Hist((1000, 1)), 1000);

        var top = fold.Top(2);

        Assert.Equal(["GET /a", "GET /B"], top.Select(o => o.Operation)); // a tie breaks ordinally: "B" before "b"
        Assert.Equal((3L, 1L, 300L), (top[0].Count, top[0].ErrorCount, top[0].P95Nano));
        Assert.Equal([2L, 0, 0, 1], top[0].Buckets.Select(b => b.Count));
        Assert.Equal([0L, 250, 500, 750], top[0].Buckets.Select(b => b.StartUnixNano));
        Assert.Equal(3, fold.Top(0).Count); // a non-positive limit is the default
    }
}
