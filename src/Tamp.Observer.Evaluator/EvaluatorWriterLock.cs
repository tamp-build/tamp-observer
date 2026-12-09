using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// One evaluator writes to a database at a time (TOBS-136, ADR 0004). This hosted service is registered before every
/// worker that writes, and its <see cref="StartAsync"/> does not return until it holds a session-level Postgres
/// advisory lock, so a second evaluator pointed at the same database stands by, saying so in its log, and takes over
/// when the first one stops or dies (its session ends and Postgres releases the lock). Once it holds the lock it runs
/// <paramref name="whenHeld"/>, the boot work that must not race another evaluator, before the workers start.
/// <para>
/// While running it confirms the lock on its connection every <see cref="CheckInterval"/>. If the session is gone
/// (Postgres restarted, the connection was cut) the lock went with it and another evaluator may already have taken
/// it, so this one stops the host with a failing exit code instead of writing on without it; the restart policy
/// brings it back as a standby. Stopping releases the lock last, after the workers registered after it have stopped.
/// </para>
/// </summary>
public sealed partial class EvaluatorWriterLock(
    string connectionString,
    Func<CancellationToken, Task> whenHeld,
    IHostApplicationLifetime lifetime,
    ILogger<EvaluatorWriterLock> logger) : IHostedService, IAsyncDisposable
{
    /// <summary>The advisory lock key every evaluator of an installation shares ("tobs_ev1").</summary>
    public const long DefaultKey = 0x746F62735F657631;

    /// <summary>The advisory lock key (tests use their own).</summary>
    public long Key { get; init; } = DefaultKey;

    /// <summary>How often a standby tries for the lock.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How often the holder confirms its lock is still held.</summary>
    public TimeSpan CheckInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How often a standby repeats that it is still waiting.</summary>
    public TimeSpan StandbyReminder { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Whether losing the lock sets the process exit code to 1 (off in tests, which share the process).</summary>
    public bool SetExitCodeOnLoss { get; init; } = true;

    private SessionAdvisoryLock? _lock;
    private CancellationTokenSource? _watchStop;
    private Task? _watch;

    /// <summary>True once this evaluator holds the lock (and until it is released or lost).</summary>
    public bool Held => _lock?.Held ?? false;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _lock = new SessionAdvisoryLock(connectionString, Key);
        try
        {
            var waitingSince = (DateTimeOffset?)null;
            var lastSaid = DateTimeOffset.MinValue;
            while (true)
            {
                var (held, _) = await _lock.TryHoldAsync(cancellationToken);
                if (held)
                    break;

                var now = DateTimeOffset.UtcNow;
                if (waitingSince is null)
                {
                    waitingSince = now;
                    lastSaid = now;
                    LogStandingBy();
                }
                else if (now - lastSaid >= StandbyReminder)
                {
                    lastSaid = now;
                    LogStillStandingBy(now - waitingSince.Value);
                }
                await Task.Delay(PollInterval, cancellationToken);
            }

            if (waitingSince is { } since)
                LogTookOver(DateTimeOffset.UtcNow - since);
            else
                LogAcquired();

            await whenHeld(cancellationToken);
        }
        catch
        {
            await _lock.DisposeAsync();
            throw;
        }

        _watchStop = new CancellationTokenSource();
        _watch = WatchAsync(_watchStop.Token);
    }

    private async Task WatchAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(CheckInterval, ct);
                var (held, _) = await _lock!.TryHoldAsync(ct);
                if (held)
                    continue;
                LogLost();
                if (SetExitCodeOnLoss)
                    Environment.ExitCode = 1;
                lifetime.StopApplication();
                return;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_watchStop is not null)
        {
            await _watchStop.CancelAsync();
            if (_watch is not null)
                await _watch;
        }
        if (_lock is { Held: true })
            LogReleased();
        await DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _watchStop?.Dispose();
        _watchStop = null;
        if (_lock is not null)
            await _lock.DisposeAsync();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "evaluator writer lock acquired; this evaluator is the one writing to the database")]
    private partial void LogAcquired();

    [LoggerMessage(Level = LogLevel.Warning, Message = "another evaluator holds the writer lock on this database; standing by until it stops (one evaluator writes at a time, TOBS-136)")]
    private partial void LogStandingBy();

    [LoggerMessage(Level = LogLevel.Information, Message = "still standing by for the evaluator writer lock (waiting {Waited})")]
    private partial void LogStillStandingBy(TimeSpan waited);

    [LoggerMessage(Level = LogLevel.Warning, Message = "evaluator writer lock acquired after standing by for {Waited}; taking over")]
    private partial void LogTookOver(TimeSpan waited);

    [LoggerMessage(Level = LogLevel.Critical, Message = "lost the evaluator writer lock (its database session ended); stopping so no two evaluators write at once")]
    private partial void LogLost();

    [LoggerMessage(Level = LogLevel.Information, Message = "evaluator writer lock released")]
    private partial void LogReleased();
}
