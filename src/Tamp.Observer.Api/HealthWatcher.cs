using Marten;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api;

/// <summary>The health-event log as the watcher writes it (TOBS-33). Postgres in production
/// (<see cref="PostgresHealthEventStore"/>); an in-memory double in the unit tests.</summary>
public interface IHealthEventStore
{
    Task EnsureAsync(CancellationToken ct);
    Task<IReadOnlyList<HealthEventRow>> OpenEventsAsync(CancellationToken ct);

    /// <summary>Open an event; Created is false when one was already open for the same (component, rule).</summary>
    Task<(HealthEventRow Row, bool Created)> OpenAsync(OpenHealthEvent open, CancellationToken ct);

    Task UpdateAsync(UpdateHealthEvent update, CancellationToken ct);

    /// <summary>Close an event; null when it was already closed.</summary>
    Task<HealthEventRow?> CloseAsync(CloseHealthEvent close, CancellationToken ct);
}

/// <summary>The single-writer guard: only the replica holding it runs a tick (TOBS-33). Disposing it releases the
/// lock, so another replica can take over at once instead of when the process exits.</summary>
public interface ISingleWriterLock : IAsyncDisposable
{
    /// <summary>(held, acquiredNow): acquiredNow is true on the tick the lock was (re)taken.</summary>
    Task<(bool Held, bool AcquiredNow)> TryHoldAsync(CancellationToken ct);
}

/// <summary>One observation for the rules: the health report, the retention scheduler's report and the evaluator's
/// raw-bucket fault report (TOBS-116, TOBS-118).</summary>
public sealed record HealthObservation(HealthView View, RetentionStatus? Retention, RawBucketStatus? RawBucket = null);

/// <summary>The Postgres health-event log (<see cref="HealthEventLog"/>).</summary>
public sealed class PostgresHealthEventStore(string connectionString) : IHealthEventStore
{
    public Task EnsureAsync(CancellationToken ct) => HealthEventSchema.EnsureAsync(connectionString, ct);

    public Task<IReadOnlyList<HealthEventRow>> OpenEventsAsync(CancellationToken ct) =>
        HealthEventLog.OpenEventsAsync(connectionString, ct);

    public Task<(HealthEventRow Row, bool Created)> OpenAsync(OpenHealthEvent open, CancellationToken ct) =>
        HealthEventLog.OpenAsync(
            connectionString, open.Key.Component, open.Key.Rule, open.Severity, open.Message, open.StartedAt, ct);

    public Task UpdateAsync(UpdateHealthEvent update, CancellationToken ct) =>
        HealthEventLog.UpdateAsync(connectionString, update.EventId, update.Severity, update.Message, ct);

    public Task<HealthEventRow?> CloseAsync(CloseHealthEvent close, CancellationToken ct) =>
        HealthEventLog.CloseAsync(connectionString, close.EventId, close.EndedAt, ct);
}

/// <summary>The health-event log as the Storage and health page reads it: the events of a window and the alerts they
/// raised with each channel's outcome (TOBS-101). Postgres in production (<see cref="PostgresHealthEventReader"/>); a
/// canned double in the fast-lane tests, which have no database.</summary>
public interface IHealthEventReader
{
    /// <summary>See <see cref="HealthEventLog.RecentAsync"/>.</summary>
    Task<IReadOnlyList<HealthEventRow>> RecentAsync(DateTimeOffset since, int limit, CancellationToken ct);

    /// <summary>See <see cref="AlertHistory.ForHealthEventsAsync"/>.</summary>
    Task<IReadOnlyList<AlertHistoryRow>> AlertsAsync(IReadOnlyCollection<long> eventIds, CancellationToken ct);

    /// <summary>See <see cref="HealthEventLog.GetAsync"/>: one event by id, for the manual send (TOBS-102).</summary>
    Task<HealthEventRow?> GetAsync(long id, CancellationToken ct);
}

