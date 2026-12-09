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
    // item carries the same id, which lets a sink make a partially-landed write idempotent (TOBS-85). Optional; null
    // means the sink cannot deduplicate a retry.
    string? BatchId = null)
{
    public bool IsEmpty =>
        NewServices.Count == 0 && NewEnvironments.Count == 0 && NewVersions.Count == 0
        && Spans.Count == 0 && Logs.Count == 0 && Issues.Count == 0
        && (Rollups?.IsEmpty ?? true) && (Metrics is null || Metrics.Count == 0);
}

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
    /// <see cref="AdmittedBatch.IssueVersions"/>.</summary>
    Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default);
}
