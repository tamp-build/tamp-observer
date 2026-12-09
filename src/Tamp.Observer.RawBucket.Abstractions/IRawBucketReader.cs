namespace Tamp.Observer.RawBucket.Abstractions;

/// <summary>
/// One ready raw event drained from the bucket: its envelope, payload bytes, and an opaque
/// provider handle the reader uses to acknowledge consumption.
/// </summary>
/// <param name="QuarantineReason">Set when the reader has given up on the item (TOBS-132, TOBS-133): it was handed out
/// too many times without being acknowledged (it failed or crashed the evaluator each time, other than transiently),
/// or it is malformed. The evaluator
/// quarantines it with this reason instead of evaluating it, so one bad item cannot block the bucket.</param>
public sealed record RawBucketItem(RawEnvelope Envelope, byte[] Payload, object Handle, string? QuarantineReason = null);

/// <summary>
/// The drain side of the raw-bucket tier dial (ADR 0004 section 2). The evaluator consumes through this
/// interface; providers (file spool for the floor, Valkey Streams for the high tier) are selected by
/// config, never a code fork. Every provider must deliver events in arrival order (the version sequence
/// depends on it, ADR 0008) and support at-least-once semantics: an item is removed from the bucket only
/// when acknowledged.
/// </summary>
public interface IRawBucketReader
{
    /// <summary>Read up to <paramref name="maxItems"/> ready events, oldest first. Empty when none.</summary>
    Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default);

    /// <summary>Acknowledge an item as consumed, removing it from the bucket (delete / XACK).</summary>
    Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default);
}

/// <summary>
/// Implemented by raw-bucket readers that redeliver an unacknowledged item and give up on it after too many failed
/// attempts (TOBS-132, TOBS-133). The evaluator reports why an item failed, so the quarantine record it eventually gets
/// names the error, and whether the failure was transient: a transient failure (the store is unreachable or timed
/// out) is retried as often as it takes and never counts towards giving up; any other failure does.
/// Recording is best effort: an implementation never throws, so the original failure is what propagates.
/// </summary>
public interface IRawBucketFailureRecorder
{
    /// <summary>Remember <paramref name="error"/> as the latest reason <paramref name="item"/> could not be consumed.
    /// <paramref name="transient"/> is true when the failure passes on its own and must not count against the
    /// item.</summary>
    Task RecordFailureAsync(RawBucketItem item, Exception error, bool transient, CancellationToken ct = default);
}
