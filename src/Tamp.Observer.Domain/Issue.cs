namespace Tamp.Observer.Domain;

/// <summary>Lifecycle of an <see cref="Issue"/> (ADR 0015).</summary>
public enum IssueStatus
{
    /// <summary>Active, not yet acted on.</summary>
    Unresolved = 0,
    /// <summary>A human marked it resolved (records the resolving version).</summary>
    Resolved = 1,
    /// <summary>A human chose to ignore it.</summary>
    Ignored = 2,
    /// <summary>A resolved issue recurred in a later version; active again.</summary>
    Regressed = 3,
}

/// <summary>
/// The core error-grouping entity (ADR 0015): N occurrences of the same bug collapsed into one record,
/// keyed by a stable fingerprint within a Service, with count, timing, affected versions, and a status.
/// The resolved/regressed state machine is computable thanks to the server-assigned Version sequence
/// (ADR 0008).
/// </summary>
public class Issue
{
    public Guid Id { get; set; }

    public Guid ProjectId { get; set; }
    public Guid ServiceId { get; set; }

    /// <summary>
    /// The human-readable number of this Issue within its Project (TOBS-65), shown as <c>ISS-{n}</c> (see
    /// <see cref="IssueShortId"/>). Server-assigned from a per-project counter in the same transaction that first
    /// writes the Issue, so it is unique within the Project and never reused. The authoritative mapping lives in a
    /// ledger beside the documents, keyed by the Issue id, and every write that finds this field empty restores it
    /// from there, so the evaluator's whole-document rewrite can neither lose nor change it. Null only for an Issue
    /// written before numbering existed, until the evaluator's startup backfill numbers it.
    /// </summary>
    public long? ShortId { get; set; }

    /// <summary>Stable grouping key (hash) within the Service.</summary>
    public required string Fingerprint { get; set; }

    /// <summary>Human-facing title (error type, or the operation/body it was derived from).</summary>
    public required string Title { get; set; }

    /// <summary>The exception type when known (from OTLP attributes).</summary>
    public string? ErrorType { get; set; }

    public IssueStatus Status { get; set; } = IssueStatus.Unresolved;

    public long Count { get; set; }
    public DateTimeOffset FirstSeenAtUtc { get; set; }
    public DateTimeOffset LastSeenAtUtc { get; set; }

    // Version axis (ADR 0008): sequences make "resolved in N / regressed in N+2" computable.
    public long FirstSeenVersionSequence { get; set; }
    public long LastSeenVersionSequence { get; set; }
    public long? ResolvedInVersionSequence { get; set; }
    public List<long> AffectedVersionSequences { get; set; } = [];

    /// <summary>
    /// Apply a human status change (resolve, reopen, ignore). Resolving records the version it was resolved in:
    /// <paramref name="resolvedInVersionSequence"/> when given, else the latest version the issue was seen in, so a
    /// recurrence in any later version regresses it. Reopening clears that version; ignoring keeps it.
    /// </summary>
    public void ApplyStatus(IssueStatus status, long? resolvedInVersionSequence = null)
    {
        Status = status;
        if (status == IssueStatus.Resolved)
            ResolvedInVersionSequence = resolvedInVersionSequence ?? LastSeenVersionSequence;
        else if (status == IssueStatus.Unresolved)
            ResolvedInVersionSequence = null;
    }

    /// <summary>
    /// The regression rule (ADR 0008): a resolved issue that recurs in a version later than the one it was resolved
    /// in becomes <see cref="IssueStatus.Regressed"/>. Returns true when this occurrence flipped it.
    /// </summary>
    public bool RegressIfRecurredAfterResolve(long versionSequence)
    {
        if (Status != IssueStatus.Resolved
            || ResolvedInVersionSequence is not long resolvedSeq
            || versionSequence <= resolvedSeq)
            return false;
        Status = IssueStatus.Regressed;
        return true;
    }
}
