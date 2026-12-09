using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>The health-event log line for a retention pass (TOBS-33). Fast lane: no database.</summary>
public sealed class RetentionPurgeMessageTests
{
    [Fact]
    public void An_empty_pass_is_not_logged() =>
        Assert.Null(RetentionRunner.PurgeMessage(new RetentionStatus()));

    [Fact]
    public void A_pass_lists_only_what_it_removed()
    {
        Assert.Equal("Retention purge removed 412,880 telemetry rows.",
            RetentionRunner.PurgeMessage(new RetentionStatus { LastTelemetryRemoved = 412_880 }));
        Assert.Equal("Retention purge removed 3 telemetry rows, 1,204 rollup rows, 2 health events.",
            RetentionRunner.PurgeMessage(new RetentionStatus { LastTelemetryRemoved = 3, LastRollupRemoved = 1204, LastHealthEventsRemoved = 2 }));
        Assert.Equal("Retention purge removed 9 health events.",
            RetentionRunner.PurgeMessage(new RetentionStatus { LastHealthEventsRemoved = 9 }));
    }

    [Fact]
    public void Cutoff_is_the_window_back_from_now_in_unix_nanos()
    {
        var now = new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddDays(-1).ToUnixTimeMilliseconds() * 1_000_000L, RetentionRunner.CutoffNano(now, TimeSpan.FromDays(1)));
    }
}
