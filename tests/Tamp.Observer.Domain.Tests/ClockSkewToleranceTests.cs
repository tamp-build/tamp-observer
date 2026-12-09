using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// The chart time (TOBS-156): an event charts at its own time while that is within the tolerance of when it was
/// received, and at its received time when the agent's clock is too far off either way.
/// </summary>
public sealed class ClockSkewToleranceTests
{
    private const long Min = 60_000_000_000L;
    private const long Day = 24 * 60 * Min;
    private static readonly long Received = DateTimeOffset.Parse("2026-12-09T10:00:00Z").ToUnixTimeMilliseconds() * 1_000_000L;

    [Fact]
    public void Defaults_are_a_day_into_the_past_and_fifteen_minutes_into_the_future()
    {
        Assert.Equal(TimeSpan.FromHours(24), ClockSkewTolerance.Default.Past);
        Assert.Equal(TimeSpan.FromMinutes(15), ClockSkewTolerance.Default.Future);
        Assert.Equal(Day, ClockSkewTolerance.Default.PastNano);
        Assert.Equal(15 * Min, ClockSkewTolerance.Default.FutureNano);
    }

    [Theory]
    [InlineData(0L)]               // on time
    [InlineData(-5 * Min)]         // delivered five minutes late
    [InlineData(-Day)]             // a day late (an exporter that queued through an outage): the past bound itself
    [InlineData(15 * Min)]         // fifteen minutes fast: the future bound itself
    [InlineData(3 * Min)]          // ordinary drift
    public void An_honest_clock_charts_at_its_own_time(long offset) =>
        Assert.Equal(Received + offset, ClockSkewTolerance.Default.ChartTime(Received + offset, Received));

    [Theory]
    [InlineData(-Day - 1)]         // just past the past bound
    [InlineData(-365 * Day)]       // a year slow
    [InlineData(15 * Min + 1)]     // just past the future bound
    [InlineData(2 * Day)]          // two days fast
    public void A_skewed_clock_charts_at_its_received_time(long offset) =>
        Assert.Equal(Received, ClockSkewTolerance.Default.ChartTime(Received + offset, Received));

    [Fact]
    public void An_unknown_received_time_keeps_the_event_time()
    {
        Assert.Equal(1_000L, ClockSkewTolerance.Default.ChartTime(1_000, 0));
        Assert.Equal(1_000L, ClockSkewTolerance.Default.ChartTime(1_000, default(DateTimeOffset)));
    }

    [Fact]
    public void A_custom_tolerance_moves_the_bounds()
    {
        var tight = new ClockSkewTolerance(TimeSpan.FromMinutes(10), TimeSpan.Zero);
        Assert.Equal(Received - 10 * Min, tight.ChartTime(Received - 10 * Min, Received));
        Assert.Equal(Received, tight.ChartTime(Received - 11 * Min, Received));
        Assert.Equal(Received, tight.ChartTime(Received + 1, Received)); // no future at all
    }

    [Fact]
    public void Received_time_is_truncated_to_milliseconds_and_zero_before_the_epoch()
    {
        var at = DateTimeOffset.Parse("2026-12-09T10:00:00Z").AddTicks(1_2345_678); // .1234567 seconds... and more
        Assert.Equal(at.ToUnixTimeMilliseconds() * 1_000_000L, ClockSkewTolerance.ReceivedNano(at));
        Assert.Equal(0, ClockSkewTolerance.ReceivedNano(at) % 1_000_000);
        Assert.Equal(0, ClockSkewTolerance.ReceivedNano(default));
        Assert.Equal(0, ClockSkewTolerance.ReceivedNano(DateTimeOffset.UnixEpoch.AddDays(-1)));
        // An event charted at its received time is charted at that truncated value.
        Assert.Equal(ClockSkewTolerance.ReceivedNano(at), ClockSkewTolerance.Default.ChartTime(0, at));
    }

    [Fact]
    public void The_environment_sets_both_bounds_in_minutes()
    {
        var env = new Dictionary<string, string?>
        {
            [ClockSkewTolerance.PastEnvVar] = "120",
            [ClockSkewTolerance.FutureEnvVar] = "0",
        };
        var skew = ClockSkewTolerance.FromEnvironment(k => env.GetValueOrDefault(k));
        Assert.Equal(new ClockSkewTolerance(TimeSpan.FromHours(2), TimeSpan.Zero), skew);
        Assert.Equal(ClockSkewTolerance.Default, ClockSkewTolerance.FromEnvironment(_ => null));
        Assert.Equal(ClockSkewTolerance.Default, ClockSkewTolerance.FromEnvironment(_ => "  "));
    }

    [Theory]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("99999999")]
    public void An_unreadable_environment_value_fails_loudly(string raw)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ClockSkewTolerance.FromEnvironment(k => k == ClockSkewTolerance.FutureEnvVar ? raw : null));
        Assert.Contains(ClockSkewTolerance.FutureEnvVar, ex.Message);
    }

    [Fact]
    public void Negative_or_huge_bounds_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClockSkewTolerance(TimeSpan.FromMinutes(-1), TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClockSkewTolerance(TimeSpan.Zero, TimeSpan.FromDays(4000)));
    }
}

/// <summary>A blank <c>service.version</c> names no version (TOBS-156), like a missing one.</summary>
public sealed class UnversionedTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\n")]
    public void Missing_empty_and_blank_versions_are_unversioned(string? raw)
    {
        Assert.True(Synthetic.IsUnversioned(raw));
        Assert.Equal(Synthetic.UnversionedBuild, Synthetic.VersionOrUnversioned(raw));
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData(" 1.0 ")] // kept as sent: only a value with nothing in it is missing
    public void A_real_version_is_kept_as_sent(string raw)
    {
        Assert.False(Synthetic.IsUnversioned(raw));
        Assert.Equal(raw, Synthetic.VersionOrUnversioned(raw));
    }
}
