namespace Tamp.Observer.Domain;

/// <summary>
/// The raw bucket's fault as the evaluator last reported it. Consumed events the reader could not remove from the
/// bucket (a spool file the evaluator can read but not delete, TOBS-116) are held as consumed and never admitted
/// twice, but the bucket does not drain, so the Storage and health page shows it as a fault. Files the reader could
/// not read, and orphaned files (half of a pair whose other half is gone) it could not remove, are faults too
/// (TOBS-118); orphans it did remove are counted for information. Malformed envelopes, envelopes naming a payload
/// outside the spool and a spool directory that cannot be listed are faults too (TOBS-123). Written by the evaluator
/// whenever the report changes, and on its first drain after start; one document per installation. Absent until an
/// evaluator that reports it has drained once.
/// </summary>
public class RawBucketStatus
{
    /// <summary>Singleton identity; there is one raw bucket per installation.</summary>
    public string Id { get; set; } = SingletonId;

    public const string SingletonId = "raw-bucket";

    /// <summary>Consumed events still in the bucket because removing them failed. 0 when healthy.</summary>
    public int HeldItems { get; set; }

    /// <summary>When the current fault started; null when healthy.</summary>
    public DateTimeOffset? FaultSince { get; set; }

    /// <summary>The most recent read or removal error; null when healthy.</summary>
    public string? LastError { get; set; }

    /// <summary>True when the reader holds as many unremovable events as it can track and admits nothing new.</summary>
    public bool AdmissionPaused { get; set; }

    /// <summary>Files the latest drain pass could not read; their events are skipped until a pass reads them. 0 when
    /// healthy.</summary>
    public int UnreadableItems { get; set; }

    /// <summary>Orphaned files past their grace period that could not be removed. 0 when healthy.</summary>
    public int UndeletableOrphans { get; set; }

    /// <summary>Orphaned files the evaluator removed since it started (informational, not a fault).</summary>
    public long OrphansRemoved { get; set; }

    /// <summary>When the evaluator last removed an orphaned file; null when it has removed none since it started.</summary>
    public DateTimeOffset? LastOrphanRemovedAt { get; set; }

    /// <summary>Malformed envelopes the latest drain pass found that are not yet old enough to be removed as orphans;
    /// they are never admitted. 0 when healthy.</summary>
    public int MalformedItems { get; set; }

    /// <summary>Envelopes rejected because their payload path is rooted or outside the spool directory; their payload
    /// is never read or removed, and they stay until an operator removes them. 0 when healthy.</summary>
    public int UnsafePayloadPaths { get; set; }

    /// <summary>True when the latest drain pass could not list the spool directory, so nothing is admitted.</summary>
    public bool SpoolUnreadable { get; set; }

    /// <summary>When the evaluator wrote this report (UTC).</summary>
    public DateTimeOffset ReportedAt { get; set; }

    /// <summary>True when the report describes a fault.</summary>
    public bool IsFaulted => HeldItems > 0 || UnreadableItems > 0 || UndeletableOrphans > 0 || MalformedItems > 0
        || UnsafePayloadPaths > 0 || SpoolUnreadable;
}
