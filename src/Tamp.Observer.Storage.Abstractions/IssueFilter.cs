using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>Ordering for an issue list query (TOBS-32). Every order is newest/largest first.</summary>
public enum IssueSort
{
    /// <summary>Most recently seen first (the default).</summary>
    LastSeen = 0,
    /// <summary>Most recently first-seen first (newest issues).</summary>
    FirstSeen = 1,
    /// <summary>Highest occurrence count first.</summary>
    Events = 2,
}

/// <summary>One Service version an issue may be affected by: version sequences are per-Service (ADR 0008), so a
/// version filter is always the pair, never a bare sequence.</summary>
public sealed record IssueVersionRef(Guid ServiceId, long Sequence);

/// <summary>
/// A resolved issue-list query (TOBS-32): the user's terms already mapped from names to entity ids by the API.
/// Constraints AND together; values inside one list OR together. A null list means "no constraint"; an EMPTY
/// list means the term matched nothing (e.g. <c>service:nope</c>), so the query honestly returns no rows rather
/// than silently dropping the term.
/// </summary>
public sealed record IssueFilter(
    Guid ProjectId,
    IReadOnlyList<IssueStatus>? Statuses = null,
    IReadOnlyList<Guid>? ServiceIds = null,
    IReadOnlyList<IssueVersionRef>? Versions = null,
    IReadOnlyList<string>? Text = null,
    IReadOnlyList<string>? Fingerprints = null,
    IssueSort Sort = IssueSort.LastSeen,
    int Limit = 100)
{
    /// <summary>True when some constraint resolved to an empty set, so no issue can match.</summary>
    public bool MatchesNothing =>
        Statuses is { Count: 0 } || ServiceIds is { Count: 0 } || Versions is { Count: 0 } || Fingerprints is { Count: 0 };
}
