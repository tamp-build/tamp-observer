namespace Tamp.Observer.Domain;

/// <summary>
/// The raw bucket's removal fault as the evaluator last reported it (TOBS-116): consumed events the reader could not
/// remove from the bucket (a spool file the evaluator can read but not delete). Such events are held as consumed and
/// never admitted twice, but the bucket does not drain, so the Storage and health page shows it as a fault. Written
/// by the evaluator whenever the fault changes, and on its first drain after start; one document per installation.
/// Absent until an evaluator that reports it has drained once.
/// </summary>
public class RawBucketStatus
{
    /// <summary>Singleton identity; there is one raw bucket per installation.</summary>
    public string Id { get; set; } = SingletonId;

    public const string SingletonId = "raw-bucket";

    /// <summary>Consumed events still in the bucket because removing them failed. 0 when healthy.</summary>
    public int HeldItems { get; set; }

    /// <summary>When the oldest held event first failed to be removed; null when healthy.</summary>
    public DateTimeOffset? FaultSince { get; set; }

    /// <summary>The most recent removal error; null when healthy.</summary>
    public string? LastError { get; set; }

    /// <summary>True when the reader holds as many unremovable events as it can track and admits nothing new.</summary>
    public bool AdmissionPaused { get; set; }

    /// <summary>When the evaluator wrote this report (UTC).</summary>
    public DateTimeOffset ReportedAt { get; set; }

    /// <summary>True when the report describes a fault.</summary>
    public bool IsFaulted => HeldItems > 0;
}
