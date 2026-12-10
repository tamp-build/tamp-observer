using Tamp.Observer.Evaluator;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-214, the pure halves of the <c>quarantine-readmit</c> one-shot: which quarantine reasons are tier failures it
/// may re-admit (every reason the evaluator and the raw buckets write is classified here), how its arguments parse, and
/// that it refuses to run without the ClickHouse telemetry tier.
/// </summary>
public sealed class QuarantineReadmitOptionsTests
{
    public static TheoryData<string, string> Reasons => new()
    {
        // The tier failures (IngestEvaluator.QuarantineUnlandedTelemetryAsync): switched off, or given up at the limit.
        { IngestEvaluator.TelemetryNeverReachedTierPrefix + IngestEvaluator.TierSwitchedOffReason, QuarantineReasons.TierSwitchedOff },
        { IngestEvaluator.TelemetryNeverReachedTierPrefix + "failed 3 times without being consumed (limit 3); last error: UNKNOWN_TABLE",
            QuarantineReasons.TierGaveUp },
        { IngestEvaluator.TelemetryNeverReachedTierPrefix + "delivered 10 times without being consumed (limit 10); last error: boom",
            QuarantineReasons.TierGaveUp },
        // Content: one resource refused (IngestEvaluator.AdmitAsync).
        { "missing tamp.project.key", QuarantineReasons.Content },
        { "unknown project 'ghost'", QuarantineReasons.Content },
        { "missing service.name", QuarantineReasons.Content },
        // Content: a whole item (IngestEvaluator.EvaluateAsync, and the raw buckets giving up before admission).
        { "unparseable OTLP payload: Protocol message contained an invalid tag (zero).", QuarantineReasons.Content },
        { "no resource in payload", QuarantineReasons.Content },
        { "failed 10 times without being consumed (limit 10); last error: boom", QuarantineReasons.Content },
        { "delivered 10 times without being consumed (limit 10); last error: boom", QuarantineReasons.Content },
        // A reason that merely mentions the tier is not one.
        { "unknown project 'admitted to the system of record, but its telemetry never reached the telemetry tier: '", QuarantineReasons.Content },
    };

    [Theory]
    [MemberData(nameof(Reasons))]
    public void Every_reason_the_evaluator_writes_is_classified(string reason, string category)
    {
        Assert.Equal(category, QuarantineReasons.Classify(reason));
        Assert.Equal(category != QuarantineReasons.Content, QuarantineReasons.IsTierFailure(reason));
    }

    [Fact]
    public void The_missing_key_reasons_match_what_the_evaluator_writes()
    {
        Assert.Equal("missing tamp.project.key", $"missing {ResourceKeys.ProjectKey}");
        Assert.Equal("missing service.name", $"missing {ResourceKeys.ServiceName}");
    }

    [Fact]
    public void No_arguments_is_a_real_run_over_everything()
    {
        Assert.True(QuarantineReadmitOptions.TryParse([], out var options, out var error));
        Assert.Null(error);
        Assert.Equal(new QuarantineReadmitOptions(), options);
    }

    [Fact]
    public void Every_flag_parses()
    {
        Assert.True(QuarantineReadmitOptions.TryParse(
            ["--project", "  shop  ", "--dry-run", "--since", "2026-12-01"], out var options, out _));
        Assert.Equal(new QuarantineReadmitOptions(true, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), "shop"), options);
    }

    [Theory]
    [InlineData("2026-12-01T08:30:00Z", 8)]
    [InlineData("2026-12-01T08:30:00", 8)] // no offset reads as UTC
    [InlineData("2026-12-01T08:30:00+02:00", 6)]
    public void Since_is_a_point_in_time(string value, int utcHour)
    {
        Assert.True(QuarantineReadmitOptions.TryParse(["--since", value], out var options, out _));
        Assert.Equal(new DateTimeOffset(2026, 12, 1, utcHour, 30, 0, TimeSpan.Zero), options.Since);
    }

    [Theory]
    [InlineData("--since")]
    [InlineData("--since", "yesterday")]
    [InlineData("--project")]
    [InlineData("--project", "   ")]
    [InlineData("--force")]
    [InlineData("shop")]
    public void Bad_arguments_are_refused_with_a_reason(params string[] args)
    {
        Assert.False(QuarantineReadmitOptions.TryParse(args, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("")]
    public void It_refuses_to_run_without_the_ClickHouse_tier(string sink)
    {
        var refusal = QuarantineReadmission.Refusal(sink);
        Assert.NotNull(refusal);
        Assert.Contains($"OBSERVER_SINK={sink}", refusal);
    }

    [Fact]
    public void It_runs_with_the_ClickHouse_tier() => Assert.Null(QuarantineReadmission.Refusal("clickhouse"));

    [Fact]
    public void The_report_counts_per_category_and_outcome()
    {
        var report = new QuarantineReadmitReport(DryRun: true,
        [
            new ReadmitGroup("r1", "shop", "traces", QuarantineReasons.TierSwitchedOff, 2, 5, ReadmitOutcome.WouldReadmit),
            new ReadmitGroup("r2", "shop", "logs", QuarantineReasons.TierSwitchedOff, 1, 1, ReadmitOutcome.AlreadyInTier),
            new ReadmitGroup("r3", "gone", "logs", QuarantineReasons.TierGaveUp, 1, 4, ReadmitOutcome.ProjectGone),
        ], ContentRecordsLeft: 7);

        var lines = report.Lines().ToList();

        Assert.Equal(2, report.RecordsReadmitted);
        Assert.Equal("would re-admit: receipt r1, project 'shop', traces, 2 resource(s), 5 record(s) [tier-switched-off]", lines[0]);
        Assert.Contains("tier-switched-off: would re-admit 2 resource(s), would remove 1 already in the tier, left 0 in quarantine", lines);
        Assert.Contains("tier-gave-up: would re-admit 0 resource(s), would remove 0 already in the tier, left 1 in quarantine", lines);
        Assert.Equal("quarantine-readmit (dry run): would re-admit 2 quarantined resource(s) into the telemetry tier; "
            + "7 record(s) quarantined for their content are not re-admitted", lines[^1]);
    }
}
