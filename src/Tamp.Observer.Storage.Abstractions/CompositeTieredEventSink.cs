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
/// <para>
/// Retrying after a failure part-way is safe (TOBS-134). The system-of-record part carries
/// <see cref="AdmittedBatch.TelemetryFollows"/>, so its transaction records the receipt in the admission ledger as
/// still owing the telemetry write; once that write lands, <paramref name="ledger"/> is told so. A redelivery of a
/// receipt still owing it arrives as <see cref="AdmittedBatch.TelemetryOnly"/> and writes only the telemetry tier, which
/// drops the blocks that did land by their deduplication token: the Issue counts and the Postgres rollup are never
/// projected twice. Without a ledger the receipt stays owing, so every redelivery of it writes the telemetry again,
/// deduplicated only within the tier's window.
/// </para>
/// </summary>
public sealed class CompositeTieredEventSink(IEventSink entitySink, IEventSink telemetrySink, IAdmissionLedger? ledger = null)
    : IEventSink
{
    private readonly IEventSink _entitySink = entitySink;
    private readonly IEventSink _telemetrySink = telemetrySink;
    private readonly IAdmissionLedger? _ledger = ledger;

    /// <summary>The telemetry goes to <paramref name="telemetrySink"/> after the system of record commits.</summary>
    public bool WritesTelemetryTier => true;

    public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
    {
        if (batch.IsEmpty)
            return;

        // Telemetry to the analytical tier, with no entity provisioning and no metrics (kept in Postgres below).
        // The rollup goes here as well: the analytical tier keeps its own materialized copy (TOBS-25 stage 5) so
        // its series reads are served locally. Postgres stays canonical; the columnar copy is derived.
        // Quarantined resources (TOBS-133) are custody, kept in the system of record below, never here.
        var telemetry = batch with
        {
            NewServices = [], NewEnvironments = [], NewVersions = [], Issues = [], Metrics = null, Alerts = null, Quarantined = null,
            TelemetryFollows = false, TelemetryOnly = false,
        };

        // Entities and issues to the system of record; nothing telemetry-shaped. The TOBS-25 rollup rides here
        // too so it always lands in Postgres (read by the Marten and DuckDB providers and the health report), and so
        // do the alerts raised on the Issues (TOBS-128), written to the outbox in the Issues' own transaction. That
        // write commits before the telemetry one below, recording the receipt as owing it (TOBS-134); if the telemetry
        // write then fails, the item comes back as TelemetryOnly and skips this part.
        if (!batch.TelemetryOnly)
        {
            var entities = batch with { Spans = [], Logs = [], TelemetryFollows = !telemetry.IsEmpty };
            if (!entities.IsEmpty || (entities.TelemetryFollows && entities.BatchId is not null))
                await _entitySink.WriteAsync(entities, ct);
        }

        if (!telemetry.IsEmpty)
            await _telemetrySink.WriteAsync(telemetry, ct);

        if (_ledger is not null && batch.BatchId is { Length: > 0 } receipt && (batch.TelemetryOnly || !telemetry.IsEmpty))
            await _ledger.TelemetryWrittenAsync(receipt, ct);
    }
}
