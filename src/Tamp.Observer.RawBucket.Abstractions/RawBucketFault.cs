namespace Tamp.Observer.RawBucket.Abstractions;

/// <summary>
/// A raw bucket that has consumed items it could not remove (TOBS-116). Such items are held as consumed by the
/// reader, never handed out again, and their removal is retried, so this is a fault to fix (usually permissions on
/// the spool), not a source of duplicates.
/// </summary>
/// <param name="HeldItems">Acknowledged items still physically in the bucket because removing them failed.</param>
/// <param name="Since">When the oldest of those items first failed to be removed.</param>
/// <param name="LastError">The most recent removal error, for the operator.</param>
/// <param name="AdmissionPaused">True when the reader has stopped handing out new items because it is holding as
/// many unremovable items as it can track: admission waits rather than risk handing an item out twice.</param>
public sealed record RawBucketFault(int HeldItems, DateTimeOffset Since, string LastError, bool AdmissionPaused);

/// <summary>
/// Implemented by raw-bucket readers whose acknowledgement can fail without throwing (the file spool, where a
/// consumed file can be readable but not deletable). The evaluator reports the fault so the Storage and health page
/// shows it (TOBS-116).
/// </summary>
public interface IRawBucketFaultSource
{
    /// <summary>The current fault, or null when every acknowledged item has been removed.</summary>
    RawBucketFault? CurrentFault { get; }
}
