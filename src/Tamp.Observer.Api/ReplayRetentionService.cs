using Marten;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api;

/// <summary>The replay retention settings (TOBS-126): on unless turned off, a keep window in days (default 30, the raw
/// telemetry default) and an hourly pass, like the evaluator's retention.</summary>
public sealed record ReplayRetentionSettings(bool Enabled, int RetentionDays)
{
    /// <summary>The setting that turns the pass off (0/false/off/no).</summary>
    public const string EnabledKey = "OBSERVER_REPLAY_RETENTION_ENABLED";

    /// <summary>The keep window in days (&gt; 0).</summary>
    public const string DaysKey = "OBSERVER_REPLAY_RETENTION_DAYS";

    /// <summary>The default keep window, the same as raw telemetry's (OBSERVER_TELEMETRY_RETENTION_DAYS).</summary>
    public const int DefaultDays = 30;

    /// <summary>How often the pass runs, the evaluator's retention cadence.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>Read the settings through <paramref name="read"/> (the API's configuration, which carries the
    /// environment variables and lets a test host turn the pass off). A missing or invalid window reads as the
    /// default.</summary>
    public static ReplayRetentionSettings From(Func<string, string?> read)
    {
        var on = read(EnabledKey)?.Trim().ToLowerInvariant() is not ("0" or "false" or "off" or "no");
        var days = int.TryParse(read(DaysKey), out var d) && d > 0 ? d : DefaultDays;
        return new ReplayRetentionSettings(on, days);
    }

    public ReplayRetentionPolicy Policy => new(TimeSpan.FromDays(RetentionDays), Interval);
}

/// <summary>
/// Runs the replay retention pass (TOBS-126) in the API, the process that owns the replay blob store, on the
/// evaluator's hourly cadence. One API replica at a time through a Postgres advisory lock (as the health watcher does);
/// a replica that does not hold it skips the pass. Best-effort: a failed pass is recorded in its status and retried
/// next interval, so it never takes the API down.
/// </summary>
public sealed class ReplayRetentionService(
    string connectionString, IDocumentStore store, IReplayBlobStore blobs, ReplayRetentionPolicy policy,
    ILogger<ReplayRetentionService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var writerLock = new HealthWatcherLock(connectionString, ReplayRetention.LockKey);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var (held, _) = await writerLock.TryHoldAsync(stoppingToken);
                if (held)
                {
                    var status = await ReplayRetention.RunAndReportAsync(
                        connectionString, store, blobs, policy, DateTimeOffset.UtcNow, stoppingToken);
                    if (status.LastError is { } error)
                        log.LogWarning("Replay retention pass failed: {Error}", error);
                    else if (status.LastSessionsRemoved + status.LastChunksRemoved + status.LastTriggersRemoved > 0)
                        log.LogInformation(
                            "Replay retention removed {Sessions} session(s), {Chunks} blob chunk(s) ({Orphans} orphaned) and {Triggers} spent recording request(s)",
                            status.LastSessionsRemoved, status.LastChunksRemoved, status.LastOrphanChunksRemoved, status.LastTriggersRemoved);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Replay retention pass failed");
            }
            try { await Task.Delay(policy.Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
