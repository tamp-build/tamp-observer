using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The pure rules behind the Storage and health page (TOBS-33). Each of these is a place the page can lie
/// quietly: a pod matched to the wrong component, a partial bucket drawn as a drop, an unknown wait drawn as
/// zero, a keep window invented when the scheduler never reported one. So the boundaries are what is pinned.
/// </summary>
public sealed class HealthLogicTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 30, 45, TimeSpan.Zero);

    private static ValkeyHealth Valkey(params (string Name, long Pending, string Status)[] streams) => new(
        new ValkeyServer(1, 2, "noeviction", "AOF enabled", 3, 4, "8.0", 1),
        streams.Select(s => new StreamStat(s.Name, 10, s.Pending, null, 1, 1, s.Status)).ToList(),
        streams.Count(s => s.Status == "warn"));

    // ----- status -----

    [Fact]
    public void Valkey_status_is_critical_when_unreachable_warn_when_lagging_else_ok()
    {
        Assert.Equal("crit", HealthLogic.ValkeyStatus(null, configured: true));
        Assert.Equal("warn", HealthLogic.ValkeyStatus(Valkey(("raw", 9000, "warn")), configured: true));
        Assert.Equal("ok", HealthLogic.ValkeyStatus(Valkey(("raw", 1, "ok")), configured: true));
    }

    [Fact]
    public void Valkey_status_is_off_when_not_configured() =>
        Assert.Equal("off", HealthLogic.ValkeyStatus(null, configured: false));

    [Fact]
    public void Overall_names_the_failing_component()
    {
        Assert.Equal(("critical", "Valkey is unreachable; ingest buffering cannot be read."), HealthLogic.Overall(null, valkeyConfigured: true, postgresOk: true));
        Assert.Equal(("critical", "Postgres is unreachable."), HealthLogic.Overall(Valkey(("raw", 0, "ok")), valkeyConfigured: true, postgresOk: false));
        Assert.Equal(("healthy", (string?)null), HealthLogic.Overall(Valkey(("raw", 0, "ok")), valkeyConfigured: true, postgresOk: true));

        var (status, msg) = HealthLogic.Overall(Valkey(("quiet", 3, "ok"), ("raw", 9000, "warn")), valkeyConfigured: true, postgresOk: true);
        Assert.Equal("degraded", status);
        Assert.StartsWith("raw is backing up (9,003 pending)", msg);
    }

    [Fact]
    public void Overall_is_healthy_without_valkey_when_it_is_not_configured()
    {
        Assert.Equal(("healthy", (string?)null), HealthLogic.Overall(null, valkeyConfigured: false, postgresOk: true));
        Assert.Equal(("critical", "Postgres is unreachable."), HealthLogic.Overall(null, valkeyConfigured: false, postgresOk: false));
    }

    // ----- optional components (a default install must not read as failing) -----

    [Fact]
    public void Unconfigured_valkey_reads_not_configured_in_the_pipeline_and_the_components()
    {
        var stage = HealthLogic.Pipeline(null, valkeyConfigured: false, postgresOk: true, "postgres", clickHouse: false, 0)
            .Single(p => p.Name == "Valkey streams");
        Assert.Equal("off", stage.Status);
        Assert.Contains("not configured", stage.Facts);

        var row = HealthLogic.Components(null, valkeyConfigured: false, postgresOk: true, [], Now).Single(c => c.Name == "Valkey");
        Assert.Equal(("off", "not configured"), (row.Status, row.Subtitle));
    }

    [Fact]
    public void Configured_but_unreachable_valkey_is_still_critical()
    {
        Assert.Equal("crit", HealthLogic.Pipeline(null, valkeyConfigured: true, postgresOk: true, "postgres", false, 0)
            .Single(p => p.Name == "Valkey streams").Status);
        Assert.Equal("crit", HealthLogic.Components(null, valkeyConfigured: true, postgresOk: true, [], Now)
            .Single(c => c.Name == "Valkey").Status);
    }

    [Fact]
    public void Unconfigured_read_and_analytics_tiers_read_off_not_ok()
    {
        var floor = HealthLogic.Pipeline(Valkey(("raw", 0, "ok")), true, true, "postgres", clickHouse: false, 0);
        Assert.Equal("off", floor.Single(p => p.Name == "DuckDB").Status);
        Assert.Equal("off", floor.Single(p => p.Name == "ClickHouse").Status);

        var tiers = HealthLogic.Pipeline(Valkey(("raw", 0, "ok")), true, true, "duckdb", clickHouse: true, 0);
        Assert.Equal("ok", tiers.Single(p => p.Name == "DuckDB").Status);
        Assert.Equal("ok", tiers.Single(p => p.Name == "ClickHouse").Status);
    }

    [Fact]
    public void Default_install_with_no_optional_tier_raises_no_condition()
    {
        // The default compose setup: no Valkey, the Postgres read store, no ClickHouse, not in a cluster (no pods).
        var view = new HealthView(
            "healthy", null, new HealthKpis(null, null, 0, null, 0, 0, 0),
            HealthLogic.Pipeline(null, false, true, "postgres", false, 0), null, null, new DuckTier(false, "postgres"), false,
            HealthLogic.Components(null, valkeyConfigured: false, postgresOk: true, [], Now), null,
            new RetentionView("ok", null, null, null, null, null, [], "note"));

        Assert.Empty(HealthRules.Evaluate(view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now));
    }

    // ----- raw-bucket removal fault (TOBS-116) -----

    private static RawBucketStatus RawBucket(int held, bool paused = false) => new()
    {
        HeldItems = held,
        FaultSince = held > 0 ? new DateTimeOffset(2026, 12, 9, 11, 30, 0, TimeSpan.Zero) : null,
        LastError = held > 0 ? "Access to the path is denied." : null,
        AdmissionPaused = paused,
        ReportedAt = Now,
    };

    [Fact]
    public void A_healthy_or_absent_raw_bucket_report_changes_nothing()
    {
        foreach (var report in new[] { null, RawBucket(0) })
        {
            Assert.Null(HealthLogic.RawBucketFaultMessage(report));
            Assert.Equal(("healthy", (string?)null), HealthLogic.Overall(null, false, true, report));
            var stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 2, report).Single(p => p.Name == "Evaluator");
            Assert.Equal(("ok", 2), (stage.Status, stage.Facts.Count));
            var view = new HealthView(
                "healthy", null, new HealthKpis(null, null, 0, null, 0, 0, 0), [], null, null, new DuckTier(false, "postgres"),
                false, [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
            Assert.Empty(HealthRules.Evaluate(view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, report));
        }
    }

    [Fact]
    public void Undeletable_consumed_events_degrade_the_banner_the_evaluator_stage_and_raise_a_condition()
    {
        var report = RawBucket(3);

        var (status, msg) = HealthLogic.Overall(null, false, true, report);
        Assert.Equal("degraded", status);
        Assert.Equal(
            "The evaluator could not remove 3 consumed event(s) from the raw bucket since 2026-12-09 11:30 UTC. "
            + "They are held as consumed and not admitted again; check the evaluator's write access to the spool. "
            + "Last error: Access to the path is denied.", msg);

        var stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 0, report).Single(p => p.Name == "Evaluator");
        Assert.Equal("warn", stage.Status);
        Assert.Contains("3 consumed not removable from the raw bucket", stage.Facts);

        var view = new HealthView(
            "degraded", msg, new HealthKpis(null, null, 0, null, 0, 0, 0), [], null, null, new DuckTier(false, "postgres"),
            false, [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
        var condition = Assert.Single(HealthRules.Evaluate(
            view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, report));
        Assert.Equal(("Raw bucket", HealthRuleKeys.RawBucketFault, "warn", msg), (condition.Component, condition.Rule, condition.Severity, condition.Message));
        Assert.Equal("Raw bucket cannot read or remove events", HealthRuleKeys.Label(HealthRuleKeys.RawBucketFault));
    }

    [Fact]
    public void Unreadable_files_and_undeletable_orphans_are_a_fault_and_removed_orphans_are_only_counted()
    {
        var since = new DateTimeOffset(2026, 12, 9, 11, 30, 0, TimeSpan.Zero);
        var report = new RawBucketStatus
        {
            UnreadableItems = 2, UndeletableOrphans = 1, OrphansRemoved = 4, FaultSince = since,
            LastError = "Access to the path is denied.", ReportedAt = Now,
        };

        var (status, msg) = HealthLogic.Overall(null, false, true, report);
        Assert.Equal("degraded", status);
        Assert.Equal(
            "The evaluator could not remove 1 orphaned spool file(s) since 2026-12-09 11:30 UTC: files whose pair is gone, "
            + "which are never admitted; check the evaluator's write access to the spool. "
            + "The evaluator could not read 2 spool file(s); their events are skipped until they can be read. "
            + "Last error: Access to the path is denied.", msg);
        var stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 0, report).Single(p => p.Name == "Evaluator");
        Assert.Equal("warn", stage.Status);
        Assert.Equal(
            [".NET workers", "0 quarantined", "1 orphaned spool file(s) not removable", "2 spool file(s) unreadable",
                "4 orphaned spool file(s) removed"],
            stage.Facts);
        var view = new HealthView(
            "degraded", msg, new HealthKpis(null, null, 0, null, 0, 0, 0), [], null, null, new DuckTier(false, "postgres"),
            false, [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
        var condition = Assert.Single(HealthRules.Evaluate(
            view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, report));
        Assert.Equal((HealthRuleKeys.RawBucketFault, "warn", msg), (condition.Rule, condition.Severity, condition.Message));

        // Removed orphans alone: healthy, shown on the Evaluator stage only.
        var cleaned = new RawBucketStatus { OrphansRemoved = 4, LastOrphanRemovedAt = since, ReportedAt = Now };
        Assert.Null(HealthLogic.RawBucketFaultMessage(cleaned));
        Assert.Equal(("healthy", (string?)null), HealthLogic.Overall(null, false, true, cleaned));
        stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 0, cleaned).Single(p => p.Name == "Evaluator");
        Assert.Equal("ok", stage.Status);
        Assert.Contains("4 orphaned spool file(s) removed", stage.Facts);
        Assert.Empty(HealthRules.Evaluate(view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, cleaned));
    }

    [Fact]
    public void A_raw_bucket_fault_that_paused_admission_is_critical()
    {
        var report = RawBucket(50_000, paused: true);
        Assert.Contains("Admission is paused until they can be removed.", HealthLogic.RawBucketFaultMessage(report));
        Assert.Contains("50,000 consumed not removable · admission paused",
            HealthLogic.Pipeline(null, false, true, "postgres", false, 0, report).Single(p => p.Name == "Evaluator").Facts);

        var view = new HealthView(
            "degraded", null, new HealthKpis(null, null, 0, null, 0, 0, 0), [], null, null, new DuckTier(false, "postgres"),
            false, [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
        Assert.Equal("crit", Assert.Single(HealthRules.Evaluate(
            view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, report)).Severity);
    }

    [Fact]
    public void Malformed_and_rejected_envelopes_are_a_fault_on_the_banner_the_evaluator_stage_and_a_warning()
    {
        var report = new RawBucketStatus
        {
            MalformedItems = 2, UnsafePayloadPaths = 1, FaultSince = new DateTimeOffset(2026, 12, 9, 11, 30, 0, TimeSpan.Zero),
            LastError = "spool envelope x.traces.json names a payload outside the spool directory", ReportedAt = Now,
        };
        Assert.True(report.IsFaulted);

        var (status, msg) = HealthLogic.Overall(null, false, true, report);
        Assert.Equal("degraded", status);
        Assert.Equal(
            "The evaluator found 2 malformed spool envelope(s) since 2026-12-09 11:30 UTC; they are never admitted, and are "
            + "removed with their payload once past the orphan grace period. "
            + "The evaluator rejected 1 spool envelope(s) naming a payload outside the spool directory; the payload is "
            + "never read or removed. Inspect and remove the envelope(s). "
            + "Last error: spool envelope x.traces.json names a payload outside the spool directory", msg);
        var stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 0, report).Single(p => p.Name == "Evaluator");
        Assert.Equal("warn", stage.Status);
        Assert.Equal(
            [".NET workers", "0 quarantined", "2 malformed spool envelope(s)",
                "1 spool envelope(s) with a payload outside the spool"],
            stage.Facts);
        var view = new HealthView(
            "degraded", msg, new HealthKpis(null, null, 0, null, 0, 0, 0), [], null, null, new DuckTier(false, "postgres"),
            false, [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
        var condition = Assert.Single(HealthRules.Evaluate(
            view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, report));
        Assert.Equal((HealthRuleKeys.RawBucketFault, "warn", msg), (condition.Rule, condition.Severity, condition.Message));
    }

    [Fact]
    public void A_spool_directory_that_cannot_be_listed_is_critical()
    {
        var report = new RawBucketStatus
        {
            SpoolUnreadable = true, FaultSince = new DateTimeOffset(2026, 12, 9, 11, 30, 0, TimeSpan.Zero),
            LastError = "Access to the path is denied.", ReportedAt = Now,
        };
        Assert.True(report.IsFaulted);

        var (status, msg) = HealthLogic.Overall(null, false, true, report);
        Assert.Equal("degraded", status);
        Assert.Equal(
            "The evaluator cannot list the spool directory since 2026-12-09 11:30 UTC, so nothing is admitted; check the "
            + "evaluator's read access to the spool directory. Last error: Access to the path is denied.", msg);
        var stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 0, report).Single(p => p.Name == "Evaluator");
        Assert.Equal("warn", stage.Status);
        Assert.Contains("spool directory cannot be listed", stage.Facts);
        var view = new HealthView(
            "degraded", msg, new HealthKpis(null, null, 0, null, 0, 0, 0), [], null, null, new DuckTier(false, "postgres"),
            false, [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
        var condition = Assert.Single(HealthRules.Evaluate(
            view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, report));
        Assert.Equal((HealthRuleKeys.RawBucketFault, "crit", msg), (condition.Rule, condition.Severity, condition.Message));
    }

    // ----- components -----

    [Fact]
    public void Component_without_a_matching_pod_keeps_the_static_status_and_no_live_fields()
    {
        var c = HealthLogic.Component("API", "api", "serves UI", "ok", [Pod("x-collector-1")], Now);
        Assert.Equal(new ComponentHealth("API", "serves UI", "ok", null, null, null, null, null), c);
    }

    [Fact]
    public void Component_sums_matched_pods_and_takes_uptime_from_the_oldest()
    {
        var pods = new[]
        {
            Pod("obs-tamp-observer-api-a", cpu: 10, mem: 100, restarts: 1, started: Now.AddDays(-2).AddHours(-3)),
            Pod("obs-tamp-observer-api-b", cpu: 5, mem: 50, restarts: 2, started: Now.AddHours(-1)),
            Pod("obs-tamp-observer-evaluator-c", cpu: 99, mem: 999),
        };
        var c = HealthLogic.Component("API", "api", "serves UI", "ok", pods, Now);
        Assert.Equal("ok", c.Status);
        Assert.Equal("2 / 2", c.RunningDesired);
        Assert.Equal(15, c.CpuMillicores);
        Assert.Equal(150, c.MemoryBytes);
        Assert.Equal(3, c.Restarts);
        Assert.Equal("2d 3h", c.Uptime);
    }

    [Fact]
    public void Component_with_a_pod_not_ready_is_degraded_and_metrics_stay_null_when_unreported()
    {
        var pods = new[] { Pod("x-api-a", ready: false), Pod("x-api-b") };
        var c = HealthLogic.Component("API", "api", "s", "ok", pods, Now);
        Assert.Equal("warn", c.Status);
        Assert.Equal("1 / 2", c.RunningDesired);
        Assert.Null(c.CpuMillicores);
        Assert.Null(c.MemoryBytes);
        Assert.Null(c.Uptime);

        // A component already critical stays critical rather than being softened to a warning.
        Assert.Equal("crit", HealthLogic.Component("Valkey", "valkey", "s", "crit", [Pod("x-valkey-0", ready: false)], Now).Status);
    }

    [Theory]
    [InlineData(90_000, "1d 1h")]
    [InlineData(3_660, "1h 1m")]
    [InlineData(120, "2m")]
    [InlineData(42, "42s")]
    [InlineData(-5, "0s")]
    public void Uptime_shows_the_two_largest_units(int seconds, string expected) =>
        Assert.Equal(expected, HealthLogic.FormatUptime(TimeSpan.FromSeconds(seconds)));

    private static PodMetrics Pod(
        string name, double? cpu = null, long? mem = null, int restarts = 0, DateTimeOffset? started = null, bool ready = true) =>
        new(name, cpu, mem, restarts, started, ready, Running: true);

    // ----- thresholds and windows -----

    [Fact]
    public void Thresholds_fall_back_to_design_defaults_for_missing_or_bad_values()
    {
        Assert.Equal(HealthThresholds.Default, HealthLogic.Thresholds(null, null));
        Assert.Equal(new HealthThresholds(10, 30), HealthLogic.Thresholds("nope", "-3"));
        Assert.Equal(new HealthThresholds(2.5, 60), HealthLogic.Thresholds("2.5", "60"));
    }

    [Theory]
    [InlineData(null, "1h", 1)]
    [InlineData("bogus", "1h", 1)]
    [InlineData("6h", "6h", 6)]
    [InlineData(" 24H ", "24h", 24)]
    public void Window_accepts_1h_6h_24h_and_defaults_to_1h(string? raw, string label, int hours)
    {
        var w = HealthLogic.Window(raw);
        Assert.Equal(label, w.Label);
        Assert.Equal(TimeSpan.FromHours(hours), w.Span);
        Assert.Equal(60, w.Buckets);
    }

    [Fact]
    public void Complete_window_ends_on_the_last_whole_rollup_minute()
    {
        var w = HealthLogic.CompleteWindow(Now, TimeSpan.FromHours(1));
        var end = new DateTimeOffset(2026, 12, 8, 12, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
        Assert.Equal(end, w.EndUnixNano);
        Assert.Equal(end - 3_600_000_000_000L, w.StartUnixNano);
    }

    // ----- rollup shaping -----

    private static IngestHealthBucket Bucket(long start, long spans, long logs, long errors, long[] admit, long admitMax) =>
        new(start, new Dictionary<string, long> { ["span"] = spans, ["log"] = logs }, errors, 0, admit, admitMax);

    private static long[] Waits(params long[] nanos)
    {
        var h = LatencyHistogram.Empty();
        foreach (var n in nanos) LatencyHistogram.Observe(h, n);
        return h;
    }

    [Fact]
    public void Kpis_are_null_without_a_rollup()
    {
        Assert.Equal(((double?)null, (double?)null), HealthLogic.Kpis(null, HealthLogic.KpiWindow));
    }

    [Fact]
    public void Kpis_rate_counts_every_signal_and_freshness_is_null_when_no_wait_was_recorded()
    {
        var buckets = new[] { Bucket(0, spans: 600, logs: 300, errors: 5, LatencyHistogram.Empty(), 0) };
        var (rate, fresh) = HealthLogic.Kpis(buckets, TimeSpan.FromMinutes(15));
        Assert.Equal(1.0, rate); // 900 events / 900 s
        Assert.Null(fresh);       // unknown, not zero
    }

    [Fact]
    public void Kpis_freshness_is_the_p95_of_the_summed_wait()
    {
        var buckets = new[] { Bucket(0, 1, 0, 0, Waits(2_000_000_000), 2_000_000_000) };
        var (_, fresh) = HealthLogic.Kpis(buckets, TimeSpan.FromMinutes(15));
        Assert.NotNull(fresh);
        Assert.InRange(fresh!.Value, 1.0, 2.2); // 2 s lands in the [1.07 s, 2.15 s) band
    }

    [Fact]
    public void History_is_null_without_a_rollup()
    {
        Assert.Null(HealthLogic.History(null, HealthLogic.Window("1h"), HealthThresholds.Default));
        Assert.Null(HealthLogic.History([], HealthLogic.Window("1h"), HealthThresholds.Default));
    }

    [Fact]
    public void History_draws_a_rate_per_signal_and_leaves_unknown_waits_null()
    {
        var w = new HistoryWindow("1h", TimeSpan.FromMinutes(2), 2);
        var buckets = new[]
        {
            Bucket(1_000, spans: 120, logs: 60, errors: 6, Waits(500_000_000), 500_000_000),
            Bucket(61_000, spans: 0, logs: 0, errors: 0, LatencyHistogram.Empty(), 0),
        };
        var h = HealthLogic.History(buckets, w, new HealthThresholds(10, 30))!;

        Assert.Equal("1h", h.Window);
        Assert.Equal(1_000, h.StartUnixNano);
        Assert.Equal(60, h.BucketSeconds);
        Assert.Equal(new[] { "span", "log", "metric", "error", "replay" }, h.Throughput.Select(t => t.Signal));
        Assert.Equal(new[] { 2.0, 0.0 }, h.Throughput[0].PerSecond);
        Assert.Equal(new[] { 1.0, 0.0 }, h.Throughput[1].PerSecond);
        Assert.Equal(new[] { 0.0, 0.0 }, h.Throughput[2].PerSecond); // no metric rows: a true zero
        Assert.Equal(new[] { 0.1, 0.0 }, h.Throughput[3].PerSecond);
        Assert.Null(h.Throughput[4].PerSecond);
        Assert.Equal(HealthLogic.ReplayNote, h.Throughput[4].Note);

        Assert.NotNull(h.FreshnessP95Sec[0]);
        Assert.Null(h.FreshnessP95Sec[1]);
        Assert.Equal(0.5, h.RawBucketWaitMaxSec[0]);
        Assert.Null(h.RawBucketWaitMaxSec[1]);
        Assert.Equal(10, h.FreshnessTargetSec);
        Assert.Equal(30, h.LagThresholdSec);
    }

    // ----- retention -----

    private static readonly long DayNano = 86_400_000_000_000L;
    private static long DaysAgo(double days) => Now.ToUnixTimeMilliseconds() * 1_000_000L - (long)(days * DayNano);

    private static RetentionStatus Status(DateTimeOffset? lastRun, string? error = null) => new()
    {
        TelemetryRetentionDays = 30,
        RollupRetentionDays = 90,
        IntervalMinutes = 60,
        LastRunAt = lastRun,
        LastTelemetryRemoved = 7,
        LastRollupRemoved = 3,
        LastError = error,
    };

    private static readonly RetentionInventoryRow[] Inventory =
    [
        new("spans", 1000, DaysAgo(10)),
        new("logs", 2000, DaysAgo(40)),   // older than 30 d + slack: purges are not keeping up
        new("metrics", null, null),       // table not created yet
        new("rollup", 300, DaysAgo(80)),
    ];

    [Fact]
    public void Retention_without_a_scheduler_report_invents_no_keep_window()
    {
        var r = HealthLogic.Retention(Inventory, status: null, Now);
        Assert.Equal("off", r.Status);
        Assert.Null(r.IntervalMinutes);
        Assert.Null(r.NextPurgeAt);
        Assert.Null(r.LastPurgeRemoved);
        Assert.All(r.Types, t => Assert.Null(t.KeepDays));
        Assert.All(r.Types, t => Assert.Equal("off", t.Status));
        Assert.Equal(HealthLogic.VolumeNote, r.VolumeNote);
    }

    [Fact]
    public void Retention_reports_keep_size_oldest_and_the_next_purge()
    {
        var lastRun = Now.AddMinutes(-20);
        var r = HealthLogic.Retention(Inventory, Status(lastRun), Now);

        Assert.Equal("ok", r.Status);
        Assert.Null(r.Note);
        Assert.Equal(lastRun, r.LastPurgeAt);
        Assert.Equal(lastRun.AddHours(1), r.NextPurgeAt);
        Assert.Equal(10, r.LastPurgeRemoved);

        var spans = r.Types.Single(t => t.Type == "spans");
        Assert.Equal(("Spans", 30, 1000L, "ok"), (spans.Label, spans.KeepDays, spans.SizeBytes!.Value, spans.Status));
        Assert.Equal(Now.AddDays(-10).ToUnixTimeMilliseconds(), spans.Oldest!.Value.ToUnixTimeMilliseconds());

        Assert.Equal("warn", r.Types.Single(t => t.Type == "logs").Status);
        var metrics = r.Types.Single(t => t.Type == "metrics");
        Assert.Equal(("ok", "No records."), (metrics.Status, metrics.Note));
        var rollup = r.Types.Single(t => t.Type == "rollup");
        Assert.Equal((90, "ok"), (rollup.KeepDays!.Value, rollup.Status));
    }

    [Fact]
    public void Retention_flags_a_missed_pass_and_a_failed_pass()
    {
        var overdue = HealthLogic.Retention(Inventory, Status(Now.AddHours(-3)), Now);
        Assert.Equal("warn", overdue.Status);
        Assert.Contains("missed", overdue.Note);

        var failed = HealthLogic.Retention(Inventory, Status(Now.AddMinutes(-5), "rollup prune failed: boom"), Now);
        Assert.Equal("warn", failed.Status);
        Assert.Equal("The last pass failed: rollup prune failed: boom", failed.Note);

        var neverRan = HealthLogic.Retention(null, Status(lastRun: null), Now);
        Assert.Equal("off", neverRan.Status);
        Assert.Empty(neverRan.Types);
    }

    [Fact]
    public void Scheduler_state_is_off_failed_missed_or_ok()
    {
        Assert.Equal("off", HealthLogic.SchedulerState(null, Now));
        Assert.Equal("off", HealthLogic.SchedulerState(Status(lastRun: null), Now));
        Assert.Equal("failed", HealthLogic.SchedulerState(Status(Now.AddHours(-3), "boom"), Now)); // failed wins
        Assert.Equal("missed", HealthLogic.SchedulerState(Status(Now.AddHours(-2).AddSeconds(-1)), Now));
        Assert.Equal("ok", HealthLogic.SchedulerState(Status(Now.AddHours(-2)), Now));
        var noInterval = Status(Now.AddDays(-9));
        noInterval.IntervalMinutes = 0;
        Assert.Equal("ok", HealthLogic.SchedulerState(noInterval, Now));
    }

    [Fact]
    public void Retention_shows_the_health_event_log_with_its_own_keep_window()
    {
        RetentionInventoryRow[] inventory = [new("health-events", 64, DaysAgo(3))];
        var status = Status(Now.AddMinutes(-10));
        status.HealthEventRetentionDays = 14;
        status.LastHealthEventsRemoved = 5;

        var r = HealthLogic.Retention(inventory, status, Now);
        var row = Assert.Single(r.Types);
        Assert.Equal(("Health events", 14, "ok"), (row.Label, row.KeepDays!.Value, row.Status));
        Assert.Equal(15, r.LastPurgeRemoved); // 7 telemetry + 3 rollup + 5 health events

        // An evaluator that predates the log reports 0: shown as not reported, not "keep 0 days".
        status.HealthEventRetentionDays = 0;
        var old = Assert.Single(HealthLogic.Retention(inventory, status, Now).Types);
        Assert.Null(old.KeepDays);
        Assert.Equal("off", old.Status);
    }

    [Fact]
    public void Retention_shows_the_alert_history_with_its_own_keep_window()
    {
        RetentionInventoryRow[] inventory = [new("alerts", 128, DaysAgo(40))];
        var status = Status(Now.AddMinutes(-10));
        status.AlertRetentionDays = 30;
        status.LastAlertsRemoved = 2;

        var r = HealthLogic.Retention(inventory, status, Now);
        var row = Assert.Single(r.Types);
        Assert.Equal(("Alert history", 30, "warn"), (row.Label, row.KeepDays!.Value, row.Status)); // 40 days old > 30
        Assert.Equal(12, r.LastPurgeRemoved); // 7 telemetry + 3 rollup + 2 alerts

        // An evaluator that predates the alert history reports 0: not reported, not "keep 0 days".
        status.AlertRetentionDays = 0;
        var old = Assert.Single(HealthLogic.Retention(inventory, status, Now).Types);
        Assert.Equal(((int?)null, "off"), (old.KeepDays, old.Status));
    }
}
