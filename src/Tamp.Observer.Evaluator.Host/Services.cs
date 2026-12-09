using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.RawBucket.FileSpool;
using Tamp.Observer.RawBucket.Valkey;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Evaluator.Host;

/// <summary>Prunes raw telemetry (TOBS-24) and the rollup (TOBS-25) past their retention windows on a fixed
/// interval, and records each pass for the Storage and health page (TOBS-33). Best-effort: a failed prune is
/// recorded and retried next tick, so it never takes the evaluator down. The rollup window is kept longer so
/// aggregates survive after the raw events are gone.</summary>
sealed class RetentionService(string connectionString, IDocumentStore store, RetentionPolicy policy) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RetentionRunner.RunOnceAsync(connectionString, store, policy, DateTimeOffset.UtcNow, stoppingToken); }
            catch (OperationCanceledException) { break; }
            try { await Task.Delay(policy.Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

/// <summary>Live-config alert dispatcher (ADR 0016, TOBS-29): on each dispatch it reads the persisted
/// <see cref="ChannelSettings"/> and builds the enabled channels and routing matrix from it, so admin edits in the
/// UI take effect without restarting the evaluator. Falls back to env-configured channels when the saved config
/// enables none (a fresh install). With the installation's public URL known, each Issue alert carries the short link
/// to its Issue (TOBS-98, see <see cref="AlertLinks"/>). Every alert and its per-channel outcomes go to the alert
/// history (TOBS-99); a channel or recording failure is logged and never reaches ingest.</summary>
sealed class DbChannelAlertDispatcher(
    IDocumentStore store, HttpClient http, IReadOnlyList<INotificationChannel> envFallback, Uri? publicUrl = null,
    IAlertRecorder? recorder = null, ILogger? log = null)
    : IAlertDispatcher
{
    public async Task DispatchAsync(IReadOnlyList<AlertEvent> alerts, IEnforcementGate gate, CancellationToken ct = default)
    {
        await using var session = store.QuerySession();
        var settings = await session.LoadAsync<ChannelSettings>(ChannelSettings.SingletonId, ct);
        var linked = alerts.Select(a => AlertLinks.Apply(a, publicUrl)).ToList();
        await ChannelFactory.Dispatcher(settings, http, envFallback,
                (channel, ex) => log?.LogWarning(ex, "Alert delivery to {Channel} failed", channel),
                recorder,
                ex => log?.LogWarning(ex, "Recording {Count} alert(s) in the alert history failed", linked.Count))
            .DispatchAsync(linked, gate, ct);
    }
}
