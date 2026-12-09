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
