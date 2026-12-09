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
