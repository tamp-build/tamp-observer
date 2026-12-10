namespace Tamp.Observer.Domain;

/// <summary>
/// What the replay retention pass (TOBS-126) last did. The pass runs in the API, because the replay blobs live on the
/// API's volume where the evaluator's retention pass cannot reach them (ADR 0024 section 6), so it reports in its own
/// document rather than in the evaluator's <see cref="RetentionStatus"/>: two processes writing one document would
/// overwrite each other's fields. The Storage and health page reads both. One document per installation; absent until
/// the first pass completes, which the page shows as "not reported yet".
/// </summary>
public class ReplayRetentionStatus
{
    /// <summary>Singleton identity; there is one replay retention pass per installation.</summary>
    public string Id { get; set; } = SingletonId;

    public const string SingletonId = "replay-retention";

    /// <summary>Sessions whose last chunk arrived more than this many days ago are purged with their blobs.</summary>
    public int RetentionDays { get; set; }

    /// <summary>How often the pass runs, in minutes.</summary>
    public int IntervalMinutes { get; set; }

    /// <summary>When the last pass finished (UTC).</summary>
    public DateTimeOffset? LastRunAt { get; set; }

    /// <summary>Session metadata rows the last pass removed.</summary>
    public long LastSessionsRemoved { get; set; }

    /// <summary>Blob chunks the last pass removed, those of the sessions it removed and of orphans together.</summary>
    public long LastChunksRemoved { get; set; }

    /// <summary>Of <see cref="LastChunksRemoved"/>, the chunks of orphan blobs: blobs with no session metadata, left by
    /// an earlier pass that stopped between deleting a session's metadata and its blob.</summary>
    public long LastOrphanChunksRemoved { get; set; }

    /// <summary>Spent recording flags the last pass removed (TOBS-230): closed with no recording under them, or whose
    /// recording's replay is gone.</summary>
    public long LastTriggersRemoved { get; set; }

    /// <summary>Why the last pass failed, or null when it succeeded.</summary>
    public string? LastError { get; set; }
}
