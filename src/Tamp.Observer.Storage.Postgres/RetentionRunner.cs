using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>The retention windows and cadence the scheduler runs with (TOBS-24). <paramref name="HealthEvents"/> is
/// the keep window of the health-event log (TOBS-33) and <paramref name="Alerts"/> that of the alert history
/// (TOBS-99); null leaves that table unpruned. <paramref name="ClockSkew"/> is the tolerance the rollup was bucketed
/// with (TOBS-156); null means <see cref="ClockSkewTolerance.Default"/>. <paramref name="QuarantinePayloads"/> is the
/// keep window of the bytes kept with quarantined items and resources, and <paramref name="QuarantinePayloadMaxBytes"/>
/// the most they may hold (TOBS-133); null window leaves them unpruned. <paramref name="Quarantine"/> is the keep window
/// of the quarantine records themselves (TOBS-154), never under <see cref="MinQuarantine"/>; null keeps them
/// forever. <paramref name="AdmissionLedger"/> is how long an admitted receipt is remembered (TOBS-134), by admission
/// time; null leaves the ledger unpruned. <paramref name="Sink"/> and <paramref name="RawBucket"/> are the tier dials the
/// evaluator runs with (<c>OBSERVER_SINK</c>, <c>OBSERVER_RAWBUCKET</c>), reported with every pass so the Storage and
/// health page can say what the evaluator writes to (TOBS-206); null reports nothing.</summary>
public sealed record RetentionPolicy(
    TimeSpan Telemetry, TimeSpan Rollup, TimeSpan Interval, TimeSpan? HealthEvents = null, TimeSpan? Alerts = null,
    ClockSkewTolerance? ClockSkew = null, TimeSpan? QuarantinePayloads = null,
    long QuarantinePayloadMaxBytes = long.MaxValue, TimeSpan? Quarantine = null, TimeSpan? AdmissionLedger = null,
    string? Sink = null, string? RawBucket = null)
{
    /// <summary>The shortest quarantine record window: the Storage and health page counts the last 24 hours'
    /// quarantine records as Rejected, so none of them may be pruned.</summary>
    public static readonly TimeSpan MinQuarantine = TimeSpan.FromDays(1);

    /// <summary>The quarantine record keep window in force, <see cref="Quarantine"/> raised to
    /// <see cref="MinQuarantine"/>; null when the records are kept forever.</summary>
    public TimeSpan? QuarantineWindow => Quarantine is { } q ? (q < MinQuarantine ? MinQuarantine : q) : null;

    /// <summary>The rollup cutoff ending at <paramref name="now"/>, in Unix nanos. Rollup rows are bucketed by chart
    /// time, which is never more than <see cref="ClockSkewTolerance.Past"/> before the events were received, so
    /// allowing that on top of the window keeps every row for at least <see cref="Rollup"/> after its events were
    /// received: rollup retention is measured in received time, as raw retention is (TOBS-137, TOBS-156), and a
    /// slow agent's rollup cannot be pruned while its raw events are still kept.</summary>
    public long RollupCutoffNano(DateTimeOffset now) =>
        RetentionRunner.CutoffNano(now, Rollup + (ClockSkew ?? ClockSkewTolerance.Default).Past);
}