/// <summary>The Postgres health-event log and alert history (<see cref="HealthEventLog"/>, <see cref="AlertHistory"/>).</summary>
public sealed class PostgresHealthEventReader(string connectionString) : IHealthEventReader
{
    public Task<IReadOnlyList<HealthEventRow>> RecentAsync(DateTimeOffset since, int limit, CancellationToken ct) =>
        HealthEventLog.RecentAsync(connectionString, since, limit, ct);

    public Task<IReadOnlyList<AlertHistoryRow>> AlertsAsync(IReadOnlyCollection<long> eventIds, CancellationToken ct) =>
        AlertHistory.ForHealthEventsAsync(connectionString, eventIds, ct);

    public Task<HealthEventRow?> GetAsync(long id, CancellationToken ct) => HealthEventLog.GetAsync(connectionString, id, ct);
}

/// <summary>The Postgres advisory lock (<see cref="HealthWatcherLock"/>).</summary>
public sealed class PostgresSingleWriterLock(string connectionString) : ISingleWriterLock
{
    private readonly HealthWatcherLock _lock = new(connectionString);

    public Task<(bool Held, bool AcquiredNow)> TryHoldAsync(CancellationToken ct) => _lock.TryHoldAsync(ct);

    public ValueTask DisposeAsync() => _lock.DisposeAsync();
}

/// <summary>
/// Live-config dispatch for health alerts (ADR 0016, TOBS-33): reads the saved <see cref="ChannelSettings"/> on
/// each dispatch, like the evaluator does for issue alerts, so routing edits apply without a restart. The API has
/// no env-configured fallback channels (those are the evaluator's), so with no channel enabled nothing is sent.
/// With a <paramref name="recorder"/>, each alert and its per-channel outcomes go to the alert history (TOBS-99),
/// the same store the evaluator records issue alerts in; a recording failure is logged, never raised.
/// </summary>
public sealed class ChannelSettingsAlertDispatcher(
    IDocumentStore docs, HttpClient http, ILogger? log = null, IAlertRecorder? recorder = null) : IAlertDispatcher
{
    public async Task DispatchAsync(IReadOnlyList<AlertEvent> alerts, IEnforcementGate gate, CancellationToken ct = default)
    {
        await using var session = docs.QuerySession();
        var settings = await session.LoadAsync<ChannelSettings>(ChannelSettings.SingletonId, ct);
        await ChannelFactory.Dispatcher(settings, http, [],
                (channel, ex) => log?.LogWarning(ex, "Health alert delivery to {Channel} failed", channel),
                recorder,
                ex => log?.LogWarning(ex, "Recording {Count} health alert(s) in the alert history failed", alerts.Count))
            .DispatchAsync(alerts, gate, ct);
    }
}

