namespace Tamp.Observer.RawBucket.Abstractions;

/// <summary>
/// What a raw bucket reports about the items it cannot drain cleanly. The fault parts are consumed items it could
/// not remove (TOBS-116), items it could not read, and orphaned items it could not remove (TOBS-118), malformed items,
/// items naming a payload outside the bucket, and a bucket that cannot be listed at all (TOBS-123). Consumed items
/// that could not be removed are held as consumed by the reader, never handed out again, and their removal is
/// retried, so this is a fault to fix (usually permissions on the spool), not a source of duplicates.
/// <see cref="OrphansRemoved"/> is informational: orphans removed are cleaned up, not a fault.
/// </summary>
/// <param name="HeldItems">Acknowledged items still physically in the bucket because removing them failed.</param>
/// <param name="Since">When the current fault started: the oldest held item's first failed removal, or the first
/// pass that found an unreadable, malformed or rejected item, an orphan it could not remove, or a bucket it could not
/// list. Null when there is no fault.</param>
/// <param name="LastError">The most recent read or removal error, for the operator. Empty when there is no fault.</param>
/// <param name="AdmissionPaused">True when the reader has stopped handing out new items because it is holding as
/// many unremovable items as it can track: admission waits rather than risk handing an item out twice.</param>
/// <param name="UnreadableItems">Items the latest read pass found but could not read (an IO or access error); they
/// are skipped, and read again on the next pass.</param>
/// <param name="UndeletableOrphans">Orphans past their grace period that the latest pass could not remove: half of
/// a pair whose other half is gone, or an abandoned temporary file. They are never handed out.</param>
/// <param name="OrphansRemoved">Orphans removed since the reader started.</param>
/// <param name="LastOrphanRemovedAt">When the most recent orphan was removed; null when none has been.</param>
/// <param name="MalformedItems">Malformed items the latest pass found (an envelope that is not JSON, not an envelope,
/// or names no payload) still inside their grace period. They are never handed out; once past the grace period they
/// are removed as orphans.</param>
/// <param name="UnsafePayloadPaths">Items the latest pass rejected because they name a payload that is rooted or
/// outside the bucket. The payload is never read or removed; the item stays until an operator removes it.</param>
/// <param name="BucketUnreadable">True when the latest pass could not list the bucket at all (a permission error on
/// the spool directory): nothing is read or handed out until a listing succeeds.</param>
public sealed record RawBucketFault(
    int HeldItems,
    DateTimeOffset? Since,
    string LastError,
    bool AdmissionPaused,
    int UnreadableItems = 0,
    int UndeletableOrphans = 0,
    long OrphansRemoved = 0,
    DateTimeOffset? LastOrphanRemovedAt = null,
    int MalformedItems = 0,
    int UnsafePayloadPaths = 0,
    bool BucketUnreadable = false)
{
    /// <summary>True when something in the bucket cannot be read or removed; false when the report only counts
    /// orphans that were removed.</summary>
    public bool IsFaulted => HeldItems > 0 || UnreadableItems > 0 || UndeletableOrphans > 0 || MalformedItems > 0
        || UnsafePayloadPaths > 0 || BucketUnreadable;
}

/// <summary>
/// Implemented by raw-bucket readers whose acknowledgement or reads can fail per item without throwing (the file
/// spool, where a consumed file can be readable but not deletable, or one file can be unreadable). The evaluator
/// reports the fault so the Storage and health page shows it (TOBS-116, TOBS-118, TOBS-123).
/// </summary>
public interface IRawBucketFaultSource
{
    /// <summary>The current report, or null when there is no fault and no orphan has been removed.</summary>
    RawBucketFault? CurrentFault { get; }
}
