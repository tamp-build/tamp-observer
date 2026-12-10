namespace Tamp.Observer.Domain;

/// <summary>
/// What the retention scheduler (TOBS-24) last did, written by the evaluator after every pass so the API can show
/// the retention schedule on the Storage and health page (TOBS-33) without guessing at the evaluator's
/// configuration. One document per installation. Absent until the first pass completes, which the page reports
/// as "not reported yet" rather than inventing a schedule.
/// </summary>
public class RetentionStatus
{
    /// <summary>Singleton identity; there is one retention scheduler per installation.</summary>
    public string Id { get; set; } = SingletonId;

    public const string SingletonId = "retention";

    /// <summary>Raw spans, logs and metric points older than this many days are purged.</summary>
    public int TelemetryRetentionDays { get; set; }

    /// <summary>The rollup keep window in days. Rows are bucketed by chart time, which may sit up to the past clock-skew
    /// bound before the events were received (TOBS-156), so the prune keeps each row for this many days plus
    /// <see cref="RollupClockSkewPastMinutes"/>: the window measured from when the events were received.</summary>
    public int RollupRetentionDays { get; set; }

    /// <summary>The past clock-skew bound, in minutes (rounded up), the rollup prune allows on top of
    /// <see cref="RollupRetentionDays"/> (TOBS-173). Null when the evaluator that wrote this report did not say, which the
    /// page reads as the default bound every evaluator since TOBS-156 applies unless configured otherwise.</summary>
    public int? RollupClockSkewPastMinutes { get; set; }

    /// <summary>Closed health events (TOBS-33) older than this many days are purged. 0 when the evaluator that
    /// wrote this report predates the health-event log, which the page shows as "not reported".</summary>
    public int HealthEventRetentionDays { get; set; }

    /// <summary>Alert history rows (TOBS-99) fired more than this many days ago are purged. 0 when the evaluator that
    /// wrote this report predates the alert history, which the page shows as "not reported".</summary>
    public int AlertRetentionDays { get; set; }

    /// <summary>Quarantine records (TOBS-154) quarantined more than this many days ago are purged, with any bytes still
    /// kept for them. 0 when the evaluator that wrote this report kept quarantine records forever, which the page shows
    /// as "not reported".</summary>
    public int QuarantineRetentionDays { get; set; }

    /// <summary>The bytes kept with quarantine records (TOBS-133) quarantined more than this many days ago are purged.
    /// 0 when the evaluator that wrote this report left them unpruned or predates reporting it (TOBS-173), which the
    /// page shows as "not reported".</summary>
    public int QuarantinePayloadRetentionDays { get; set; }

    /// <summary>The most bytes the kept quarantine payloads may hold in total (<c>OBSERVER_QUARANTINE_PAYLOAD_MAX_MB</c>);
    /// past it the oldest go first. 0 when not reported (TOBS-173).</summary>
    public long QuarantinePayloadMaxBytes { get; set; }

    /// <summary>How often the scheduler runs, in minutes.</summary>
    public int IntervalMinutes { get; set; }

    /// <summary>When the last pass finished (UTC).</summary>
    public DateTimeOffset? LastRunAt { get; set; }

    /// <summary>Raw telemetry rows the last pass removed.</summary>
    public long LastTelemetryRemoved { get; set; }

    /// <summary>Rollup rows the last pass removed.</summary>
    public long LastRollupRemoved { get; set; }

    /// <summary>Health-event log rows the last pass removed.</summary>
    public long LastHealthEventsRemoved { get; set; }

    /// <summary>Alert history rows the last pass removed.</summary>
    public long LastAlertsRemoved { get; set; }

    /// <summary>Quarantine records the last pass removed (TOBS-154).</summary>
    public long LastQuarantineRemoved { get; set; }

    /// <summary>Where the evaluator writes admitted telemetry (<c>OBSERVER_SINK</c>, TOBS-206): postgres (everything in
    /// the system of record) or clickhouse (spans and logs to the ClickHouse telemetry tier, everything else in
    /// Postgres). Null when the evaluator that wrote this report did not say.</summary>
    public string? Sink { get; set; }

    /// <summary>The raw bucket the evaluator drains (<c>OBSERVER_RAWBUCKET</c>, TOBS-206): file or valkey. Null when the
    /// evaluator that wrote this report did not say.</summary>
    public string? RawBucket { get; set; }

    /// <summary>Admitted receipts that still owed their telemetry tier write when the pass ran (TOBS-206). With the
    /// tier, writes in flight or being retried; without it, telemetry that will never reach the tier: each such item
    /// the raw bucket still holds is quarantined with its bytes as it is delivered again, and a receipt whose item is
    /// gone stays counted until the admission ledger forgets it. Null when not reported.</summary>
    public long? TelemetryWritesOwed { get; set; }

    /// <summary>Why the last pass failed, or null when it succeeded.</summary>
    public string? LastError { get; set; }

    // The day's running totals (TOBS-33): the health-event log keeps one retention row per UTC day, rewritten
    // after each pass that removed something, instead of one row per pass.

    /// <summary>The UTC day (midnight) the <c>PurgeDay*</c> totals cover; null before the first pass.</summary>
    public DateTimeOffset? PurgeDay { get; set; }

    /// <summary>Passes on <see cref="PurgeDay"/> that removed anything.</summary>
    public int PurgeDayPasses { get; set; }

    /// <summary>Raw telemetry rows removed on <see cref="PurgeDay"/>.</summary>
    public long PurgeDayTelemetryRemoved { get; set; }

    /// <summary>Rollup rows removed on <see cref="PurgeDay"/>.</summary>
    public long PurgeDayRollupRemoved { get; set; }

    /// <summary>Health-event log rows removed on <see cref="PurgeDay"/>.</summary>
    public long PurgeDayHealthEventsRemoved { get; set; }

    /// <summary>Alert history rows removed on <see cref="PurgeDay"/>.</summary>
    public long PurgeDayAlertsRemoved { get; set; }

    /// <summary>Quarantine records removed on <see cref="PurgeDay"/> (TOBS-154).</summary>
    public long PurgeDayQuarantineRemoved { get; set; }
}
