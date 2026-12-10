using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The pure half of the health-event log (TOBS-33): the watcher settings, the rules over the health report, the
/// restart tracking, the flap control and the panel view. The flap control is where the log can lie: an event
/// per blip, an event that never closes, a duplicate after a restart. So the transitions are pinned one by one.
/// </summary>
public sealed class HealthEventLogicTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    private static readonly HealthThresholds Thresholds = new(10, 30);

    private static DateTimeOffset At(int seconds) => T0.AddSeconds(seconds);

    // ----- settings -----

    [Fact]
    public void Settings_default_to_the_design_values()
    {
        var s = HealthWatchSettings.From(null, null, null, null, Thresholds);
        Assert.True(s.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(30), s.Interval);
        Assert.Equal(TimeSpan.FromSeconds(60), s.OpenAfter);
        Assert.Equal(TimeSpan.FromSeconds(60), s.CloseAfter);
        Assert.Same(Thresholds, s.Thresholds);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData(" OFF ", false)]
    [InlineData("no", false)]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("", true)]
    public void Settings_enabled_unless_explicitly_off(string raw, bool expected) =>
        Assert.Equal(expected, HealthWatchSettings.From(raw, null, null, null, Thresholds).Enabled);

    [Theory]
    [InlineData("45", 45)]
    [InlineData("60", 60)]
    [InlineData("10", 10)]
    [InlineData("5", 30)]       // below the minimum tick
    [InlineData("-1", 30)]
    [InlineData("abc", 30)]
    [InlineData("100000", 30)]  // over a day
    public void Settings_interval_falls_back_for_bad_values(string raw, int expectedSec) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSec), HealthWatchSettings.From(null, raw, null, null, Thresholds).Interval);

    [Theory]
    [InlineData("90", 90)]
    [InlineData("0", 0)]        // zero means immediately
    [InlineData("-5", 60)]
    [InlineData("x", 60)]
    [InlineData("1.5", 1.5)]
    public void Settings_open_and_close_delays_accept_zero_and_fall_back_otherwise(string raw, double expectedSec)
    {
        var s = HealthWatchSettings.From(null, null, raw, raw, Thresholds);
        Assert.Equal(TimeSpan.FromSeconds(expectedSec), s.OpenAfter);
        Assert.Equal(TimeSpan.FromSeconds(expectedSec), s.CloseAfter);
    }

    [Fact]
    public void Settings_read_each_variable_by_name()
    {
        // Through a lookup, the way the API reads them from its configuration: no process environment to share with
        // a host booting in parallel (TOBS-194).
        var values = new Dictionary<string, string>
        {
            [HealthWatchSettings.EnabledKey] = "off",
            ["OBSERVER_HEALTH_WATCH_INTERVAL_SEC"] = "45",
            ["OBSERVER_HEALTH_EVENT_OPEN_AFTER_SEC"] = "5",
            ["OBSERVER_HEALTH_EVENT_CLOSE_AFTER_SEC"] = "7",
        };

        var s = HealthWatchSettings.From(key => values.GetValueOrDefault(key));

        Assert.False(s.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(45), s.Interval);
        Assert.Equal(TimeSpan.FromSeconds(5), s.OpenAfter);
        Assert.Equal(TimeSpan.FromSeconds(7), s.CloseAfter);
    }

    // ----- rule labels -----

    [Theory]
    [InlineData("status", "Component status")]
    [InlineData("freshness", "Freshness p95 over target")]
    [InlineData("raw-bucket-lag", "Raw-bucket lag over threshold")]
    [InlineData("restarts", "Restarts")]
    [InlineData("retention-failed", "Retention pass failed")]
    [InlineData("retention-missed", "Retention pass missed")]
    [InlineData("purge", "Retention purge")]
    [InlineData("something-else", "something-else")]
    public void Rule_labels(string rule, string label) => Assert.Equal(label, HealthRuleKeys.Label(rule));

    // ----- restart tracker -----

    [Fact]
    public void Restart_tracker_takes_a_baseline_first_and_counts_increases_in_the_window()
    {
        var t = new RestartTracker(TimeSpan.FromMinutes(10));
        t.Observe("API", 3, At(0));
        Assert.Equal(0, t.RecentRestarts("API", At(0))); // baseline, not a restart

        t.Observe("API", 5, At(30));
        Assert.Equal(2, t.RecentRestarts("API", At(30)));
        t.Observe("API", null, At(60)); // no metrics: unchanged
        t.Observe("API", 6, At(90));
        Assert.Equal(3, t.RecentRestarts("API", At(90)));

        Assert.Equal(1, t.RecentRestarts("API", At(30 + 601))); // the first increase aged out
        Assert.Equal(0, t.RecentRestarts("API", At(90 + 601)));
        Assert.Equal(0, t.RecentRestarts("Dex", At(0)));
    }

    [Fact]
    public void Restart_tracker_rebaselines_when_the_counter_goes_down()
    {
        var t = new RestartTracker(TimeSpan.FromMinutes(10));
        t.Observe("API", 7, At(0));
        t.Observe("API", 0, At(30)); // pods replaced
        Assert.Equal(0, t.RecentRestarts("API", At(30)));
        t.Observe("API", 1, At(60));
        Assert.Equal(1, t.RecentRestarts("API", At(60)));
    }

    // ----- rules -----

    private static ComponentHealth Comp(string name, string status = "ok", int? restarts = null, string? running = null) =>
        new(name, "sub", status, running, null, null, restarts, null);

    private static HealthHistory History(double?[] freshness, double?[] wait) => new(
        "1h", 0, 60, [], freshness, wait, Thresholds.FreshnessTargetSec, Thresholds.LagThresholdSec);

    private static HealthView View(IReadOnlyList<ComponentHealth>? components = null, HealthHistory? history = null) => new(
        "healthy", null, new HealthKpis(null, null, 0, null, 0, 0), [], null, null, HealthLogic.Tiers(false, "postgres", false),
        components ?? [], history,
        new RetentionView("ok", null, null, null, null, null, [], "note"));

    private static RetentionStatus Retention(DateTimeOffset? lastRun, string? error = null) => new()
    {
        TelemetryRetentionDays = 30, RollupRetentionDays = 90, IntervalMinutes = 60, LastRunAt = lastRun, LastError = error,
    };

    [Fact]
    public void Rules_on_a_healthy_report_raise_nothing()
    {
        var view = View([Comp("API"), Comp("Postgres")], History([1, 2, null], [3, null, null]));
        Assert.Empty(HealthRules.Evaluate(view, Retention(T0.AddMinutes(-10)), Thresholds, new RestartTracker(TimeSpan.FromMinutes(10)), T0));
    }

    /// <summary>TOBS-206: what the evaluator reports of its tiers raises one condition when the tier section warns, with
    /// the same words.</summary>
    [Fact]
    public void Rules_raise_the_evaluator_tier_warnings()
    {
        var report = Retention(T0.AddMinutes(-10));
        report.Sink = "postgres";
        report.RawBucket = "file";
        report.TelemetryWritesOwed = 4;
        var view = View() with { Tiers = HealthLogic.Tiers(false, "postgres", false, report) };

        var c = Assert.Single(HealthRules.Evaluate(view, report, Thresholds, new RestartTracker(TimeSpan.FromMinutes(10)), T0));
        Assert.Equal(new HealthCondition("Evaluator", HealthRuleKeys.EvaluatorTiers, "warn", HealthLogic.AbandonedTelemetryWarning(4)), c);

        report.TelemetryWritesOwed = 0;
        view = View() with { Tiers = HealthLogic.Tiers(false, "postgres", false, report) };
        Assert.Empty(HealthRules.Evaluate(view, report, Thresholds, new RestartTracker(TimeSpan.FromMinutes(10)), T0));
    }

    [Fact]
    public void Rules_raise_component_status_with_severity_and_readiness()
    {
        var view = View([Comp("Evaluator", "warn", running: "1 / 2"), Comp("Valkey", "crit"), Comp("Dex")]);
        var c = HealthRules.Evaluate(view, null, Thresholds, new RestartTracker(TimeSpan.FromMinutes(10)), T0);

        Assert.Equal(2, c.Count);
        Assert.Equal(new HealthCondition("Evaluator", "status", "warn", "Evaluator is degraded (1 / 2 ready)."), c[0]);
        Assert.Equal(new HealthCondition("Valkey", "status", "crit", "Valkey is down."), c[1]);
        Assert.Equal(new HealthKey("Valkey", "status"), c[1].Key);
    }

    [Fact]
    public void Rules_compare_the_latest_known_freshness_and_wait_with_the_thresholds()
    {
        var over = View(history: History([50, 12.5, null], [1, 31, null]));
        var c = HealthRules.Evaluate(over, null, Thresholds, new RestartTracker(TimeSpan.FromMinutes(10)), T0);
        Assert.Equal(2, c.Count);
        Assert.Equal(new HealthCondition("Ingest", "freshness", "warn", "Freshness p95 is 12.5 s, over the 10 s target."), c[0]);
        Assert.Equal(new HealthCondition("Raw bucket", "raw-bucket-lag", "warn", "Raw-bucket wait reached 31 s, over the 30 s lag threshold."), c[1]);

        // At the threshold is not over it; a newer known value below wins over an older one above.
        var at = View(history: History([50, 10], [99, 30]));
        Assert.Empty(HealthRules.Evaluate(at, null, Thresholds, new RestartTracker(TimeSpan.FromMinutes(10)), T0));
    }

    [Fact]
    public void Rules_treat_unknown_history_as_no_condition()
    {
        Assert.Empty(HealthRules.Evaluate(View(history: null), null, Thresholds, new RestartTracker(TimeSpan.FromMinutes(10)), T0));
        // Older than the look-back: unknown, not the stale value.
        var stale = View(history: History([99, null, null, null, null, null], [99, null, null, null, null, null]));
        Assert.Empty(HealthRules.Evaluate(stale, null, Thresholds, new RestartTracker(TimeSpan.FromMinutes(10)), T0));
    }

    [Fact]
    public void Latest_known_searches_only_the_recent_buckets()
    {
        Assert.Null(HealthRules.LatestKnown([]));
        Assert.Equal(4, HealthRules.LatestKnown([1, 2, 3, 4, null]));
        Assert.Equal(2, HealthRules.LatestKnown([1, 2, null, null, null, null]));
        Assert.Null(HealthRules.LatestKnown([1, null, null, null, null, null]));
    }

    [Fact]
    public void Rules_raise_restarts_after_an_increase_and_drop_it_after_the_window()
    {
        var tracker = new RestartTracker(TimeSpan.FromMinutes(10));
        Assert.Empty(HealthRules.Evaluate(View([Comp("API", restarts: 2)]), null, Thresholds, tracker, At(0)));

        var c = HealthRules.Evaluate(View([Comp("API", restarts: 3)]), null, Thresholds, tracker, At(30));
        Assert.Equal(new HealthCondition("API", "restarts", "warn", "API restarted 1 time in the last 10 min."), Assert.Single(c));

        c = HealthRules.Evaluate(View([Comp("API", restarts: 5)]), null, Thresholds, tracker, At(60));
        Assert.Equal("API restarted 3 times in the last 10 min.", Assert.Single(c).Message);

        Assert.Empty(HealthRules.Evaluate(View([Comp("API", restarts: 5)]), null, Thresholds, tracker, At(60 + 601)));
    }

    [Fact]
    public void Rules_raise_a_failed_or_missed_retention_pass_but_not_an_unreported_one()
    {
        var tracker = new RestartTracker(TimeSpan.FromMinutes(10));
        var failed = HealthRules.Evaluate(View(), Retention(T0.AddMinutes(-5), "rollup prune failed: boom"), Thresholds, tracker, T0);
        Assert.Equal(new HealthCondition("Retention", "retention-failed", "warn", "The last retention pass failed: rollup prune failed: boom"), Assert.Single(failed));

        var missed = HealthRules.Evaluate(View(), Retention(T0.AddHours(-3)), Thresholds, tracker, T0);
        Assert.Equal(new HealthCondition("Retention", "retention-missed", "warn", HealthLogic.MissedPassNote), Assert.Single(missed));

        Assert.Empty(HealthRules.Evaluate(View(), Retention(null), Thresholds, tracker, T0));
        Assert.Empty(HealthRules.Evaluate(View(), null, Thresholds, tracker, T0));
    }

    // ----- flap control -----

    private static readonly HealthCondition Lag = new("Raw bucket", "raw-bucket-lag", "warn", "lagging");
    private static readonly HealthKey LagKey = Lag.Key;

    private static HealthFlapControl Flap(int openAfter = 60, int closeAfter = 60) =>
        new(TimeSpan.FromSeconds(openAfter), TimeSpan.FromSeconds(closeAfter));

    [Fact]
    public void Flap_opens_only_after_the_condition_held_for_the_open_delay_and_starts_when_first_seen()
    {
        var f = Flap();
        Assert.Empty(f.Step([Lag], At(0)));
        Assert.Empty(f.Step([Lag], At(30)));
        Assert.Empty(f.OpenKeys);

        var open = Assert.IsType<OpenHealthEvent>(Assert.Single(f.Step([Lag], At(60))));
        Assert.Equal(new OpenHealthEvent(LagKey, "warn", "lagging", At(0)), open);
        Assert.Equal([LagKey], f.OpenKeys);
    }

    [Fact]
    public void Flap_a_blip_shorter_than_the_open_delay_never_opens()
    {
        var f = Flap();
        Assert.Empty(f.Step([Lag], At(0)));
        Assert.Empty(f.Step([], At(30)));
        Assert.Empty(f.Step([Lag], At(60))); // pending restarts from here
        Assert.Empty(f.Step([Lag], At(90)));
        var open = Assert.IsType<OpenHealthEvent>(Assert.Single(f.Step([Lag], At(120))));
        Assert.Equal(At(60), open.StartedAt);
    }

    [Fact]
    public void Flap_closes_only_after_clear_for_the_close_delay_and_ends_when_first_clear()
    {
        var f = Flap();
        f.Step([Lag], At(0));
        f.Step([Lag], At(60));
        f.Opened(LagKey, 7);

        Assert.Empty(f.Step([], At(90)));
        Assert.Empty(f.Step([], At(120)));
        var close = Assert.IsType<CloseHealthEvent>(Assert.Single(f.Step([], At(150))));
        Assert.Equal(new CloseHealthEvent(LagKey, 7, At(90)), close);
        Assert.Empty(f.OpenKeys);
        Assert.Empty(f.Step([], At(180)));
    }

    [Fact]
    public void Flap_a_condition_that_returns_during_the_close_delay_keeps_the_same_event()
    {
        var f = Flap();
        f.Step([Lag], At(0));
        f.Step([Lag], At(60));
        f.Opened(LagKey, 7);

        Assert.Empty(f.Step([], At(90)));
        Assert.Empty(f.Step([Lag], At(120))); // back: same event, no new open
        Assert.Empty(f.Step([], At(150)));
        Assert.Empty(f.Step([], At(180)));
        Assert.Equal(new CloseHealthEvent(LagKey, 7, At(150)), Assert.Single(f.Step([], At(210))));
    }

    [Fact]
    public void Flap_escalates_severity_and_tracks_the_message_of_an_open_event()
    {
        var f = Flap();
        f.Step([Lag], At(0));
        f.Step([Lag], At(60));
        f.Opened(LagKey, 7);

        Assert.Empty(f.Step([Lag], At(90))); // unchanged: no write
        var crit = Lag with { Severity = "crit", Message = "very lagging" };
        Assert.Equal(new UpdateHealthEvent(LagKey, 7, "crit", "very lagging"), Assert.Single(f.Step([crit], At(120))));
        // Back to warn: the worst severity stays, the message follows.
        Assert.Equal(new UpdateHealthEvent(LagKey, 7, "crit", "lagging"), Assert.Single(f.Step([Lag], At(150))));
    }

    [Fact]
    public void Flap_pending_keeps_the_worst_severity_and_a_duplicate_condition_counts_once()
    {
        var f = Flap();
        f.Step([Lag with { Severity = "crit" }], At(0));
        var open = Assert.IsType<OpenHealthEvent>(Assert.Single(f.Step([Lag, Lag with { Severity = "crit", Message = "x" }], At(60))));
        Assert.Equal("crit", open.Severity);
        Assert.Equal("x", open.Message);
    }

    [Fact]
    public void Flap_without_a_bound_event_id_writes_no_update_or_close()
    {
        var f = Flap();
        f.Step([Lag], At(0));
        Assert.IsType<OpenHealthEvent>(Assert.Single(f.Step([Lag], At(60))));
        // The open write failed: no id. Nothing to update or close; the watcher resyncs from the log.
        Assert.Empty(f.Step([Lag with { Message = "changed" }], At(90)));
        Assert.Empty(f.Step([], At(120)));
        Assert.Empty(f.Step([], At(180)));
    }

    [Fact]
    public void Flap_zero_delays_open_and_close_on_the_same_observation()
    {
        var f = Flap(0, 0);
        Assert.IsType<OpenHealthEvent>(Assert.Single(f.Step([Lag], At(0))));
        f.Opened(LagKey, 1);
        Assert.Equal(new CloseHealthEvent(LagKey, 1, At(30)), Assert.Single(f.Step([], At(30))));
    }

    [Fact]
    public void Flap_resume_continues_open_events_instead_of_opening_duplicates()
    {
        var f = Flap();
        f.Resume([
            new HealthEventRow(7, "Raw bucket", "raw-bucket-lag", "warn", "lagging", At(-600), null),
            new HealthEventRow(8, "Retention", "purge", "info", "purged", At(-600), At(-600)), // ignored
        ]);
        Assert.Equal([LagKey], f.OpenKeys);

        Assert.Empty(f.Step([Lag], At(0)));  // still holding: no new open
        Assert.Empty(f.Step([], At(30)));
        Assert.Equal(new CloseHealthEvent(LagKey, 7, At(30)), Assert.Single(f.Step([], At(90))));
    }

    [Fact]
    public void Flap_resume_replaces_earlier_state_and_opened_ignores_pending_keys()
    {
        var f = Flap();
        f.Step([Lag], At(0));
        f.Opened(LagKey, 99); // still pending: ignored
        f.Resume([]);
        Assert.Empty(f.OpenKeys);
        Assert.Empty(f.Step([Lag], At(30))); // pending again from 30
        Assert.IsType<OpenHealthEvent>(Assert.Single(f.Step([Lag], At(90))));
    }

    [Theory]
    [InlineData("warn", "warn", "warn")]
    [InlineData("warn", "crit", "crit")]
    [InlineData("crit", "warn", "crit")]
    public void Worst_severity(string a, string b, string worst) => Assert.Equal(worst, HealthFlapControl.Worst(a, b));

    // ----- view -----

    [Fact]
    public void Hours_default_and_clamp()
    {
        Assert.Equal(24, HealthEventViews.Hours(null));
        Assert.Equal(1, HealthEventViews.Hours(0));
        Assert.Equal(6, HealthEventViews.Hours(6));
        Assert.Equal(720, HealthEventViews.Hours(100_000));
    }

    [Fact]
    public void View_orders_newest_first_and_shapes_durations()
    {
        var settings = HealthWatchSettings.From(null, "45", "60", "90", Thresholds);
        var now = At(1000);
        var rows = new[]
        {
            new HealthEventRow(1, "Raw bucket", "raw-bucket-lag", "warn", "lag", At(0), At(300)),
            new HealthEventRow(2, "Valkey", "status", "crit", "down", At(500), null),
            new HealthEventRow(3, "Retention", "purge", "info", "purged", At(500), At(500)),
        };
        var v = HealthEventViews.Build(rows, settings, 24, now);

        Assert.True(v.WatcherEnabled);
        Assert.Equal((45, 60, 90, 24), (v.IntervalSec, v.OpenAfterSec, v.CloseAfterSec, v.Hours));
        Assert.Equal([3L, 2L, 1L], v.Events.Select(e => e.Id));

        var purge = v.Events[0];
        Assert.False(purge.Ongoing);
        Assert.Null(purge.DurationSec);
        Assert.Equal("Retention purge", purge.RuleLabel);

        var down = v.Events[1];
        Assert.True(down.Ongoing);
        Assert.Equal(500, down.DurationSec);

        var lag = v.Events[2];
        Assert.False(lag.Ongoing);
        Assert.Equal(300, lag.DurationSec);
        Assert.Equal("Raw-bucket lag over threshold", lag.RuleLabel);
    }
}
