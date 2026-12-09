using Tamp.Observer.Domain;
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

    private const long Day = 86_400 * Sec;
    private static readonly long Now = DateTimeOffset.Parse("2026-12-09T10:00:00Z").ToUnixTimeMilliseconds() * 1_000_000L;
    private static long BucketOf(long t) => t - t % RollupAccumulator.DefaultBucketNanos;

    /// <summary>TOBS-156: a clock far off charts at its received time, in every rollup and the session set; the source
    /// delay is still measured from the event's own time.</summary>
    [Theory]
    [InlineData(-365 * Day)] // a year slow
    [InlineData(2 * Day)]    // two days fast
    public void A_skewed_clock_is_bucketed_at_its_received_time(long offset)
    {
        var a = new RollupAccumulator();
        var received = Now + 17 * Sec;
        a.AddSpan(P, S, "op", received + offset, 1000, isError: true, "fp", "sess", receivedAtNano: received);
        a.AddLog(P, S, received + offset, isError: true, "fp", "sess", receivedAtNano: received);
        a.AddMetric(P, S, received + offset, receivedAtNano: received);

        var delta = a.Build();
        Assert.All(delta.Signals, r => Assert.Equal(BucketOf(received), r.BucketStart));
        Assert.Equal(BucketOf(received), Assert.Single(delta.Operations).BucketStart);
        Assert.Equal((BucketOf(received), 2L), (Assert.Single(delta.Issues).BucketStart, delta.Issues[0].Count));
        Assert.Equal(received, Assert.Single(delta.Sessions).LastSeenNano);
        var fresh = delta.Signals.Single(r => r.Signal == "span").FreshHist;
        Assert.Equal(1, fresh[LatencyHistogram.Bucketize(Math.Max(0, -offset))]);
    }

    [Fact]
    public void An_honest_clock_is_bucketed_at_its_own_time_even_when_delivered_late()
    {
        var a = new RollupAccumulator();
        var happened = Now - 20 * 3600 * Sec; // twenty hours before it arrived: inside the default day
        a.AddSpan(P, S, "op", happened, 1000, isError: true, "fp", "sess", receivedAtNano: Now);
        var delta = a.Build();
        Assert.Equal(BucketOf(happened), Assert.Single(delta.Signals).BucketStart);
        Assert.Equal(happened, Assert.Single(delta.Sessions).LastSeenNano);
    }

    /// <summary>TOBS-LOGTIME: an event whose own time is unknown (0) charts at its received time, as the admit path
    /// stores it, in every rollup and the session set, and is left out of freshness rather than counted as a delay of
    /// some 56 years. It is still counted, and a span's duration still feeds latency.</summary>
    [Fact]
    public void An_unknown_event_time_charts_at_its_received_time_and_is_left_out_of_freshness()
    {
        var a = new RollupAccumulator();
        var received = Now + 17 * Sec;
        a.AddSpan(P, S, "op", 0, 0, isError: true, "fp", "sess", receivedAtNano: received);
        a.AddLog(P, S, 0, isError: true, "fp", "sess", receivedAtNano: received);
        a.AddMetric(P, S, 0, receivedAtNano: received);
        // A known time in the same bucket, so the histogram it fills shows freshness is still measured for the others.
        a.AddLog(P, S, received - 3 * Sec, isError: false, null, null, receivedAtNano: received);

        var delta = a.Build();
        Assert.All(delta.Signals, r => Assert.Equal(BucketOf(received), r.BucketStart));
        Assert.Equal(BucketOf(received), Assert.Single(delta.Operations).BucketStart);
        Assert.Equal((BucketOf(received), 2L), (Assert.Single(delta.Issues).BucketStart, delta.Issues[0].Count));
        Assert.Equal(received, Assert.Single(delta.Sessions).LastSeenNano);

        var bySignal = delta.Signals.ToDictionary(r => r.Signal);
        Assert.Equal((1L, 1L), (bySignal["span"].EventCount, bySignal["span"].ErrorCount));
        Assert.Equal((2L, 1L), (bySignal["log"].EventCount, bySignal["log"].ErrorCount));
        Assert.Equal(1L, bySignal["metric"].EventCount);
        Assert.Equal(0, bySignal["span"].FreshHist.Sum());
        Assert.Equal(0, bySignal["metric"].FreshHist.Sum());
        var logFresh = bySignal["log"].FreshHist;
        Assert.Equal(1, logFresh.Sum());
        Assert.Equal(1, logFresh[LatencyHistogram.Bucketize(3 * Sec)]);
        Assert.Equal(1, bySignal["span"].LatHist.Sum());
    }

    [Fact]
    public void The_tolerance_is_configurable()
    {
        var a = new RollupAccumulator(clockSkew: new ClockSkewTolerance(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(1)));
        a.AddSpan(P, S, "late", Now - 10 * 60 * Sec, 1000, false, null, null, receivedAtNano: Now);  // past 5 min
        a.AddSpan(P, S, "fast", Now + 2 * 60 * Sec, 1000, false, null, null, receivedAtNano: Now);   // past 1 min
        a.AddSpan(P, S, "ok", Now - 4 * 60 * Sec, 1000, false, null, null, receivedAtNano: Now);
        var ops = a.Build().Operations.ToDictionary(o => o.Operation, o => o.BucketStart);
        Assert.Equal(BucketOf(Now), ops["late"]);
        Assert.Equal(BucketOf(Now), ops["fast"]);
        Assert.Equal(BucketOf(Now - 4 * 60 * Sec), ops["ok"]);
    }
}
