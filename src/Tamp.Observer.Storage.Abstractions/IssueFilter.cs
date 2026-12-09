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
/// The <c>area:</c> constraint of an issue-list query (TOBS-72), already resolved from names to ids. An Issue's Areas
/// are its triage tags (<see cref="IssueTriage"/>): it matches when tagged with any of <see cref="AreaIds"/>. An Issue
/// nobody has tagged falls back to its Service's OTel <c>service.namespace</c>, so it matches when its Service is one of
/// <see cref="NamespaceServiceIds"/>. A tag is the more specific statement: once an Issue carries one, the namespace
/// no longer speaks for it. Both lists empty means the names matched nothing.
/// </summary>
public sealed record IssueAreaFilter(IReadOnlyList<Guid> AreaIds, IReadOnlyList<Guid> NamespaceServiceIds)
{
    /// <summary>True when no Area of the vocabulary and no service namespace carried the names.</summary>
    public bool MatchesNothing => AreaIds.Count == 0 && NamespaceServiceIds.Count == 0;
}

/// <summary>
/// A resolved issue-list query (TOBS-32): the user's terms already mapped from names to entity ids by the API.
/// Constraints AND together; values inside one list OR together. A null list means "no constraint"; an EMPTY
/// list means the term matched nothing (e.g. <c>service:nope</c>), so the query honestly returns no rows rather
/// than silently dropping the term. <see cref="ShortIds"/> narrows to Issues by their per-project number
/// (TOBS-65, an <c>ISS-1042</c> or <c>id:1042</c> term). <see cref="AffectedBy"/> is the filter bar's version
/// (TOBS-141): it ANDs with any <c>version:</c> terms in <see cref="Versions"/>, which OR among themselves. An
/// Environment scope arrives as <see cref="Fingerprints"/>: the Issues with an occurrence in it.
/// </summary>
public sealed record IssueFilter(
    Guid ProjectId,
    IReadOnlyList<IssueStatus>? Statuses = null,
    IReadOnlyList<Guid>? ServiceIds = null,
    IReadOnlyList<IssueVersionRef>? Versions = null,
    IReadOnlyList<string>? Text = null,
    IReadOnlyList<string>? Fingerprints = null,
    IssueAreaFilter? Areas = null,
    IssueSort Sort = IssueSort.LastSeen,
    int Limit = 100,
    IReadOnlyList<long>? ShortIds = null,
    IssueVersionRef? AffectedBy = null)
{
    /// <summary>True when some constraint resolved to an empty set, so no issue can match.</summary>
    public bool MatchesNothing =>
        Statuses is { Count: 0 } || ServiceIds is { Count: 0 } || Versions is { Count: 0 } || Fingerprints is { Count: 0 }
        || Areas is { MatchesNothing: true } || ShortIds is { Count: 0 };
}
