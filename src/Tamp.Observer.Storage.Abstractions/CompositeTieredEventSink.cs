namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// A write sink that fans an admitted batch across two tiers (ADR 0005): entities and issues go to the
/// system-of-record sink (Postgres), the high-volume telemetry (spans and logs) goes to the analytical sink
/// (e.g. ClickHouse). This is what lets the ClickHouse telemetry tier be a deploy-time dial rather than a
/// fork of the admit path: the evaluator still writes one <see cref="AdmittedBatch"/> through one
/// <see cref="IEventSink"/>; the split happens here.
///
/// The two writes are not a cross-engine transaction (no engine spans both), which is consistent with
/// Postgres being the system of record for entities and the columnar tier holding only telemetry.
/// </summary>
public sealed class CompositeTieredEventSink(IEventSink entitySink, IEventSink telemetrySink) : IEventSink
{
    private readonly IEventSink _entitySink = entitySink;
    private readonly IEventSink _telemetrySink = telemetrySink;

    public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
    {
        if (batch.IsEmpty)
            return;

        // Entities and issues to the system of record; nothing telemetry-shaped. The TOBS-25 rollup rides here
        // too so it always lands in Postgres (read by the Marten and DuckDB providers and the health report), and so
        // do the alerts raised on the Issues (TOBS-128), written to the outbox in the Issues' own transaction. That
        // write commits before the telemetry one below; if the telemetry write then fails, the item is retried, the
        // Issue already exists, and no second alert is raised.
        var entities = batch with { Spans = [], Logs = [] };
        if (!entities.IsEmpty)
            await _entitySink.WriteAsync(entities, ct);

        // Telemetry to the analytical tier, with no entity provisioning and no metrics (kept in Postgres above).
        // The rollup goes here as well: the analytical tier keeps its own materialized copy (TOBS-25 stage 5) so
        // its series reads are served locally. Postgres stays canonical; the columnar copy is derived.
        // Quarantined resources (TOBS-133) are custody, kept in the system of record above, never here.
        var telemetry = batch with
        {
            NewServices = [], NewEnvironments = [], NewVersions = [], Issues = [], Metrics = null, Alerts = null, Quarantined = null,
        };
        if (!telemetry.IsEmpty)
            await _telemetrySink.WriteAsync(telemetry, ct);
    }
}