/// <summary>
/// One retention pass (TOBS-24): prune raw telemetry, the rollup, the health-event log, the alert history and
/// quarantine (its kept bytes, TOBS-133, and its records, TOBS-154) past their windows, clear Areas left under
/// projects that do not exist (<see cref="OrphanAreas"/>, TOBS-153), then record what was done, with the tiers the
/// evaluator runs with and how many admitted receipts still owe their telemetry tier write (TOBS-206),
/// as the <see cref="RetentionStatus"/> singleton so the Storage and health page can show the schedule (TOBS-33).
/// Best-effort throughout: a failed prune is captured in the status rather than thrown, and a failed status write
/// is swallowed, so a pass never takes the evaluator down.
/// </summary>
public static class RetentionRunner
{
    public static async Task<RetentionStatus> RunOnceAsync(
        string connectionString, IDocumentStore store, RetentionPolicy policy, DateTimeOffset now, CancellationToken ct = default)
    {
        var status = new RetentionStatus
        {
            TelemetryRetentionDays = (int)policy.Telemetry.TotalDays,
            RollupRetentionDays = (int)policy.Rollup.TotalDays,
            RollupClockSkewPastMinutes = (int)Math.Ceiling((policy.ClockSkew ?? ClockSkewTolerance.Default).Past.TotalMinutes),
            IntervalMinutes = (int)policy.Interval.TotalMinutes,
            HealthEventRetentionDays = policy.HealthEvents is { } he ? (int)he.TotalDays : 0,
            AlertRetentionDays = policy.Alerts is { } al ? (int)al.TotalDays : 0,
            QuarantineRetentionDays = policy.QuarantineWindow is { } qr ? (int)qr.TotalDays : 0,
            QuarantinePayloadRetentionDays = policy.QuarantinePayloads is { } qp ? (int)qp.TotalDays : 0,
            QuarantinePayloadMaxBytes = policy.QuarantinePayloads is not null && policy.QuarantinePayloadMaxBytes < long.MaxValue
                ? policy.QuarantinePayloadMaxBytes : 0,
            Sink = policy.Sink,
            RawBucket = policy.RawBucket,
        };
        var previous = await PreviousAsync(store, ct);
        var errors = new List<string>();
        try
        {
            // By received time, never the agent's clock (TOBS-137). Ensuring the documents first puts the ReceivedAt
            // indexes in place on an install upgraded from before them, so the first pass is not a full scan.
            foreach (var type in TelemetryDocuments)
                await store.Storage.Database.EnsureStorageExistsAsync(type, ct);
            status.LastTelemetryRemoved = await TelemetryRetention.PruneAsync(connectionString, now - policy.Telemetry, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add($"telemetry prune failed: {ex.Message}");
        }
        try
        {
            status.LastRollupRemoved = await RollupSchema.PruneAsync(connectionString, policy.RollupCutoffNano(now), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add($"rollup prune failed: {ex.Message}");
        }
        if (policy.HealthEvents is { } keepEvents)
        {
            try
            {
                status.LastHealthEventsRemoved = await HealthEventSchema.PruneAsync(connectionString, now - keepEvents, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"health-event prune failed: {ex.Message}");
            }
        }
        if (policy.Alerts is { } keepAlerts)
        {
            try
            {
                status.LastAlertsRemoved = await AlertHistorySchema.PruneAsync(connectionString, now - keepAlerts, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"alert history prune failed: {ex.Message}");
            }
            try
            {
                // Delivered alerts leave the outbox (TOBS-128) on the history's window: until then their ids still
                // deduplicate a second write of the same alert. Bookkeeping, so not counted as removed alerts.
                await AlertOutboxSchema.PruneAsync(connectionString, now - keepAlerts, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"alert outbox prune failed: {ex.Message}");
            }
        }
        if (policy.QuarantinePayloads is { } keepPayloads)
        {
            try
            {
                // The bytes kept for replay (TOBS-133), by age in bounded batches (TOBS-154) and then by total size. Bookkeeping: the quarantine
                // records stay, so not counted as removed rows.
                await QuarantinePayloadSchema.PruneAsync(connectionString, now - keepPayloads, policy.QuarantinePayloadMaxBytes, ct: ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"quarantine payload prune failed: {ex.Message}");
            }
        }
        if (policy.QuarantineWindow is { } keepQuarantine)
        {
            try
            {
                // The quarantine records themselves (TOBS-154), with any bytes still kept for them, in bounded batches.
                status.LastQuarantineRemoved = await QuarantineRetention.PruneAsync(connectionString, now - keepQuarantine, ct: ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"quarantine prune failed: {ex.Message}");
            }
        }
        if (policy.AdmissionLedger is { } keepReceipts)
        {
            try
            {
                // Admitted receipts (TOBS-134), once the raw bucket can no longer deliver them again. Bookkeeping, so
                // not counted as removed rows.
                await AdmissionLedgerSchema.PruneAsync(connectionString, now - keepReceipts, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"admission ledger prune failed: {ex.Message}");
            }
        }
        try
        {
            // Areas left under projects that do not exist (TOBS-153). Bookkeeping, not telemetry, so not counted as
            // removed rows.
            await OrphanAreas.RemoveAsync(store, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add($"orphan area cleanup failed: {ex.Message}");
        }
        try
        {
            // Admitted receipts still owing their telemetry tier write (TOBS-206). A report, not a prune: a failed count
            // leaves it unreported rather than failing the pass.
            status.TelemetryWritesOwed = await AdmissionLedgerSchema.CountTelemetryOwedAsync(connectionString, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            status.TelemetryWritesOwed = null;
        }
        status.LastRunAt = now;
        status.LastError = errors.Count == 0 ? null : string.Join("; ", errors);
        Accumulate(previous, status, now);

        try
        {
            await using var session = store.LightweightSession();
            session.Store(status);
            await session.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The status is a report, not the purge itself; the next pass writes it again.
        }

        // Retention activity goes in the health-event log as ONE informational row per UTC day, rewritten with the
        // day's running totals after each pass that removed something (TOBS-33). A steady install purges every
        // hour, so a row per pass would add ~24 routine rows a day and bury the warnings; the daily row keeps the
        // trace (what retention removed, and how many passes did) at a fixed cost of one row a day. An empty pass
        // changes nothing. Failed and missed passes are not logged here: the API's health watcher raises those as
        // warnings with a start and an end.
        if (Removed(status) > 0 && PurgeMessage(status) is { } message)
        {
            try
            {
                await HealthEventLog.DailyInfoAsync(connectionString, PurgeComponent, PurgeRule, message, now, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The log entry is informational; the purge itself already happened.
            }
        }
        return status;
    }

    private static readonly Type[] TelemetryDocuments = [typeof(IngestedSpan), typeof(IngestedLog), typeof(IngestedMetric)];

    /// <summary>The component and rule of a purge in the health-event log.</summary>
    public const string PurgeComponent = "Retention";
    public const string PurgeRule = "purge";

    /// <summary>Rows the last pass removed, across every type.</summary>
    public static long Removed(RetentionStatus s) =>
        s.LastTelemetryRemoved + s.LastRollupRemoved + s.LastHealthEventsRemoved + s.LastAlertsRemoved
        + s.LastQuarantineRemoved;

    /// <summary>Carry the day's running totals from <paramref name="previous"/> into <paramref name="status"/> and add
    /// this pass: totals restart on a new UTC day (or with no readable previous report).</summary>
    public static void Accumulate(RetentionStatus? previous, RetentionStatus status, DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        var day = new DateTimeOffset(utc.Year, utc.Month, utc.Day, 0, 0, 0, TimeSpan.Zero);
        status.PurgeDay = day;
        if (previous?.PurgeDay == day)
        {
            status.PurgeDayPasses = previous.PurgeDayPasses;
            status.PurgeDayTelemetryRemoved = previous.PurgeDayTelemetryRemoved;
            status.PurgeDayRollupRemoved = previous.PurgeDayRollupRemoved;
            status.PurgeDayHealthEventsRemoved = previous.PurgeDayHealthEventsRemoved;
            status.PurgeDayAlertsRemoved = previous.PurgeDayAlertsRemoved;
            status.PurgeDayQuarantineRemoved = previous.PurgeDayQuarantineRemoved;
        }
        if (Removed(status) <= 0)
            return;
        status.PurgeDayPasses++;
        status.PurgeDayTelemetryRemoved += status.LastTelemetryRemoved;
        status.PurgeDayRollupRemoved += status.LastRollupRemoved;
        status.PurgeDayHealthEventsRemoved += status.LastHealthEventsRemoved;
        status.PurgeDayAlertsRemoved += status.LastAlertsRemoved;
        status.PurgeDayQuarantineRemoved += status.LastQuarantineRemoved;
    }

    /// <summary>The day's health-event log line from the running totals, or null when nothing was removed that
    /// day.</summary>
    public static string? PurgeMessage(RetentionStatus s)
    {
        var total = s.PurgeDayTelemetryRemoved + s.PurgeDayRollupRemoved + s.PurgeDayHealthEventsRemoved + s.PurgeDayAlertsRemoved
            + s.PurgeDayQuarantineRemoved;
        if (total <= 0 || s.PurgeDay is not { } day)
            return null;
        var parts = new List<string>();
        if (s.PurgeDayTelemetryRemoved > 0) parts.Add($"{N(s.PurgeDayTelemetryRemoved)} telemetry rows");
        if (s.PurgeDayRollupRemoved > 0) parts.Add($"{N(s.PurgeDayRollupRemoved)} rollup rows");
        if (s.PurgeDayHealthEventsRemoved > 0) parts.Add($"{N(s.PurgeDayHealthEventsRemoved)} health events");
        if (s.PurgeDayAlertsRemoved > 0) parts.Add($"{N(s.PurgeDayAlertsRemoved)} alerts");
        if (s.PurgeDayQuarantineRemoved > 0) parts.Add($"{N(s.PurgeDayQuarantineRemoved)} quarantine records");
        var passes = s.PurgeDayPasses == 1 ? "1 pass" : $"{s.PurgeDayPasses} passes";
        return $"Retention purges on {day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)} (UTC) removed {string.Join(", ", parts)} in {passes}.";
    }

    private static async Task<RetentionStatus?> PreviousAsync(IDocumentStore store, CancellationToken ct)
    {
        try
        {
            await using var session = store.QuerySession();
            return await session.LoadAsync<RetentionStatus>(RetentionStatus.SingletonId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null; // the day's totals restart from this pass
        }
    }

    private static string N(long v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The Unix-nanosecond cutoff for a retention window ending at <paramref name="now"/>.</summary>
    public static long CutoffNano(DateTimeOffset now, TimeSpan window) => (now - window).ToUnixTimeMilliseconds() * 1_000_000L;
}
