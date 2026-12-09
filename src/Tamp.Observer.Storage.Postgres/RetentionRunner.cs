using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>The retention windows and cadence the scheduler runs with (TOBS-24).</summary>
public sealed record RetentionPolicy(TimeSpan Telemetry, TimeSpan Rollup, TimeSpan Interval);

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
        return status;
    }

    /// <summary>The Unix-nanosecond cutoff for a retention window ending at <paramref name="now"/>.</summary>
    public static long CutoffNano(DateTimeOffset now, TimeSpan window) => (now - window).ToUnixTimeMilliseconds() * 1_000_000L;
}
