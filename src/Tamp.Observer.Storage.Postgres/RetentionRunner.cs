using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>The retention windows and cadence the scheduler runs with (TOBS-24). <paramref name="HealthEvents"/> is
/// the keep window of the health-event log (TOBS-33); null leaves that log unpruned.</summary>
public sealed record RetentionPolicy(TimeSpan Telemetry, TimeSpan Rollup, TimeSpan Interval, TimeSpan? HealthEvents = null);

/// <summary>
/// One retention pass (TOBS-24): prune raw telemetry and the rollup past their windows, then record what was done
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
            IntervalMinutes = (int)policy.Interval.TotalMinutes,
            HealthEventRetentionDays = policy.HealthEvents is { } he ? (int)he.TotalDays : 0,
        };
        var errors = new List<string>();
        try
        {
            status.LastTelemetryRemoved = await TelemetryRetention.PruneAsync(connectionString, CutoffNano(now, policy.Telemetry), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Add($"telemetry prune failed: {ex.Message}");
        }
        try
        {
            status.LastRollupRemoved = await RollupSchema.PruneAsync(connectionString, CutoffNano(now, policy.Rollup), ct);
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
        status.LastRunAt = now;
        status.LastError = errors.Count == 0 ? null : string.Join("; ", errors);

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

        // A pass that removed rows goes in the health-event log as an informational event (TOBS-33). Empty passes
        // are not logged, so an hourly schedule does not bury the warnings; a failed pass surfaces as a warning
        // through the API's health watcher instead.
        if (PurgeMessage(status) is { } message)
        {
            try
            {
                await HealthEventLog.InfoAsync(connectionString, PurgeComponent, PurgeRule, message, now, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The log entry is informational; the purge itself already happened.
            }
        }
        return status;
    }

    /// <summary>The component and rule of a purge in the health-event log.</summary>
    public const string PurgeComponent = "Retention";
    public const string PurgeRule = "purge";

    /// <summary>The health-event log line for a pass, or null when it removed nothing.</summary>
    public static string? PurgeMessage(RetentionStatus s)
    {
        var total = s.LastTelemetryRemoved + s.LastRollupRemoved + s.LastHealthEventsRemoved;
        if (total <= 0)
            return null;
        var parts = new List<string>();
        if (s.LastTelemetryRemoved > 0) parts.Add($"{N(s.LastTelemetryRemoved)} telemetry rows");
        if (s.LastRollupRemoved > 0) parts.Add($"{N(s.LastRollupRemoved)} rollup rows");
        if (s.LastHealthEventsRemoved > 0) parts.Add($"{N(s.LastHealthEventsRemoved)} health events");
        return $"Retention purge removed {string.Join(", ", parts)}.";
    }

    private static string N(long v) => v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The Unix-nanosecond cutoff for a retention window ending at <paramref name="now"/>.</summary>
    public static long CutoffNano(DateTimeOffset now, TimeSpan window) => (now - window).ToUnixTimeMilliseconds() * 1_000_000L;
}
