using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>Pure helpers of the ClickHouse translator that need no server (they run in the unit lane).</summary>
public sealed class ClickHouseStoreUnitTests
{
    /// <summary>TOBS-156: the received_at bound on a chart-time read covers both ways an event can chart in the window
    /// and never overflows, whatever the window.</summary>
    [Fact]
    public void The_received_bound_of_a_chart_time_window_is_widened_and_saturated()
    {
        var skew = new ClockSkewTolerance(TimeSpan.FromHours(1), TimeSpan.FromMinutes(15));
        const long ms = 1_000_000;
        var start = 1_800_000_000_000_000_000L;
        Assert.Equal((start - skew.FutureNano - ms, start + 60_000 * ms + skew.PastNano + ms),
            ClickHouseSchema.ReceivedBound(start, start + 60_000 * ms, skew));
        Assert.Equal((0L, long.MaxValue), ClickHouseSchema.ReceivedBound(0, long.MaxValue, skew));
        Assert.Equal((0L, long.MaxValue), ClickHouseSchema.ReceivedBound(long.MinValue, long.MaxValue - 5, skew));
    }

    [Fact]
    public void The_chart_time_expression_carries_the_configured_bounds()
    {
        var sql = ClickHouseSchema.ChartTimeSql("start_unix_nano", new ClockSkewTolerance(TimeSpan.FromHours(1), TimeSpan.FromMinutes(15)));
        Assert.Contains("- 3600000000000", sql);
        Assert.Contains("+ 900000000000", sql);
        Assert.Contains("intDiv(toUnixTimestamp64Nano(received_at), 1000000) * 1000000", sql);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("[1,2,3]")]
    public void Attributes_parse_tolerates_blank_malformed_and_non_object_input(string? json) =>
        Assert.Empty(ClickHouseObservabilityStore.ParseAttributes(json));

    [Fact]
    public void Attributes_parse_reads_strings_and_stringifies_other_values()
    {
        var attrs = ClickHouseObservabilityStore.ParseAttributes("""{"a":"x","n":42,"b":true,"nul":null}""");
        Assert.Equal("x", attrs["a"]);
        Assert.Equal("42", attrs["n"]);
        Assert.Equal(bool.TrueString, attrs["b"]);
        Assert.Equal("", attrs["nul"]);
    }

    [Theory]
    [InlineData(0, 1000, 4, 250)]
    [InlineData(0, 3, 4, 1)]       // never zero-width
    [InlineData(100, 100, 1, 1)]   // empty window
    public void Bucket_width_splits_the_window_and_is_never_zero(long start, long end, int buckets, long expected) =>
        Assert.Equal(expected, ClickHouseObservabilityStore.BucketWidth(new TimeWindow(start, end), buckets));

    [Theory]
    [InlineData(-3, 4, 0)]
    [InlineData(2, 4, 2)]
    [InlineData(9, 4, 3)]
    public void Bucket_index_is_clamped_into_range(long index, int buckets, int expected) =>
        Assert.Equal(expected, ClickHouseObservabilityStore.ClampBucket(index, buckets));

    [Fact]
    public void Histogram_reads_any_driver_array_shape()
    {
        long[] longs = [1, 2, 3];
        Assert.Same(longs, ClickHouseObservabilityStore.Histogram(longs));
        Assert.Equal([4L, 5L], ClickHouseObservabilityStore.Histogram(new ulong[] { 4, 5 }));
        Assert.Equal([6L], ClickHouseObservabilityStore.Histogram(new List<object> { 6 }));
        Assert.Empty(ClickHouseObservabilityStore.Histogram(DBNull.Value));
    }

    [Theory]
    [InlineData(1000, 1000, 250, 4, 0)]
    [InlineData(1600, 1000, 250, 4, 2)]
    [InlineData(5000, 1000, 250, 4, 3)]   // past the end clamps to the last bucket
    [InlineData(500, 1000, 250, 4, 0)]    // before the start clamps to the first
    public void Rollup_bucket_maps_into_the_output_bucket(long t, long start, long width, int buckets, int expected) =>
        Assert.Equal(expected, ClickHouseObservabilityStore.BucketIndex(t, start, width, buckets));

    [Theory]
    [InlineData(125, 60, 120)]
    [InlineData(120, 60, 120)]
    [InlineData(-5, 60, -60)]   // floors toward negative infinity, not toward zero
    public void Backfill_cutoff_floors_to_a_whole_bucket(long value, long step, long expected) =>
        Assert.Equal(expected, ClickHouseRollupBackfill.Floor(value, step));

    [Fact]
    public void Backfill_carries_only_a_present_session_key()
    {
        Assert.Empty(ClickHouseRollupBackfill.SessionAttributes(""));
        Assert.Equal("s-1", ClickHouseRollupBackfill.SessionAttributes("s-1")["tamp.session.id"]);
    }

    /// <summary>TOBS-133: an overloaded or timed-out server is retried without counting against the item; an error
    /// about the write itself (an unknown table, a type mismatch) counts towards quarantine.</summary>
    [Theory]
    [InlineData(252, true)]  // TOO_MANY_PARTS
    [InlineData(159, true)]  // TIMEOUT_EXCEEDED
    [InlineData(241, true)]  // MEMORY_LIMIT_EXCEEDED
    [InlineData(60, false)]  // UNKNOWN_TABLE
    [InlineData(53, false)]  // TYPE_MISMATCH
    public void Only_server_errors_that_pass_on_their_own_are_transient(int code, bool transient) =>
        Assert.Equal(transient, ClickHouseEventSink.IsTransientServerCode(code));
}
