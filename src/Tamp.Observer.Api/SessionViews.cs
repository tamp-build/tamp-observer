using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>
/// Assembles the session-replay read views (TOBS-30, design 7.4): the session list enriched with how many
/// Issues each session hit, and one session's metadata with its correlated server errors resolved to Issues.
/// Kept out of Program.cs so the composition is unit-testable against store doubles.
/// </summary>
public static class SessionViews
{
    /// <summary>Upper bound on correlated errors returned for one session; a replay timeline cannot use more.</summary>
    public const int MaxServerErrors = 200;

    public static Task<IReadOnlyList<SessionListItem>> ListAsync(
        Guid projectId, int limit, IReplaySessionStore sessions, IObservabilityStore store, CancellationToken ct) =>
        ListAsync(projectId, limit, sessions, store, null, ct);

    /// <summary>The session list narrowed to the filter bar's scope (TOBS-141): see <see cref="FilterFor"/>.</summary>
    public static async Task<IReadOnlyList<SessionListItem>> ListAsync(
        Guid projectId, int limit, IReplaySessionStore sessions, IObservabilityStore store, ReplaySessionFilter? filter,
        CancellationToken ct)
    {
        // Bounded here as well as in the store (TOBS-176): the issue counts below are read for every row's id.
        var rows = await sessions.ListAsync(projectId, Math.Min(limit, IReplaySessionStore.MaxListLimit), filter, ct);
        if (rows.Count == 0)
            return [];

        var counts = await store.GetSessionIssueCountsAsync(projectId, rows.Select(r => r.SessionId).ToList(), ct);
        return rows.Select(r => new SessionListItem(
            r.SessionId, r.StartedAtUtc, r.LastEventAtUtc, r.EventCount, r.PayloadBytes, r.StartUrl, r.UserAgent,
            r.Attributes ?? new Dictionary<string, string>(),
            counts is null ? null : counts.GetValueOrDefault(r.SessionId))).ToList();
    }

    /// <summary>The session filter for the filter bar's scope (TOBS-141), or null for no scope. A session holds the
    /// labels its capture stamped, not entity ids, so the Environment matches by name, and the Version by its version
    /// string and its Service (TOBS-161): a session that stated its Service must have stated the Version's, and one
    /// that did not matches only when no other Service of the project has a version with that string.</summary>
    public static async Task<ReplaySessionFilter?> FilterForAsync(
        ReadScope scope, Guid projectId, IScopeCatalog catalog, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(catalog);
        if (scope.Environment is null && scope.Version is null)
            return null;
        if (scope.Version is not { } version)
            return new ReplaySessionFilter(scope.Environment?.Name);
        var service = await catalog.FindServiceNameAsync(projectId, version.ServiceId, ct);
        var services = await catalog.CountServicesWithVersionAsync(projectId, version.VersionString, ct);
        return new ReplaySessionFilter(scope.Environment?.Name, version.VersionString, service, UnstampedServiceMatches: services <= 1);
    }

    /// <summary>One session's metadata plus its correlated server errors, or null when no metadata exists.</summary>
    public static async Task<SessionDetailView?> DetailAsync(
        Guid projectId, string sessionId,
        IReplaySessionStore sessions, IObservabilityStore store, IIssueStore issues, CancellationToken ct)
    {
        var session = await sessions.FindAsync(projectId, sessionId, ct);
        if (session is null)
            return null;

        var occurrences = await store.GetOccurrencesBySessionAsync(projectId, sessionId, MaxServerErrors, ct);
        var byFingerprint = new Dictionary<string, Issue?>(StringComparer.Ordinal);
        var errors = new List<SessionServerError>(occurrences.Count);
        foreach (var occ in occurrences.OrderBy(o => o.AtUnixNano))
        {
            Issue? issue = null;
            if (occ.Fingerprint is { } fp)
            {
                if (!byFingerprint.TryGetValue(fp, out issue))
                {
                    issue = await issues.GetByFingerprintAsync(projectId, fp, ct);
                    byFingerprint[fp] = issue;
                }
            }
            errors.Add(new SessionServerError(
                occ.AtUnixNano, occ.Source, issue?.Id, issue is null ? null : issue.ErrorType ?? issue.Title,
                occ.TraceId, occ.SpanId, issue?.ShortId));
        }

        return new SessionDetailView(
            session.SessionId, session.StartedAtUtc, session.LastEventAtUtc, session.EventCount, session.ChunkCount,
            session.PayloadBytes, session.StartUrl, session.UserAgent, session.Attributes, errors);
    }
}
