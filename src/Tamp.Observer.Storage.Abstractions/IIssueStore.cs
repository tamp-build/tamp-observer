using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// Read/write of the Issue grouping entity (ADR 0015). Issues always live in the Postgres system of record
/// (never the analytical tier), so this is a Marten-backed store rather than a per-engine translator like
/// <see cref="IObservabilityStore"/>.
/// </summary>
public interface IIssueStore
{
    /// <summary>List a project's issues, most-recently-seen first, optionally filtered by status and service.</summary>
    Task<IReadOnlyList<Issue>> ListAsync(
        Guid projectId, IssueStatus? status = null, Guid? serviceId = null, int limit = 100, CancellationToken ct = default);

    /// <summary>The issue-list query (TOBS-32): status / service / version / fingerprint constraints plus free-text
    /// terms, evaluated by the store so filtering reaches every issue, not just a loaded page.</summary>
    Task<IReadOnlyList<Issue>> QueryAsync(IssueFilter filter, CancellationToken ct = default);

    /// <summary>One issue by id within a project, or null.</summary>
    Task<Issue?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default);

    /// <summary>One issue by its per-project short number (TOBS-65, the 1042 of <c>ISS-1042</c>), or null. Issue
    /// URLs accept the short form, which resolves through this.</summary>
    async Task<Issue?> GetByShortIdAsync(Guid projectId, long shortId, CancellationToken ct = default) =>
        (await QueryAsync(new IssueFilter(projectId, Limit: 1, ShortIds: [shortId]), ct)).FirstOrDefault();

    /// <summary>One issue by its fingerprint within a project, or null. Resolves the correlation walk back to its
    /// Issue when anchored on a trace or session occurrence.</summary>
    Task<Issue?> GetByFingerprintAsync(Guid projectId, string fingerprint, CancellationToken ct = default);

    /// <summary>Issue counts per status for a project, computed by the store (a count in the database, never by
    /// loading the Issues). Statuses with no Issues may be absent.</summary>
    Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(Guid projectId, CancellationToken ct = default);

    /// <summary>Issue counts per status for the Issues matching <paramref name="filter"/>'s constraints (TOBS-141: the
    /// tab badges and Overview tiles scoped to the filter bar's Environment and Version), counted by the store. The
    /// filter's statuses, sort and limit do not apply: every status is counted. A filter that matches nothing counts
    /// nothing.</summary>
    Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(IssueFilter filter, CancellationToken ct = default);

    /// <summary>Set an issue's status (resolve/reopen/ignore). Records the resolving version when provided.
    /// Returns false if the issue does not exist.</summary>
    Task<bool> SetStatusAsync(
        Guid projectId, Guid issueId, IssueStatus status, long? resolvedInVersionSequence = null, CancellationToken ct = default);
}
