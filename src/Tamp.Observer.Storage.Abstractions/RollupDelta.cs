namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// One per-bucket signal rollup row delta produced on admit (TOBS-25): the counts/bytes and latency+freshness
/// histograms to fold into <c>observer_rollup_signal</c> at (project, service, signal, bucket). Histograms are
/// fixed-length <see cref="Tamp.Observer.Domain.LatencyHistogram.Buckets"/> arrays; the sink adds them element-wise
/// into the stored row. <c>Signal</c> is one of "span", "log", "metric".
/// <para><c>FreshHist</c> is the source delay (receivedAt minus event time). <c>AdmitHist</c> and
/// <c>AdmitMaxNano</c> are the raw-bucket wait (admitted minus receivedAt, i.e. received to queryable) that the
/// Storage and health page charts as freshness and raw-bucket lag (TOBS-33). Both are optional: a row built
/// without them (the backfill, which cannot know when a historical event was admitted) records no samples.</para>
/// <para><c>LatMaxNano</c> is the longest span duration folded into <c>LatHist</c> (TOBS-143). It merges by maximum,
/// so it stays exact however rows are combined, and it bounds a percentile read from the histogram, which would
/// otherwise interpolate past the slowest span actually seen. 0 means not recorded (a row written before it existed).</para>
/// <para><c>EnvironmentId</c> and <c>VersionId</c> are part of every rollup key (TOBS-161), so the rollup reads can be
/// narrowed to the filter bar's Environment and Version. <see cref="Guid.Empty"/> is "unknown": an event with no
/// <c>deployment.environment</c> has no Environment, and a row written before the rollup carried these dimensions has
/// neither (<see cref="RollupDimensions"/>).</para>
/// </summary>
public sealed record SignalRollupRow(
    Guid ProjectId, Guid ServiceId, string Signal, long BucketStart,
    long EventCount, long ErrorCount, long Bytes, long[] LatHist, long[] FreshHist,
    long[]? AdmitHist = null, long AdmitMaxNano = 0, long LatMaxNano = 0,
    Guid EnvironmentId = default, Guid VersionId = default);

/// <summary>Per-operation (span name) rollup row delta: calls + errors + a latency histogram at
/// (project, service, environment, version, operation, bucket). Drives top-operations and per-operation p95/calls series
/// (TOBS-25). <c>LatMaxNano</c> is the longest duration in <c>LatHist</c>, and the Environment and Version are keyed, as
/// on <see cref="SignalRollupRow"/>.</summary>
public sealed record OperationRollupRow(
    Guid ProjectId, Guid ServiceId, string Operation, long BucketStart,
    long Count, long ErrorCount, long[] LatHist, long LatMaxNano = 0,
    Guid EnvironmentId = default, Guid VersionId = default);

/// <summary>Per-Issue occurrence rollup row delta: the occurrence count for a fingerprint at
/// (project, service, environment, version, fingerprint, bucket). Drives the per-issue sparkline (TOBS-25).</summary>
public sealed record IssueRollupRow(
    Guid ProjectId, Guid ServiceId, string Fingerprint, long BucketStart, long Count,
    Guid EnvironmentId = default, Guid VersionId = default);

/// <summary>A distinct (fingerprint, session) pair seen on admit, with the latest time it was seen. A dedup set
/// so distinct-session-per-issue over a window is COUNT(DISTINCT session_id), not a sum of per-bucket counts (TOBS-25).
/// Kept per Environment and Version (TOBS-161): an unscoped read takes a pair's latest sighting across them all.</summary>
public sealed record IssueSessionRow(
    Guid ProjectId, Guid ServiceId, string Fingerprint, string SessionId, long LastSeenNano,
    Guid EnvironmentId = default, Guid VersionId = default);

/// <summary>
/// The rollup deltas accumulated while admitting one batch (TOBS-25), carried on <see cref="AdmittedBatch"/> and
/// persisted by the sink in the same transaction as the documents.
/// </summary>
public sealed record RollupDelta(
    IReadOnlyList<SignalRollupRow> Signals,
    IReadOnlyList<OperationRollupRow> Operations,
    IReadOnlyList<IssueRollupRow> Issues,
    IReadOnlyList<IssueSessionRow> Sessions)
{
    public static RollupDelta Empty { get; } = new([], [], [], []);

    public bool IsEmpty => Signals.Count == 0 && Operations.Count == 0 && Issues.Count == 0 && Sessions.Count == 0;
}

/// <summary>
/// The Environment and Version dimensions of the rollup (TOBS-161). Every rollup row is keyed by them as well as by
/// project, service and bucket, so the rollup reads honour the filter bar's scope. An event with no
/// <c>deployment.environment</c> is keyed under <see cref="Unknown"/> for its Environment.
/// <para>Rows written before the rollup carried the dimensions are not rewritten: they read as <see cref="Unknown"/>
/// for both, so an unscoped read still counts them while no Environment or Version filter ever matches them. History
/// from before the upgrade therefore stays unscoped (docs/deployment.md).</para>
/// </summary>
public static class RollupDimensions
{
    /// <summary>The key value for an unknown Environment or Version: the all-zero id, which no entity is given.</summary>
    public static readonly Guid Unknown = Guid.Empty;

    /// <summary>The rollup key value for an event's Environment: its id, or <see cref="Unknown"/> when it has none.</summary>
    public static Guid Environment(Guid? environmentId) => environmentId ?? Unknown;
}
