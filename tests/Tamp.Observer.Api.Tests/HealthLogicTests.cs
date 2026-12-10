using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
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
            "healthy", null, new HealthKpis(null, null, 0, null, 0, 0),
            HealthLogic.Pipeline(null, false, true, "postgres", false, 0), null, null, HealthLogic.Tiers(false, "postgres", false),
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
                "healthy", null, new HealthKpis(null, null, 0, null, 0, 0), [], null, null, HealthLogic.Tiers(false, "postgres", false),
                [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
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
            "degraded", msg, new HealthKpis(null, null, 0, null, 0, 0), [], null, null, HealthLogic.Tiers(false, "postgres", false),
            [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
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
            "degraded", msg, new HealthKpis(null, null, 0, null, 0, 0), [], null, null, HealthLogic.Tiers(false, "postgres", false),
            [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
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
            "degraded", null, new HealthKpis(null, null, 0, null, 0, 0), [], null, null, HealthLogic.Tiers(false, "postgres", false),
            [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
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
        Assert.Equal(("warn", StageReasons.PayloadPathRejected), (stage.Status, stage.Reason));
        Assert.Equal(
            [".NET workers", "0 quarantined", "2 malformed spool envelope(s)",
                "1 spool envelope(s) with a payload outside the spool"],
            stage.Facts);
        var view = new HealthView(
            "degraded", msg, new HealthKpis(null, null, 0, null, 0, 0), [], null, null, HealthLogic.Tiers(false, "postgres", false),
            [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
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
        Assert.Equal("critical", status);
        Assert.Equal(
            "The evaluator cannot list the spool directory since 2026-12-09 11:30 UTC, so nothing is admitted; check the "
            + "evaluator's read access to the spool directory. Last error: Access to the path is denied.", msg);
        var stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 0, report).Single(p => p.Name == "Evaluator");
        Assert.Equal(("crit", StageReasons.SpoolUnlistable), (stage.Status, stage.Reason));
        Assert.Contains("spool directory cannot be listed", stage.Facts);
        Assert.Equal("crit", HealthLogic.Components(null, false, true, [], Now, report).Single(c => c.Name == "Evaluator").Status);
        var view = new HealthView(
            "degraded", msg, new HealthKpis(null, null, 0, null, 0, 0), [], null, null, HealthLogic.Tiers(false, "postgres", false),
            [], null, new RetentionView("ok", null, null, null, null, null, [], "note"));
        var condition = Assert.Single(HealthRules.Evaluate(
            view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, report));
        Assert.Equal((HealthRuleKeys.RawBucketFault, "crit", msg), (condition.Rule, condition.Severity, condition.Message));
    }

    // ----- stage reasons (TOBS-119): a warn stage is not always lagging -----

    private static string? ReasonOf(IReadOnlyList<PipelineStage> pipeline, string name) =>
        pipeline.Single(p => p.Name == name).Reason;

    [Fact]
    public void A_healthy_pipeline_carries_no_reason_on_any_stage()
    {
        var pipeline = HealthLogic.Pipeline(Valkey(("raw", 0, "ok")), true, true, "duckdb", clickHouse: true, 0, RawBucket(0));
        Assert.All(pipeline, p => Assert.Equal(("ok", (string?)null), (p.Status, p.Reason)));
    }

    [Fact]
    public void A_lagging_stream_gives_the_valkey_stage_the_lagging_reason()
    {
        var pipeline = HealthLogic.Pipeline(Valkey(("raw", 9000, "warn")), true, true, "postgres", false, 0);
        Assert.Equal(("warn", StageReasons.Lagging), (pipeline.Single(p => p.Name == "Valkey streams").Status, ReasonOf(pipeline, "Valkey streams")));
        Assert.Null(ReasonOf(pipeline, "Evaluator"));
    }

    [Fact]
    public void Unreachable_components_carry_the_unreachable_reason()
    {
        var pipeline = HealthLogic.Pipeline(null, valkeyConfigured: true, postgresOk: false, "postgres", false, 0);
        Assert.Equal(("crit", StageReasons.Unreachable), (pipeline.Single(p => p.Name == "Valkey streams").Status, ReasonOf(pipeline, "Valkey streams")));
        Assert.Equal(("crit", StageReasons.Unreachable), (pipeline.Single(p => p.Name == "Postgres").Status, ReasonOf(pipeline, "Postgres")));
    }

    [Fact]
    public void Unconfigured_optional_tiers_carry_the_not_configured_reason()
    {
        var pipeline = HealthLogic.Pipeline(null, valkeyConfigured: false, postgresOk: true, "postgres", clickHouse: false, 0);
        foreach (var name in new[] { "Valkey streams", "DuckDB", "ClickHouse" })
            Assert.Equal(("off", StageReasons.NotConfigured), (pipeline.Single(p => p.Name == name).Status, ReasonOf(pipeline, name)));
    }

    [Fact]
    public void A_raw_bucket_fault_gives_the_evaluator_stage_the_delete_failing_reason_not_lagging()
    {
        var stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 0, RawBucket(3)).Single(p => p.Name == "Evaluator");
        Assert.Equal(("warn", StageReasons.DeleteFailing), (stage.Status, stage.Reason));
    }

    [Fact]
    public void A_raw_bucket_fault_that_paused_admission_makes_the_evaluator_stage_critical_with_the_admission_paused_reason()
    {
        // Critical, matching the health event the same fault raises (HealthRules: crit once admission has paused).
        var stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 0, RawBucket(50_000, paused: true)).Single(p => p.Name == "Evaluator");
        Assert.Equal(("crit", StageReasons.AdmissionPaused), (stage.Status, stage.Reason));
    }

    [Fact]
    public void Raw_bucket_fault_status_is_crit_when_admission_paused_warn_when_held_else_ok()
    {
        Assert.Equal("ok", HealthLogic.RawBucketFaultStatus(null));
        Assert.Equal("ok", HealthLogic.RawBucketFaultStatus(RawBucket(0)));
        Assert.Equal("ok", HealthLogic.RawBucketFaultStatus(RawBucket(0, paused: true)));
        Assert.Equal("warn", HealthLogic.RawBucketFaultStatus(RawBucket(3)));
        Assert.Equal("crit", HealthLogic.RawBucketFaultStatus(RawBucket(3, paused: true)));
    }

    private static string EvaluatorRow(ValkeyHealth? valkey, RawBucketStatus? report) =>
        HealthLogic.Components(valkey, valkey is not null, postgresOk: true, [], Now, report).Single(c => c.Name == "Evaluator").Status;

    [Fact]
    public void The_evaluator_component_row_reflects_the_raw_bucket_fault_not_only_lag()
    {
        Assert.Equal("ok", EvaluatorRow(null, null));
        Assert.Equal("ok", EvaluatorRow(null, RawBucket(0)));
        Assert.Equal("warn", EvaluatorRow(Valkey(("raw", 9000, "warn")), null));
        Assert.Equal("warn", EvaluatorRow(null, RawBucket(3)));
        Assert.Equal("crit", EvaluatorRow(null, RawBucket(3, paused: true)));
        // The worse of the two wins: a paused fault is critical even while a stream also lags.
        Assert.Equal("crit", EvaluatorRow(Valkey(("raw", 9000, "warn")), RawBucket(3, paused: true)));
        Assert.Equal("warn", EvaluatorRow(Valkey(("raw", 9000, "warn")), RawBucket(3)));
    }

    [Fact]
    public void The_evaluator_component_row_and_stage_agree_on_a_raw_bucket_fault()
    {
        foreach (var report in new[] { RawBucket(0), RawBucket(3), RawBucket(3, paused: true) })
            Assert.Equal(
                HealthLogic.Pipeline(null, false, true, "postgres", false, 0, report).Single(p => p.Name == "Evaluator").Status,
                EvaluatorRow(null, report));
    }

    [Fact]
    public void Reason_helpers_map_each_state()
    {
        Assert.Equal(StageReasons.NotConfigured, HealthLogic.ValkeyReason("off"));
        Assert.Equal(StageReasons.Unreachable, HealthLogic.ValkeyReason("crit"));
        Assert.Equal(StageReasons.Lagging, HealthLogic.ValkeyReason("warn"));
        Assert.Null(HealthLogic.ValkeyReason("ok"));
        Assert.Null(HealthLogic.RawBucketReason(null));
        Assert.Null(HealthLogic.RawBucketReason(RawBucket(0)));
        Assert.Null(HealthLogic.RawBucketReason(RawBucket(0, paused: true)));
        Assert.Equal(StageReasons.DeleteFailing, HealthLogic.RawBucketReason(RawBucket(1)));
        Assert.Equal(StageReasons.AdmissionPaused, HealthLogic.RawBucketReason(RawBucket(1, paused: true)));
        Assert.Equal(StageReasons.ReadFailing, HealthLogic.RawBucketReason(new RawBucketStatus { UnreadableItems = 2 }));
        Assert.Equal(StageReasons.OrphansUndeletable, HealthLogic.RawBucketReason(new RawBucketStatus { UndeletableOrphans = 1 }));
        Assert.Equal(StageReasons.SpoolUnlistable, HealthLogic.RawBucketReason(new RawBucketStatus { SpoolUnreadable = true }));
        Assert.Equal(StageReasons.MalformedEnvelopes, HealthLogic.RawBucketReason(new RawBucketStatus { MalformedItems = 1 }));
        Assert.Equal(StageReasons.PayloadPathRejected, HealthLogic.RawBucketReason(new RawBucketStatus { UnsafePayloadPaths = 1 }));
        // Removed orphans alone are not a fault: no reason.
        Assert.Null(HealthLogic.RawBucketReason(new RawBucketStatus { OrphansRemoved = 4 }));
    }

    // ----- several raw-bucket faults at once (TOBS-118 and TOBS-123 kinds): the worst wins, on the stage and the row
    // alike -----

    public static TheoryData<RawBucketStatus, string, string> RawBucketFaultKinds => new()
    {
        { new RawBucketStatus { UndeletableOrphans = 1 }, "warn", StageReasons.OrphansUndeletable },
        { new RawBucketStatus { UnreadableItems = 2 }, "warn", StageReasons.ReadFailing },
        { new RawBucketStatus { UnreadableItems = 2, UndeletableOrphans = 1 }, "warn", StageReasons.ReadFailing },
        { new RawBucketStatus { HeldItems = 3 }, "warn", StageReasons.DeleteFailing },
        { new RawBucketStatus { HeldItems = 3, UnreadableItems = 2, UndeletableOrphans = 1 }, "warn", StageReasons.DeleteFailing },
        { new RawBucketStatus { HeldItems = 3, UnreadableItems = 2, UndeletableOrphans = 1, AdmissionPaused = true }, "crit", StageReasons.AdmissionPaused },
        // TOBS-123 kinds.
        { new RawBucketStatus { MalformedItems = 2 }, "warn", StageReasons.MalformedEnvelopes },
        { new RawBucketStatus { MalformedItems = 2, UndeletableOrphans = 1 }, "warn", StageReasons.MalformedEnvelopes },
        { new RawBucketStatus { UnsafePayloadPaths = 1 }, "warn", StageReasons.PayloadPathRejected },
        { new RawBucketStatus { UnsafePayloadPaths = 1, MalformedItems = 2, UndeletableOrphans = 1 }, "warn", StageReasons.PayloadPathRejected },
        { new RawBucketStatus { UnreadableItems = 2, UnsafePayloadPaths = 1 }, "warn", StageReasons.ReadFailing },
        { new RawBucketStatus { SpoolUnreadable = true }, "crit", StageReasons.SpoolUnlistable },
        { new RawBucketStatus { SpoolUnreadable = true, HeldItems = 3, AdmissionPaused = true }, "crit", StageReasons.SpoolUnlistable },
    };

    [Theory]
    [MemberData(nameof(RawBucketFaultKinds))]
    public void Each_raw_bucket_fault_kind_gives_the_evaluator_stage_and_row_the_worst_status_and_reason(
        RawBucketStatus report, string status, string reason)
    {
        var stage = HealthLogic.Pipeline(null, false, true, "postgres", false, 0, report).Single(p => p.Name == "Evaluator");
        Assert.Equal((status, reason), (stage.Status, stage.Reason));
        Assert.Equal(status, EvaluatorRow(null, report));
        // A lagging stream on top never lowers the row, and never raises a warn fault past warn.
        Assert.Equal(status, EvaluatorRow(Valkey(("raw", 9000, "warn")), report));
    }

    // ----- one health event per raw-bucket fault (TOBS-119) -----

    private static IReadOnlyList<HealthCondition> Conditions(ValkeyHealth? valkey, RawBucketStatus? report, IReadOnlyList<PodMetrics>? pods = null)
    {
        var view = new HealthView(
            "degraded", null, new HealthKpis(null, null, 0, null, 0, 0), [], valkey, null, HealthLogic.Tiers(false, "postgres", false),
            HealthLogic.Components(valkey, valkey is not null, postgresOk: true, pods ?? [], Now, report), null,
            new RetentionView("ok", null, null, null, null, null, [], "note"));
        return HealthRules.Evaluate(view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, report);
    }

    [Theory]
    [MemberData(nameof(RawBucketFaultKinds))]
    public void A_raw_bucket_fault_alone_opens_only_the_raw_bucket_event_not_an_evaluator_status_event(
        RawBucketStatus report, string status, string reason)
    {
        _ = reason;
        var condition = Assert.Single(Conditions(null, report));
        Assert.Equal(("Raw bucket", HealthRuleKeys.RawBucketFault, status), (condition.Component, condition.Rule, condition.Severity));
    }

    [Fact]
    public void Valkey_lag_still_opens_the_evaluator_status_event_with_or_without_a_raw_bucket_fault()
    {
        var lag = Valkey(("raw", 9000, "warn"));
        var alone = Assert.Single(Conditions(lag, null));
        Assert.Equal(("Evaluator", HealthRuleKeys.Status, "warn", "Evaluator is degraded."), (alone.Component, alone.Rule, alone.Severity, alone.Message));

        // With a paused-admission fault too: the fault's own event is critical, and the Evaluator event stays the
        // lag's warning rather than taking the fault's severity.
        var both = Conditions(lag, RawBucket(3, paused: true));
        Assert.Equal(2, both.Count);
        Assert.Contains(both, c => c is { Component: "Evaluator", Rule: HealthRuleKeys.Status, Severity: "warn", Message: "Evaluator is degraded." });
        Assert.Contains(both, c => c is { Component: "Raw bucket", Rule: HealthRuleKeys.RawBucketFault, Severity: "crit" });
    }

    [Fact]
    public void A_not_ready_evaluator_pod_still_opens_its_status_event_alongside_a_raw_bucket_fault()
    {
        var pods = new[] { Pod("obs-tamp-observer-evaluator-a", ready: false) };
        var conditions = Conditions(null, RawBucket(3), pods);
        Assert.Contains(conditions, c => c is { Component: "Evaluator", Rule: HealthRuleKeys.Status, Severity: "warn", Message: "Evaluator is degraded (0 / 1 ready)." });
        Assert.Contains(conditions, c => c.Rule == HealthRuleKeys.RawBucketFault);
    }

    [Fact]
    public void The_row_without_the_fault_is_kept_only_where_the_fault_applies_and_is_not_on_the_wire()
    {
        var rows = HealthLogic.Components(Valkey(("raw", 9000, "warn")), true, true, [], Now, RawBucket(3, paused: true));
        var evaluator = rows.Single(c => c.Name == "Evaluator");
        Assert.Equal(("crit", "warn"), (evaluator.Status, evaluator.StatusWithoutRawBucketFault));
        Assert.All(rows.Where(c => c.Name != "Evaluator"), c => Assert.Null(c.StatusWithoutRawBucketFault));
        Assert.Null(HealthLogic.Components(null, false, true, [], Now, null).Single(c => c.Name == "Evaluator").StatusWithoutRawBucketFault);
        Assert.DoesNotContain("statusWithoutRawBucketFault",
            System.Text.Json.JsonSerializer.Serialize(evaluator, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
    }

    [Fact]
    public void A_view_whose_fault_cleared_before_the_rules_ran_still_judges_the_row_by_its_own_status()
    {
        // The report and the rules read the fault separately: with no fault at rule time the row's status stands.
        var view = new HealthView(
            "degraded", null, new HealthKpis(null, null, 0, null, 0, 0), [], null, null, HealthLogic.Tiers(false, "postgres", false),
            HealthLogic.Components(null, false, true, [], Now, RawBucket(3)), null,
            new RetentionView("ok", null, null, null, null, null, [], "note"));
        var condition = Assert.Single(HealthRules.Evaluate(view, null, HealthThresholds.Default, new RestartTracker(RestartTracker.DefaultWindow), Now, null));
        Assert.Equal(("Evaluator", HealthRuleKeys.Status), (condition.Component, condition.Rule));
    }

    [Fact]
    public void A_stage_built_without_a_reason_defaults_to_none()
    {
        Assert.Null(new PipelineStage("Receivers", "ok", [], null).Reason);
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
    public void Retention_judges_the_rollup_against_its_window_plus_the_clock_skew_allowance()
    {
        // TOBS-173: the prune keeps rollup rows for the window plus the past clock-skew bound (TOBS-156), so on an
        // install older than the window the oldest row sits up to a day past 90 days on every pass. Judged against the
        // plain 90 days it warned forever; judged against what the prune keeps, it warns only past that plus the slack.
        var status = Status(Now.AddMinutes(-20));
        status.RollupClockSkewPastMinutes = 24 * 60;
        RetentionView At(double daysOld) =>
            HealthLogic.Retention([new("rollup", 300, DaysAgo(daysOld))], status, Now);

        var kept = Assert.Single(At(91).Types); // exactly what the prune keeps: 90 days + 24 h
        Assert.Equal((90, "ok"), (kept.KeepDays!.Value, kept.Status));
        Assert.Equal("ok", Assert.Single(At(91 + 2 / 24.0).Types).Status); // + two intervals of slack, on the edge
        Assert.Equal("warn", Assert.Single(At(91 + 2 / 24.0 + 1 / 86_400.0).Types).Status); // a second past it

        // Every other type is still judged on its own window, with no skew allowance.
        Assert.Equal("warn", Assert.Single(HealthLogic.Retention([new("spans", 1, DaysAgo(31))], status, Now).Types).Status);
    }

    [Fact]
    public void Retention_takes_the_default_skew_allowance_from_an_evaluator_that_does_not_report_one()
    {
        // An evaluator from before TOBS-173 already keeps the default day on top of the window but does not say so.
        var status = Status(Now.AddMinutes(-20));
        Assert.Null(status.RollupClockSkewPastMinutes);
        Assert.Equal("ok", Assert.Single(HealthLogic.Retention([new("rollup", 300, DaysAgo(91))], status, Now).Types).Status);
        Assert.Equal("warn", Assert.Single(HealthLogic.Retention([new("rollup", 300, DaysAgo(91.2))], status, Now).Types).Status);

        // A reported allowance of zero is honoured, not taken for "not reported".
        status.RollupClockSkewPastMinutes = 0;
        Assert.Equal("ok", Assert.Single(HealthLogic.Retention([new("rollup", 300, DaysAgo(90.05))], status, Now).Types).Status);
        Assert.Equal("warn", Assert.Single(HealthLogic.Retention([new("rollup", 300, DaysAgo(90.1))], status, Now).Types).Status);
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

    [Fact]
    public void Retention_shows_quarantine_with_its_own_keep_window()
    {
        // TOBS-154: the quarantine records' window, longer than the telemetry one, judges the row.
        RetentionInventoryRow[] inventory = [new(RetentionInventory.Quarantine, 8192, DaysAgo(60))];
        var status = Status(Now.AddMinutes(-10));
        status.QuarantineRetentionDays = 90;
        status.LastQuarantineRemoved = 5;

        var r = HealthLogic.Retention(inventory, status, Now);
        var row = Assert.Single(r.Types);
        Assert.Equal(("Quarantine records", 90, 8192L, "ok"), (row.Label, row.KeepDays!.Value, row.SizeBytes!.Value, row.Status));
        Assert.Equal(15, r.LastPurgeRemoved); // 7 telemetry + 3 rollup + 5 quarantine records

        status.QuarantineRetentionDays = 30;
        Assert.Equal("warn", Assert.Single(HealthLogic.Retention(inventory, status, Now).Types).Status); // 60 days old > 30

        // An evaluator that kept quarantine records forever reports 0: not reported, not "keep 0 days".
        status.QuarantineRetentionDays = 0;
        var old = Assert.Single(HealthLogic.Retention(inventory, status, Now).Types);
        Assert.Equal(((int?)null, "off"), (old.KeepDays, old.Status));
    }

    [Fact]
    public void Retention_shows_the_kept_quarantine_bytes_with_their_window_and_size_cap()
    {
        // TOBS-173: the bytes kept with quarantine records have their own window and a total size cap.
        RetentionInventoryRow[] inventory = [new(RetentionInventory.QuarantinePayloads, 4096, DaysAgo(20))];
        var status = Status(Now.AddMinutes(-10));
        status.QuarantinePayloadRetentionDays = 30;
        status.QuarantinePayloadMaxBytes = 1024L * 1024 * 1024;

        var row = Assert.Single(HealthLogic.Retention(inventory, status, Now).Types);
        Assert.Equal(("Quarantine kept bytes", 30, 4096L, "ok"), (row.Label, row.KeepDays!.Value, row.SizeBytes!.Value, row.Status));
        Assert.Equal((1024L * 1024 * 1024, HealthLogic.QuarantinePayloadCapNote), (row.CapBytes!.Value, row.Note));

        status.QuarantinePayloadRetentionDays = 14;
        var overdue = Assert.Single(HealthLogic.Retention(inventory, status, Now).Types);
        Assert.Equal("warn", overdue.Status); // 20 days old > 14; the overdue note wins over the cap note
        Assert.NotEqual(HealthLogic.QuarantinePayloadCapNote, overdue.Note);

        // An evaluator that left the bytes unpruned, or predates reporting them, reports 0: not reported, no cap.
        status.QuarantinePayloadRetentionDays = 0;
        var old = Assert.Single(HealthLogic.Retention(inventory, status, Now).Types);
        Assert.Equal(((int?)null, (long?)null, "off"), (old.KeepDays, old.CapBytes, old.Status));
    }

    // ----- the ClickHouse tier (TOBS-173) -----

    private static readonly RetentionInventoryRow[] PostgresOnClickHouseTier =
    [
        new("spans", 8192, null),          // an empty table the evaluator no longer writes on this tier
        new("logs", 16384, DaysAgo(29)),   // rows from before the tier was dialed up, still ageing out
        new("metrics", 500, DaysAgo(2)),
        new("rollup", 300, DaysAgo(80)),
        new("health-events", 64, DaysAgo(3)),
    ];

    private static ClickHouseInventory ClickHouseTier(params ClickHouseTableUsage[] rows) => new(rows, TimeSpan.FromHours(4));

    [Fact]
    public void On_the_clickhouse_tier_spans_logs_and_the_rollup_copy_are_read_from_clickhouse()
    {
        var clickHouse = ClickHouseTier(
            new("spans", 5_000_000, 900, DaysAgo(30.2)),  // 30 d window + 2 x 4 h TTL merge slack: still ok
            new("logs", 2_000_000, 300, DaysAgo(31)),     // past it: the TTL is not keeping up
            new("rollup", 40_000, 50, DaysAgo(85)));
        var r = HealthLogic.Retention(PostgresOnClickHouseTier, Status(Now.AddMinutes(-10)), Now, clickHouseTier: true, clickHouse: clickHouse);

        Assert.Equal(
            new[]
            {
                ("spans", "clickhouse"), ("logs", "clickhouse"), ("logs", "postgres"), ("metrics", "postgres"),
                ("rollup", "clickhouse"), ("rollup", "postgres"), ("health-events", "postgres"),
            },
            r.Types.Select(t => (t.Type, t.Store)));

        var spans = r.Types.Single(t => t is { Type: "spans", Store: "clickhouse" });
        Assert.Equal((30, 5_000_000L, "ok"), (spans.KeepDays!.Value, spans.SizeBytes!.Value, spans.Status));
        Assert.Equal(Now.AddDays(-30.2).ToUnixTimeMilliseconds(), spans.Oldest!.Value.ToUnixTimeMilliseconds());
        Assert.Equal("warn", r.Types.Single(t => t is { Type: "logs", Store: "clickhouse" }).Status);
        // What Postgres still holds of logs is shown on its own row, judged on its own.
        var pgLogs = r.Types.Single(t => t is { Type: "logs", Store: "postgres" });
        Assert.Equal((16384L, "ok"), (pgLogs.SizeBytes!.Value, pgLogs.Status));
        var copy = r.Types.Single(t => t is { Type: "rollup", Store: "clickhouse" });
        Assert.Equal((90, 40_000L, "ok"), (copy.KeepDays!.Value, copy.SizeBytes!.Value, copy.Status));
    }

    [Fact]
    public void The_clickhouse_rollup_copy_is_judged_against_the_window_plus_the_skew_allowance()
    {
        // Its TTL keeps the same day on top of the window as the Postgres prune (TOBS-156), and the TTL merge
        // interval is its cadence.
        var status = Status(Now.AddMinutes(-10));
        RetentionRow Copy(double daysOld) => HealthLogic.Retention(
            [], status, Now, clickHouseTier: true, clickHouse: ClickHouseTier(new ClickHouseTableUsage("rollup", 1, 1, DaysAgo(daysOld))))
            .Types.Single();

        Assert.Equal("ok", Copy(91 + 8 / 24.0).Status);
        Assert.Equal("warn", Copy(91 + 8 / 24.0 + 1 / 86_400.0).Status);
    }

    [Fact]
    public void Postgres_telemetry_rows_stay_when_clickhouse_does_not_hold_the_type()
    {
        // ClickHouse configured, but its tables were never created: the evaluator is still writing Postgres.
        var r = HealthLogic.Retention(PostgresOnClickHouseTier, Status(Now.AddMinutes(-10)), Now, clickHouseTier: true, clickHouse: ClickHouseTier());
        Assert.Equal(PostgresOnClickHouseTier.Select(i => (i.Type, "postgres")), r.Types.Select(t => (t.Type, t.Store)));
    }

    [Fact]
    public void An_unreadable_clickhouse_tier_says_so_instead_of_reporting_no_records()
    {
        var r = HealthLogic.Retention(PostgresOnClickHouseTier, Status(Now.AddMinutes(-10)), Now, clickHouseTier: true, clickHouse: null);

        var tierRows = r.Types.Where(t => t.Store == "clickhouse").ToList();
        Assert.Equal(new[] { "spans", "logs", "rollup" }, tierRows.Select(t => t.Type));
        Assert.All(tierRows, t => Assert.Equal(("off", HealthLogic.ClickHouseUnreadableNote, (long?)null), (t.Status, t.Note, t.SizeBytes)));
        Assert.Equal(30, tierRows[0].KeepDays);
        // The empty Postgres spans table is still not presented as where spans are kept.
        Assert.DoesNotContain(r.Types, t => t is { Type: "spans", Store: "postgres" });

        // Off the ClickHouse tier nothing changes: every row is Postgres's, empty or not.
        var floor = HealthLogic.Retention(PostgresOnClickHouseTier, Status(Now.AddMinutes(-10)), Now);
        Assert.Equal(PostgresOnClickHouseTier.Select(i => (i.Type, "postgres")), floor.Types.Select(t => (t.Type, t.Store)));
    }

    // ----- replay retention (TOBS-126) -----

    private static ReplayRetentionStatus ReplayStatus(DateTimeOffset? lastRun, string? error = null) => new()
    {
        RetentionDays = 30,
        IntervalMinutes = 60,
        LastRunAt = lastRun,
        LastSessionsRemoved = 4,
        LastError = error,
    };

    [Fact]
    public void Retention_shows_replay_with_the_replay_pass_keep_window()
    {
        RetentionInventoryRow[] inventory = [new(RetentionInventory.Replay, 4096, DaysAgo(12))];
        var r = HealthLogic.Retention(inventory, Status(Now.AddMinutes(-10)), Now, ReplayStatus(Now.AddMinutes(-15)));

        var row = Assert.Single(r.Types);
        Assert.Equal(("Session replay (metadata + blobs)", 30, 4096L, "ok", (string?)null),
            (row.Label, row.KeepDays!.Value, row.SizeBytes!.Value, row.Status, row.Note));
        Assert.Equal(10, r.LastPurgeRemoved); // the evaluator's pass only; replay reports on its own row
    }

    [Fact]
    public void Replay_without_its_own_report_invents_no_keep_window()
    {
        RetentionInventoryRow[] inventory = [new(RetentionInventory.Replay, 4096, DaysAgo(12))];
        // The evaluator's report says nothing about replay: the API's pass has not reported yet.
        var row = Assert.Single(HealthLogic.Retention(inventory, Status(Now.AddMinutes(-10)), Now, replay: null).Types);
        Assert.Equal(((int?)null, "off"), (row.KeepDays, row.Status));

        var zero = ReplayStatus(Now.AddMinutes(-10));
        zero.RetentionDays = 0;
        Assert.Equal("off", Assert.Single(HealthLogic.Retention(inventory, null, Now, zero).Types).Status);
    }

    [Fact]
    public void Replay_flags_old_records_and_a_failed_or_missed_replay_pass()
    {
        RetentionInventoryRow[] stale = [new(RetentionInventory.Replay, 10, DaysAgo(40))];
        var old = Assert.Single(HealthLogic.Retention(stale, null, Now, ReplayStatus(Now.AddMinutes(-5))).Types);
        Assert.Equal("warn", old.Status);

        RetentionInventoryRow[] fresh = [new(RetentionInventory.Replay, 10, DaysAgo(2))];
        var failed = Assert.Single(HealthLogic.Retention(fresh, null, Now, ReplayStatus(Now.AddMinutes(-5), "replay prune failed: disk")).Types);
        Assert.Equal(("warn", "The last replay pass failed: replay prune failed: disk"), (failed.Status, failed.Note));

        var missed = Assert.Single(HealthLogic.Retention(fresh, null, Now, ReplayStatus(Now.AddHours(-3))).Types);
        Assert.Equal(("warn", HealthLogic.ReplayMissedPassNote), (missed.Status, missed.Note));
    }

    [Theory]
    [InlineData(null, null, true, 30)]
    [InlineData("0", "7", false, 7)]
    [InlineData("off", "-3", false, 30)]
    [InlineData("1", "abc", true, 30)]
    [InlineData(" true ", "90", true, 90)]
    public void Replay_retention_settings_default_to_on_and_the_raw_telemetry_window(
        string? enabled, string? days, bool on, int keep)
    {
        var settings = ReplayRetentionSettings.From(key => key switch
        {
            ReplayRetentionSettings.EnabledKey => enabled,
            ReplayRetentionSettings.DaysKey => days,
            _ => null,
        });
        Assert.Equal((on, keep), (settings.Enabled, settings.RetentionDays));
        Assert.Equal((TimeSpan.FromDays(keep), TimeSpan.FromHours(1), ReplayRetention.DefaultBatchSize),
            (settings.Policy.Window, settings.Policy.Interval, settings.Policy.BatchSize));
    }

    // ----- one source of truth for the tiers, and the banner (TOBS-147) -----

    [Theory]
    [InlineData(false, "postgres", false, false, false)]
    [InlineData(true, "duckdb", false, true, false)]
    [InlineData(false, "clickhouse", false, false, true)]
    [InlineData(false, "postgres", true, false, true)]
    public void The_pipeline_and_components_agree_with_the_tier_record(
        bool valkey, string store, bool clickHouse, bool duckOn, bool clickHouseOn)
    {
        var tiers = HealthLogic.Tiers(valkey, store, clickHouse);
        Assert.Equal(new StorageTiers(valkey, store, duckOn, clickHouseOn), tiers);

        var pipeline = HealthLogic.Pipeline(valkey ? Valkey(("raw", 0, "ok")) : null, valkey, true, store, clickHouse, 0);
        Assert.Equal(tiers.DuckDb ? "ok" : "off", pipeline.Single(p => p.Name == "DuckDB").Status);
        Assert.Equal(tiers.ClickHouse ? "ok" : "off", pipeline.Single(p => p.Name == "ClickHouse").Status);
        Assert.Equal(tiers.Valkey ? "ok" : "off", pipeline.Single(p => p.Name == "Valkey streams").Status);

        var components = HealthLogic.Components(valkey ? Valkey(("raw", 0, "ok")) : null, valkey, true, [], Now, null, store);
        Assert.Equal(tiers.Valkey ? "ok" : "off", components.Single(c => c.Name == "Valkey").Status);
        // The API row names DuckDB only when DuckDB is the read store.
        Assert.Equal(tiers.DuckDb, components.Single(c => c.Name == "API").Subtitle.Contains("DuckDB", StringComparison.Ordinal));
    }

    [Fact]
    public void The_api_row_says_which_store_it_reads()
    {
        Assert.Equal("serves UI + reads Postgres", HealthLogic.ApiSubtitle("postgres"));
        Assert.Equal("serves UI + DuckDB in-process", HealthLogic.ApiSubtitle("duckdb"));
        Assert.Equal("serves UI + reads ClickHouse", HealthLogic.ApiSubtitle("clickhouse"));
    }

    [Fact]
    public void A_freshness_p95_over_its_target_degrades_the_banner()
    {
        var (status, msg) = HealthLogic.Overall(null, false, true, null, freshnessP95Sec: 42.5, freshnessTargetSec: 10);
        Assert.Equal("degraded", status);
        Assert.Equal("Freshness p95 is 42.5 s, over the 10 s target: new events are taking longer than that to become queryable.", msg);

        // At or under the target, or unknown, it does not.
        Assert.Equal(("healthy", (string?)null), HealthLogic.Overall(null, false, true, null, 10, 10));
        Assert.Equal(("healthy", (string?)null), HealthLogic.Overall(null, false, true, null, null, 10));
        // A worse fault keeps its own message.
        Assert.Equal("Postgres is unreachable.", HealthLogic.Overall(null, false, false, null, 42.5, 10).Message);
    }

    private static HealthEventRow Event(long id, string severity, DateTimeOffset? ended = null, string component = "Ingest",
        string rule = HealthRuleKeys.Freshness, string message = "Freshness p95 is 40 s, over the 10 s target.") =>
        new(id, component, rule, severity, message, Now.AddMinutes(-id), ended);

    [Fact]
    public void An_open_warning_means_the_banner_cannot_read_healthy()
    {
        var (status, msg) = HealthLogic.WithOpenEvents(("healthy", null), [Event(1, "warn")]);
        Assert.Equal("degraded", status);
        Assert.Equal("Open health event: Ingest, freshness p95 over target. Freshness p95 is 40 s, over the 10 s target.", msg);
    }

    [Fact]
    public void An_open_critical_event_makes_the_banner_critical_and_counts_the_others()
    {
        var (status, msg) = HealthLogic.WithOpenEvents(
            ("degraded", "a stream is backing up"),
            [Event(1, "warn"), Event(2, "crit", component: "Postgres", rule: HealthRuleKeys.Status, message: "Postgres is down."), Event(3, "warn")]);
        Assert.Equal("critical", status);
        Assert.Equal("Open health event: Postgres, component status. Postgres is down. 2 other open health events.", msg);
    }

    [Fact]
    public void Closed_and_informational_events_and_a_worse_live_state_leave_the_banner_alone()
    {
        Assert.Equal(("healthy", (string?)null),
            HealthLogic.WithOpenEvents(("healthy", null), [Event(1, "warn", ended: Now), Event(2, "info")]));
        Assert.Equal(("healthy", (string?)null), HealthLogic.WithOpenEvents(("healthy", null), []));
        Assert.Equal(("degraded", "lagging"), HealthLogic.WithOpenEvents(("degraded", "lagging"), [Event(1, "warn")]));
        Assert.Equal(("critical", "Postgres is unreachable."),
            HealthLogic.WithOpenEvents(("critical", "Postgres is unreachable."), [Event(1, "crit")]));
    }

    // ----- what the evaluator reports of its tiers (TOBS-206) -----

    private static RetentionStatus EvaluatorReport(string? sink, string? rawBucket = "file", long? owed = 0) => new()
    {
        TelemetryRetentionDays = 30, RollupRetentionDays = 90, IntervalMinutes = 60, LastRunAt = Now.AddMinutes(-5),
        Sink = sink, RawBucket = rawBucket, TelemetryWritesOwed = owed,
    };

    [Fact]
    public void An_evaluator_that_does_not_report_its_tiers_reports_none()
    {
        Assert.Null(HealthLogic.Evaluator(null, false, "postgres"));
        Assert.Null(HealthLogic.Evaluator(EvaluatorReport(sink: null), false, "postgres"));
        Assert.Null(HealthLogic.Tiers(false, "postgres", false, EvaluatorReport(sink: null)).Evaluator);
    }

    [Fact]
    public void The_evaluator_tiers_ride_on_the_tier_record()
    {
        var e = HealthLogic.Tiers(false, "postgres", false, EvaluatorReport("postgres")).Evaluator!;
        Assert.Equal(("postgres", "file", 0L, Now.AddMinutes(-5), "ok", (string?)null),
            (e.Sink, e.RawBucket, e.TelemetryWritesOwed, e.ReportedAt, e.Status, e.Note));
        Assert.Empty(e.Warnings);
    }

    [Fact]
    public void Telemetry_owed_to_a_tier_the_evaluator_no_longer_runs_is_reported_as_abandoned()
    {
        var e = HealthLogic.Evaluator(EvaluatorReport("postgres", owed: 3), false, "postgres")!;
        Assert.Equal("warn", e.Status);
        Assert.Equal([HealthLogic.AbandonedTelemetryWarning(3)], e.Warnings);
        Assert.StartsWith("3 admitted items still owed a ClickHouse write", e.Warnings[0]);
        Assert.Contains("abandoned", e.Warnings[0], StringComparison.Ordinal);
        Assert.StartsWith("1 admitted item still owed", HealthLogic.AbandonedTelemetryWarning(1));
        Assert.Null(e.Note);
    }

    [Fact]
    public void Writes_owed_while_the_evaluator_runs_the_tier_are_noted_not_warned()
    {
        var e = HealthLogic.Evaluator(EvaluatorReport("clickhouse", owed: 2), false, "clickhouse")!;
        Assert.Equal(("ok", 2L), (e.Status, e.TelemetryWritesOwed));
        Assert.Empty(e.Warnings);
        Assert.Equal("Waiting for their ClickHouse write: 2 admitted items (in flight, or retried until ClickHouse takes it).", e.Note);
    }

    [Theory]
    [InlineData("clickhouse", "postgres", "The evaluator writes spans and logs to ClickHouse, but the API reads postgres")]
    [InlineData("clickhouse", "duckdb", "The evaluator writes spans and logs to ClickHouse, but the API reads duckdb")]
    [InlineData("postgres", "clickhouse", "The API reads ClickHouse, but the evaluator writes Postgres only")]
    public void A_sink_the_api_does_not_read_is_a_warning(string sink, string store, string warning)
    {
        var e = HealthLogic.Evaluator(EvaluatorReport(sink), false, store)!;
        Assert.Equal("warn", e.Status);
        Assert.StartsWith(warning, Assert.Single(e.Warnings));
    }

    [Theory]
    [InlineData("valkey", false, "The evaluator drains Valkey, but the API has no Valkey configured")]
    [InlineData("file", true, "The API reports on Valkey streams, but the evaluator drains the file spool")]
    public void A_raw_bucket_the_api_does_not_report_on_is_a_warning(string rawBucket, bool apiValkey, string warning)
    {
        var e = HealthLogic.Evaluator(EvaluatorReport("postgres", rawBucket), apiValkey, "postgres")!;
        Assert.Equal("warn", e.Status);
        Assert.StartsWith(warning, Assert.Single(e.Warnings));
        Assert.Equal("ok", HealthLogic.Evaluator(EvaluatorReport("postgres", rawBucket), !apiValkey, "postgres")!.Status);
    }
}