/// <summary>
/// The health watcher (TOBS-33, design 7.8): a hosted service in the API that evaluates the Storage and health
/// rules on an interval and keeps the persisted health-event log, so incidents leave a trace even when nobody has
/// the page open. One writer across API replicas: each tick first tries the Postgres advisory lock and a replica
/// that does not hold it skips the tick. Opening and resolving an event sends a <see cref="AlertKind.Health"/>
/// alert through the channel routing matrix (ADR 0016). Every failure is logged and retried next tick; the
/// watcher never takes the API down. The watcher owns <c>writerLock</c>: when its loop ends (a graceful stop) it
/// disposes the lock, which closes the lock's dedicated connection and so releases the advisory lock.
/// </summary>
public sealed class HealthWatcher(
    HealthWatchSettings settings,
    IHealthEventStore events,
    ISingleWriterLock writerLock,
    Func<CancellationToken, Task<HealthObservation>> observe,
    Func<CancellationToken, Task<IEnforcementGate>> gate,
    IAlertDispatcher alerts,
    ILogger<HealthWatcher> log,
    TimeProvider? time = null) : BackgroundService
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly HealthFlapControl _flap = new(settings.OpenAfter, settings.CloseAfter);
    private RestartTracker _restarts = new(RestartTracker.DefaultWindow);
    private bool _ensured;
    private bool _resync = true;

    /// <summary>The flap control's open events (for tests).</summary>
    public IReadOnlyCollection<HealthKey> OpenKeys => _flap.OpenKeys;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await TickAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _resync = true;
                    log.LogWarning(ex, "Health watcher tick failed; retrying in {Interval}", settings.Interval);
                }
                try { await Task.Delay(settings.Interval, _time, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
        finally
        {
            // Release the single-writer lock on the way out, so a graceful stop hands over to another replica
            // straight away rather than leaving an idle session holding it.
            try { await writerLock.DisposeAsync(); }
            catch (Exception ex) { log.LogWarning(ex, "Releasing the health watcher lock failed"); }
        }
    }

    /// <summary>
    /// One tick. Returns false when this replica does not hold the writer lock (nothing evaluated or written).
    /// Throws on a failed read or write; the loop logs it and resyncs from the log next tick.
    /// </summary>
    public async Task<bool> TickAsync(CancellationToken ct)
    {
        if (!_ensured)
        {
            await events.EnsureAsync(ct);
            _ensured = true;
        }

        var (held, acquiredNow) = await writerLock.TryHoldAsync(ct);
        if (!held)
            return false;
        if (acquiredNow)
        {
            // A fresh restart baseline on every (re)acquisition: restart counters observed the last time this
            // replica held the lock (possibly hours ago) would report every restart since then as recent.
            _restarts = new RestartTracker(RestartTracker.DefaultWindow);
        }
        if (acquiredNow || _resync)
        {
            _flap.Resume(await events.OpenEventsAsync(ct));
            _resync = false;
        }

        var observation = await observe(ct);
        var now = _time.GetUtcNow();
        var conditions = HealthRules.Evaluate(
            observation.View, observation.Retention, settings.Thresholds, _restarts, now, observation.RawBucket);
        var actions = _flap.Step(conditions, now);
        if (actions.Count == 0)
            return true;

        var toSend = new List<AlertEvent>();
        try
        {
            foreach (var action in actions)
            {
                switch (action)
                {
                    case OpenHealthEvent open:
                        var (row, created) = await events.OpenAsync(open, ct);
                        _flap.Opened(open.Key, row.Id);
                        if (created)
                        {
                            log.LogInformation("Health event opened: {Component} {Rule}: {Message}", row.Component, row.Rule, row.Message);
                            toSend.Add(AlertEvent.ForHealth(Alert(row)));
                        }
                        break;
                    case UpdateHealthEvent update:
                        await events.UpdateAsync(update, ct);
                        break;
                    case CloseHealthEvent close:
                        if (await events.CloseAsync(close, ct) is { } closed)
                        {
                            log.LogInformation("Health event resolved: {Component} {Rule}", closed.Component, closed.Rule);
                            toSend.Add(AlertEvent.ForHealth(Alert(closed)));
                        }
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The in-memory state ran ahead of the log: reload it next tick, then deliver what was written.
            _resync = true;
            log.LogWarning(ex, "Writing the health-event log failed; resyncing next tick");
        }

        if (toSend.Count > 0)
        {
            try
            {
                await alerts.DispatchAsync(toSend, await gate(ct), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Best-effort delivery (ADR 0016): the event is in the log whatever happens to the alert.
                log.LogWarning(ex, "Dispatching {Count} health alert(s) failed", toSend.Count);
            }
        }
        return true;
    }

    /// <summary>The alert payload for a logged event. It carries the event's id, so the alert history records which
    /// event raised it and the event log can show its delivery outcomes (TOBS-101).</summary>
    public static HealthAlert Alert(HealthEventRow row) =>
        new(row.Component, row.Rule, row.Severity, row.Message, row.StartedAt, row.EndedAt, row.Id);
}
