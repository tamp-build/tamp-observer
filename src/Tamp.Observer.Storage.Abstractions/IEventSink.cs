using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// A fully-resolved unit of admitted work: the entities discovered on this event that need persisting
/// (Project is never here; it is the human-granted trust root, ADR 0007) plus the promoted telemetry,
/// already stamped with resolved entity ids. Resolution (the reads) happens before the sink; the sink
/// only persists.
/// </summary>
public sealed record AdmittedBatch(
    IReadOnlyList<Service> NewServices,
    IReadOnlyList<DeploymentEnvironment> NewEnvironments,
    IReadOnlyList<ServiceVersion> NewVersions,
    IReadOnlyList<IngestedSpan> Spans,
    IReadOnlyList<IngestedLog> Logs,
    IReadOnlyList<Issue> Issues,
    // The time-bucketed rollup deltas to fold in on this write (TOBS-25). Optional so existing callers/tests
    // keep compiling; null is treated as empty.
    RollupDelta? Rollups = null,
    // Gauge/sum metric data points admitted on this write (TOBS-43). Optional; null is treated as empty.
    IReadOnlyList<IngestedMetric>? Metrics = null,
    // The stored version each existing Issue in Issues was read at, by Issue id (TOBS-73). The sink writes such an
    // Issue only if it is still at that version and otherwise fails the whole batch with
    // IssueWriteConflictException, so a concurrent status change is never overwritten. Issues absent here must be
    // new: an Issue that already exists is never overwritten blindly, so writing one without its version is refused
    // the same way. Optional; null means every Issue in the batch is new.
    IReadOnlyDictionary<Guid, Guid>? IssueVersions = null,
    // A stable identity of the unit of work this batch was admitted from (the spool receipt id). A retry of the same
    // item carries the same id, which lets a sink make a partially-landed write idempotent (TOBS-85), and the
    // system-of-record sink writes it to the admission ledger in the batch's own transaction (TOBS-134), refusing a
    // batch whose id the ledger already holds. Optional; null means the sink cannot deduplicate a retry.
    string? BatchId = null,
    // The alerts the projection raised on this batch's Issues (ADR 0016, TOBS-128). The system-of-record sink writes
    // them to the alert outbox in the same transaction as the Issues, so an alert exists exactly when its Issue change
    // committed; a delivery worker sends it later, off the ingest path. Optional; null means none.
    IReadOnlyList<IssueAlertIntent>? Alerts = null,
    // The resources of the same raw item that were rejected (TOBS-133): the collector batches requests from several
    // senders into one item, so each resource is admitted or quarantined on its own. The system-of-record sink writes
    // them in the same transaction as the admitted part, so an item's whole outcome commits together (and a receipt
    // ledger wraps that one write, TOBS-134). Optional; null means none.
    IReadOnlyList<QuarantinedResource>? Quarantined = null,
    // Set on the system-of-record part of a batch whose telemetry goes to a separate tier after it commits
    // (CompositeTieredEventSink, TOBS-134): the admission ledger records the receipt as owing that write until the
    // tier confirms it, so a crash or a failed telemetry write in between retries only the telemetry.
    bool TelemetryFollows = false,
    // A redelivery of a receipt whose system-of-record part already committed and whose telemetry tier write was not
    // confirmed (TOBS-134). Only the telemetry tier is written: the system-of-record sink writes nothing at all (no
    // entities, Issues, rollup or ledger row), so nothing it counts is counted twice.
    bool TelemetryOnly = false)
{
    public bool IsEmpty =>
        NewServices.Count == 0 && NewEnvironments.Count == 0 && NewVersions.Count == 0
        && Spans.Count == 0 && Logs.Count == 0 && Issues.Count == 0
        && (Rollups?.IsEmpty ?? true) && (Metrics is null || Metrics.Count == 0)
        && (Quarantined is null || Quarantined.Count == 0);
}

/// <summary>
/// One quarantined part of a raw item (TOBS-133): its record, and the bytes to keep for replay (a standalone OTLP
/// payload of the same signal), or null when none are kept. The record's id is derived from the item's receipt, so
/// writing the same part twice keeps one.
/// </summary>
public sealed record QuarantinedResource(QuarantinedEvent Record, byte[]? Payload);

/// <summary>
/// An alert raised on one Issue of an <see cref="AdmittedBatch"/> (ADR 0016, TOBS-128): <see cref="Kind"/> is the alert
/// kind's name (NewIssue or RegressedIssue), <see cref="IssueId"/> one of the batch's Issues, and <see cref="Count"/>
/// and <see cref="VersionSequence"/> the ones when it was raised. <see cref="Id"/> is the outbox id; writing the same
/// id twice keeps one alert. The rest of the alert (title, short id) is taken from the Issue as it is written.
/// </summary>
public sealed record IssueAlertIntent(Guid Id, string Kind, Guid IssueId, long Count, long VersionSequence);

/// <summary>
/// The single durable WRITE contract into the store (ADR 0006). The contract is identical whether the
/// caller is the evaluator's admit path or a backfill/parallel-run consumer during a tier cutover
/// (ADR 0005 section 6). Buffering slots in FRONT of the sink; it is never a rewrite of it, which is what
/// lets the raw-bucket tier and cutover be config, not a fork.
/// </summary>
public interface IEventSink
{
    /// <summary>Persist an admitted batch atomically. Throws <see cref="IssueWriteConflictException"/>, having
    /// written nothing, when an Issue changed after the version recorded in
    /// <see cref="AdmittedBatch.IssueVersions"/> or another writer created an Issue new in the batch first (TOBS-238),
    /// and <see cref="BatchAlreadyAdmittedException"/>, having written nothing, when the admission ledger already holds
    /// <see cref="AdmittedBatch.BatchId"/> (TOBS-134), and
    /// <see cref="EntityProvisionConflictException"/>, having written nothing, when another writer created one of the
    /// batch's new entities under the same natural key first (TOBS-236).</summary>
    Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default);

    /// <summary>True when this sink writes telemetry to a separate tier after the system of record commits, and so
    /// can finish an <see cref="AdmittedBatch.TelemetryOnly"/> batch (TOBS-134). A sink without one writes nothing for
    /// such a batch, so the evaluator does not hand it one: a receipt still owing a telemetry tier write when the tier
    /// is switched off is quarantined instead (TOBS-206).
    /// <para>
    /// There is deliberately no default (TOBS-211): every sink states its value. A single-tier sink, including the
    /// telemetry tier's own sink, answers false; <see cref="CompositeTieredEventSink"/> answers true; a sink that
    /// delegates to another (a decorator) forwards the inner sink's value, or a wrapped tiered sink would read as
    /// running without the tier and the evaluator would quarantine the telemetry it owes.
    /// </para></summary>
    bool WritesTelemetryTier { get; }
}
