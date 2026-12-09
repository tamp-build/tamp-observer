using Tamp.Observer.Evaluator;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// The raw-bucket wait and the metric signal the accumulator folds into the signal rollup (TOBS-33). The wait is
/// what the health page charts as freshness and raw-bucket lag, so the edge cases that would draw a false wait
/// (an unknown admit time, a clock that puts admission before receipt) are pinned here.
/// </summary>
public sealed class RollupAccumulatorTests
{
    private const long Sec = 1_000_000_000L;
    private static readonly Guid P = Guid.NewGuid();
    private static readonly Guid S = Guid.NewGuid();

    [Fact]
    public void Wait_is_admitted_minus_received_with_the_longest_kept()
    {
        var a = new RollupAccumulator();
        a.AddSpan(P, S, "op", 60 * Sec, 1000, isError: false, null, null, receivedAtNano: 100 * Sec, admittedAtNano: 102 * Sec);
        a.AddLog(P, S, 61 * Sec, isError: true, null, null, receivedAtNano: 100 * Sec, admittedAtNano: 107 * Sec);

        var span = Assert.Single(a.Build().Signals, r => r.Signal == "span");
        Assert.Equal(1, span.AdmitHist!.Sum());
        Assert.Equal(2 * Sec, span.AdmitMaxNano);
        var log = Assert.Single(a.Build().Signals, r => r.Signal == "log");
        Assert.Equal(7 * Sec, log.AdmitMaxNano);
        Assert.Equal(1, log.ErrorCount);
    }

    [Fact]
    public void No_wait_is_recorded_without_an_admit_time_and_skew_clamps_to_zero()
    {
        var a = new RollupAccumulator();
        a.AddSpan(P, S, "op", 0, 1000, false, null, null, receivedAtNano: 10 * Sec); // the backfill shape
        a.AddLog(P, S, 0, false, null, null, receivedAtNano: 10 * Sec, admittedAtNano: 9 * Sec); // clock skew

        var rows = a.Build().Signals;
        Assert.Equal(0, rows.Single(r => r.Signal == "span").AdmitHist!.Sum());
        var log = rows.Single(r => r.Signal == "log");
        Assert.Equal(1, log.AdmitHist![0]); // a zero wait, not a negative one
        Assert.Equal(0, log.AdmitMaxNano);
    }

    [Fact]
    public void The_slowest_span_is_kept_per_signal_and_operation_bucket()
    {
        // TOBS-143: the maximum that bounds a percentile read from the histogram.
        var a = new RollupAccumulator();
        a.AddSpan(P, S, "op", 1 * Sec, 9_000_000, false, null, null, 0);
        a.AddSpan(P, S, "op", 2 * Sec, 5_000_000, false, null, null, 0);
        a.AddSpan(P, S, "other", 3 * Sec, 12_000_000, false, null, null, 0);
        a.AddSpan(P, S, "op", 70 * Sec, 1_000, false, null, null, 0); // the next bucket
        a.AddLog(P, S, 4 * Sec, false, null, null, 0);                 // logs carry no latency

        var delta = a.Build();
        Assert.Equal([12_000_000L, 1_000], delta.Signals.Where(r => r.Signal == "span").OrderBy(r => r.BucketStart).Select(r => r.LatMaxNano));
        Assert.Equal(0, delta.Signals.Single(r => r.Signal == "log").LatMaxNano);
        Assert.Equal(9_000_000, delta.Operations.Single(o => o.Operation == "op" && o.BucketStart == 0).LatMaxNano);
        Assert.Equal(12_000_000, delta.Operations.Single(o => o.Operation == "other").LatMaxNano);
    }

    [Theory]
    [InlineData(1, 50, 1)]
    [InlineData(1, 99, 1)]
    [InlineData(2, 50, 1)]   // ceil(1.0)
    [InlineData(4, 50, 2)]
    [InlineData(5, 50, 3)]   // ceil(2.5)
    [InlineData(20, 95, 19)] // exactly 19: no floating-point step to land on 19.000000000000004 and round to 20
    [InlineData(21, 95, 20)] // ceil(19.95)
    [InlineData(100, 99, 99)]
    [InlineData(101, 99, 100)]
    [InlineData(0, 50, 0)]
    public void Nearest_rank_is_exact_integer_arithmetic(long count, int percent, long rank) =>
        Assert.Equal(rank, Tamp.Observer.Storage.Abstractions.NearestRank.Rank(count, percent));

    [Fact]
    public void Nearest_rank_picks_an_observed_value()
    {
        long[] sorted = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100];
        Assert.Equal(50, Tamp.Observer.Storage.Abstractions.NearestRank.Of(sorted, 50));
        Assert.Equal(100, Tamp.Observer.Storage.Abstractions.NearestRank.Of(sorted, 95));
        Assert.Equal(100, Tamp.Observer.Storage.Abstractions.NearestRank.Of(sorted, 99));
        Assert.Equal(0, Tamp.Observer.Storage.Abstractions.NearestRank.Of([], 50));
    }

    [Fact]
    public void Metric_points_count_into_their_own_signal_bucket()
    {
        var a = new RollupAccumulator();
        a.AddMetric(P, S, 30 * Sec, receivedAtNano: 31 * Sec, admittedAtNano: 32 * Sec);
        a.AddMetric(P, S, 45 * Sec, receivedAtNano: 46 * Sec, admittedAtNano: 46 * Sec);
        a.AddMetric(P, S, 75 * Sec, receivedAtNano: 76 * Sec);

        var metric = a.Build().Signals.Where(r => r.Signal == "metric").OrderBy(r => r.BucketStart).ToList();
        Assert.Equal(2, metric.Count);
        Assert.Equal((0L, 2L, 0L), (metric[0].BucketStart, metric[0].EventCount, metric[0].ErrorCount));
        Assert.Equal(2, metric[0].AdmitHist!.Sum());
        Assert.Equal(Sec, metric[0].AdmitMaxNano);
        Assert.Equal((60 * Sec, 1L), (metric[1].BucketStart, metric[1].EventCount));
        Assert.Equal(0, metric[1].LatHist.Sum()); // metric points carry no latency
    }
}
