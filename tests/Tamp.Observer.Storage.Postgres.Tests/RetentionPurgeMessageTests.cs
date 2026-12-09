using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>The health-event log line for retention (TOBS-33): one row per UTC day with the day's running totals,
/// not one per pass. Fast lane: no database.</summary>
public sealed class RetentionPurgeMessageTests
{
    private static readonly DateTimeOffset Day = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);

    private static RetentionStatus Pass(long telemetry = 0, long rollup = 0, long events = 0, long alerts = 0, long quarantine = 0) =>
        new()
        {
            LastTelemetryRemoved = telemetry, LastRollupRemoved = rollup, LastHealthEventsRemoved = events, LastAlertsRemoved = alerts,
            LastQuarantineRemoved = quarantine,
        };

    [Fact]
    public void An_empty_day_is_not_logged()
    {
        var s = Pass();
        RetentionRunner.Accumulate(null, s, Day.AddHours(3));
        Assert.Null(RetentionRunner.PurgeMessage(s));
        Assert.Equal((0, Day), (s.PurgeDayPasses, s.PurgeDay!.Value));
    }

    [Fact]
    public void The_day_lists_only_what_was_removed()
    {
        var one = Pass(telemetry: 412_880);
        RetentionRunner.Accumulate(null, one, Day.AddHours(1));
        Assert.Equal("Retention purges on 2026-12-09 (UTC) removed 412,880 telemetry rows in 1 pass.", RetentionRunner.PurgeMessage(one));

        var all = Pass(telemetry: 3, rollup: 1204, events: 2);
        RetentionRunner.Accumulate(null, all, Day.AddHours(1));
        Assert.Equal("Retention purges on 2026-12-09 (UTC) removed 3 telemetry rows, 1,204 rollup rows, 2 health events in 1 pass.",
            RetentionRunner.PurgeMessage(all));
    }

    [Fact]
    public void Passes_on_one_day_accumulate_and_empty_passes_do_not_count()
    {
        var first = Pass(telemetry: 10);
        RetentionRunner.Accumulate(null, first, Day.AddHours(1));
        var empty = Pass();
        RetentionRunner.Accumulate(first, empty, Day.AddHours(2));
        var third = Pass(telemetry: 5, events: 1);
        RetentionRunner.Accumulate(empty, third, Day.AddHours(3));

        Assert.Equal((2, 15L, 1L), (third.PurgeDayPasses, third.PurgeDayTelemetryRemoved, third.PurgeDayHealthEventsRemoved));
        Assert.Equal("Retention purges on 2026-12-09 (UTC) removed 15 telemetry rows, 1 health events in 2 passes.",
            RetentionRunner.PurgeMessage(third));
    }

    [Fact]
    public void Alert_history_purges_count_and_accumulate_like_the_other_types()
    {
        var first = Pass(alerts: 4);
        RetentionRunner.Accumulate(null, first, Day.AddHours(1));
        Assert.Equal(4, RetentionRunner.Removed(first));
        var second = Pass(telemetry: 2, alerts: 1);
        RetentionRunner.Accumulate(first, second, Day.AddHours(2));

        Assert.Equal((2, 5L), (second.PurgeDayPasses, second.PurgeDayAlertsRemoved));
        Assert.Equal("Retention purges on 2026-12-09 (UTC) removed 2 telemetry rows, 5 alerts in 2 passes.",
            RetentionRunner.PurgeMessage(second));
    }

    [Fact]
    public void Quarantine_record_purges_count_and_accumulate_like_the_other_types()
    {
        // TOBS-154: the quarantine records' own window.
        var first = Pass(quarantine: 1_500);
        RetentionRunner.Accumulate(null, first, Day.AddHours(1));
        Assert.Equal(1_500, RetentionRunner.Removed(first));
        var second = Pass(alerts: 1, quarantine: 3);
        RetentionRunner.Accumulate(first, second, Day.AddHours(2));

        Assert.Equal((2, 1_503L), (second.PurgeDayPasses, second.PurgeDayQuarantineRemoved));
        Assert.Equal("Retention purges on 2026-12-09 (UTC) removed 1 alerts, 1,503 quarantine records in 2 passes.",
            RetentionRunner.PurgeMessage(second));
    }

    [Theory]
    [InlineData(90.0, 90.0)]
    [InlineData(1.0, 1.0)]
    [InlineData(0.25, 1.0)] // under a day: the Rejected (24h) tile counts the last day's records, so none may go
    [InlineData(0.0, 1.0)]
    public void The_quarantine_record_window_is_never_under_a_day(double days, double inForce)
    {
        var policy = new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1),
            Quarantine: TimeSpan.FromDays(days));
        Assert.Equal(TimeSpan.FromDays(inForce), policy.QuarantineWindow);
        Assert.Null(new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1)).QuarantineWindow);
    }

    [Fact]
    public void A_new_utc_day_restarts_the_totals()
    {
        var late = Pass(telemetry: 100);
        RetentionRunner.Accumulate(null, late, Day.AddHours(23).AddMinutes(30));
        var next = Pass(telemetry: 7);
        RetentionRunner.Accumulate(late, next, Day.AddDays(1).AddMinutes(30));

        Assert.Equal((Day.AddDays(1), 1, 7L), (next.PurgeDay!.Value, next.PurgeDayPasses, next.PurgeDayTelemetryRemoved));
    }

    [Fact]
    public void The_day_is_taken_in_utc_whatever_the_offset()
    {
        var s = Pass(telemetry: 1);
        RetentionRunner.Accumulate(null, s, new DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.FromHours(-6))); // 02:00 UTC on the 10th
        Assert.Equal(Day.AddDays(1), s.PurgeDay);
    }

    [Fact]
    public void Cutoff_is_the_window_back_from_now_in_unix_nanos()
    {
        var now = new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddDays(-1).ToUnixTimeMilliseconds() * 1_000_000L, RetentionRunner.CutoffNano(now, TimeSpan.FromDays(1)));
    }
}
