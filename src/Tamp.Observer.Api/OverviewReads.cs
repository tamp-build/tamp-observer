using System.Linq.Expressions;
using Marten;
using Marten.Linq.MatchesSql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api;

/// <summary>The issue hit most often on an operation over the window (TOBS-32), resolved to its Issue for the
/// Overview operations table. Count is the operation's error occurrences carrying that issue's fingerprint.
/// IssueShortId is the Issue's per-project number (TOBS-65), null until it has one, so the cell links by it (TOBS-98).</summary>
public sealed record OperationTopIssue(
    string Operation, Guid IssueId, string Title, string? ErrorType, IssueStatus Status, long Count,
    long? IssueShortId = null);

/// <summary>Span volume and failures over one side of a release (TOBS-32). Rate is errors / requests, or null when
/// there were no requests in the window, so "no traffic" is never shown as "0% errors".</summary>
public sealed record ReleaseWindow(long StartUnixNano, long EndUnixNano, long Requests, long Errors, double? Rate);

/// <summary>
/// One release on the Overview Releases rail (TOBS-32): a discovered Service version, its deploy time (when the
/// version was first seen at the collector, ADR 0008; we do not take deploy events), the issues it introduced,
/// brought back and closed, and the span error rate in equal windows either side of the deploy.
/// <see cref="After"/> is clipped at now, so a fresh release reports what it has so far. Both windows are half-open
/// and lie on the rollup grid (TOBS-143): the deploy minute opens After, and After runs to the end of the current
/// minute, so every tier counts the same spans on each side.
/// </summary>
public sealed record ReleaseView(
    Guid VersionId,
    Guid ServiceId,
    string ServiceName,
    string Version,
    long Sequence,
    DateTimeOffset DeployedAtUtc,
    int NewIssues,
    int RegressedIssues,
    int ResolvedIssues,
    ReleaseWindow? Before,
    ReleaseWindow? After);

/// <summary>Builds the Overview's derived reads (TOBS-32) from the store and the project's catalog. Pure apart from
/// the store calls, so the rules are unit-testable with a fake store.</summary>
public static class OverviewReads
{
    private const long NanosPerTick = 100;

    /// <summary>Join each operation's top fingerprint to its Issue. Operations whose fingerprint has no Issue (it
    /// was pruned, or projected into another project) are dropped rather than shown with a dangling link.</summary>
    public static async Task<IReadOnlyList<OperationTopIssue>> TopIssuePerOperationAsync(
        SpanQuery query, IObservabilityStore store, IIssueStore issues, CancellationToken ct = default)
    {
        var top = await store.GetOperationIssuesAsync(query, ct);
        if (top.Count == 0)
            return [];
        var fingerprints = top.Select(t => t.Fingerprint).Distinct(StringComparer.Ordinal).ToList();
        var found = await issues.QueryAsync(
            new IssueFilter(query.ProjectId, Fingerprints: fingerprints, Limit: fingerprints.Count), ct);
        var byFp = found.GroupBy(i => i.Fingerprint, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return top
            .Where(t => byFp.ContainsKey(t.Fingerprint))
            .Select(t =>
            {
                var issue = byFp[t.Fingerprint];
                return new OperationTopIssue(t.Operation, issue.Id, issue.Title, issue.ErrorType, issue.Status, t.Count, issue.ShortId);
            })
            .ToList();
    }

    /// <summary>The most releases the rail serves; a larger limit is served at this.</summary>
    public const int MaxReleases = 50;

    /// <summary>
    /// The Releases rail read from the catalog (TOBS-176): only what the rail shows comes back. The newest
    /// <paramref name="limit"/> real versions are picked in the database, then only their Services and only the
    /// Issues one of them counts (first seen in, resolved in or regressed in one of those versions, on its Service),
    /// rather than every version, Service and Issue of the project. The rail is then built by
    /// <see cref="ReleasesAsync"/> from those, so it is the one the whole catalog would give.
    /// <para>The filter bar narrows it (TOBS-161): a Version to that one release, and an Environment to the error rates
    /// in it either side of each deploy. The rates are not narrowed to the Version: the rate before a deploy is the
    /// previous versions' by design.</para>
    /// </summary>
    public static async Task<IReadOnlyList<ReleaseView>> LoadReleasesAsync(
        Guid projectId, IQuerySession session, IObservabilityStore store, DateTimeOffset now, TimeSpan window, int limit,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        // A version written before IsSynthetic existed has no such field and reads back as false: it is real.
        var query = session.Query<ServiceVersion>()
            .Where(v => v.ProjectId == projectId && v.MatchesSql("coalesce((d.data ->> 'IsSynthetic')::boolean, false) = false"));
        if (versionId is Guid only)
            query = query.Where(v => v.Id == only);
        var versions = await query
            .OrderByDescending(v => v.FirstSeenAtUtc)
            .ThenByDescending(v => v.Sequence)
            .Take(Math.Clamp(limit, 1, MaxReleases))
            .ToListAsync(ct);
        if (versions.Count == 0)
            return [];

        var serviceIds = versions.Select(v => v.ServiceId).Distinct().ToArray();
        var services = await session.Query<Service>()
            .Where(x => x.ProjectId == projectId && serviceIds.Contains(x.Id))
            .ToListAsync(ct);
        var issues = await session.Query<Issue>()
            .Where(i => i.ProjectId == projectId)
            .Where(PredicateComposition.AnyOf(versions.Select(CountedIn)))
            .ToListAsync(ct);
        return await ReleasesAsync(projectId, versions, services, issues, store, now, window, limit, environmentId, ct);
    }

    // The Issues a release can count (ReleasesAsync): on its Service, and first seen in it, resolved in it, or regressed
    // with it among the affected versions (RegressedIn picks one of those). A superset of each count, never short of one.
    // Each call captures its own locals so the expression carries constants.
    private static Expression<Func<Issue, bool>> CountedIn(ServiceVersion v)
    {
        var svc = v.ServiceId;
        var seq = v.Sequence;
        long? resolvedIn = v.Sequence;
        return i => i.ServiceId == svc
            && (i.FirstSeenVersionSequence == seq
                || (i.Status == IssueStatus.Resolved && i.ResolvedInVersionSequence == resolvedIn)
                || (i.Status == IssueStatus.Regressed && i.AffectedVersionSequences.Contains(seq)));
    }

    /// <summary>
    /// The newest <paramref name="limit"/> real (non-synthetic) versions across the project's services, newest
    /// deploy first, each with its issue deltas and before/after error rate over <paramref name="window"/>, in
    /// <paramref name="environmentId"/> only when given (TOBS-161).
    /// </summary>
    public static async Task<IReadOnlyList<ReleaseView>> ReleasesAsync(
        Guid projectId,
        IReadOnlyList<ServiceVersion> versions,
        IReadOnlyList<Service> services,
        IReadOnlyList<Issue> issues,
        IObservabilityStore store,
        DateTimeOffset now,
        TimeSpan window,
        int limit = 5,
        Guid? environmentId = null,
        CancellationToken ct = default)
    {
        var names = services.ToDictionary(s => s.Id, s => s.ServiceName);
        var recent = versions
            .Where(v => v.ProjectId == projectId && !v.IsSynthetic)
            .OrderByDescending(v => v.FirstSeenAtUtc)
            .ThenByDescending(v => v.Sequence)
            .Take(Math.Clamp(limit, 1, MaxReleases))
            .ToList();

        var result = new List<ReleaseView>(recent.Count);
        foreach (var v in recent)
        {
            var (before, after) = await RatesAroundAsync(
                store, projectId, v.ServiceId, ToNanos(v.FirstSeenAtUtc), ToNanos(now), window, environmentId, ct);

            var onService = issues.Where(i => i.ServiceId == v.ServiceId).ToList();
            result.Add(new ReleaseView(
                v.Id,
                v.ServiceId,
                names.GetValueOrDefault(v.ServiceId, "unknown service"),
                v.VersionString,
                v.Sequence,
                v.FirstSeenAtUtc,
                onService.Count(i => i.FirstSeenVersionSequence == v.Sequence),
                onService.Count(i => RegressedIn(i) == v.Sequence),
                onService.Count(i => i.Status == IssueStatus.Resolved && i.ResolvedInVersionSequence == v.Sequence),
                before,
                after));
        }
        return result;
    }

    /// <summary>The version an issue regressed in: the first affected version after the one it was resolved in.
    /// Null unless the issue is currently regressed with a recorded later version.</summary>
    public static long? RegressedIn(Issue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        if (issue.Status != IssueStatus.Regressed || issue.ResolvedInVersionSequence is not { } resolved)
            return null;
        var later = issue.AffectedVersionSequences.Where(s => s > resolved).ToList();
        return later.Count > 0 ? later.Min() : null;
    }

    /// <summary>
    /// The span error rate in the windows either side of a deploy (TOBS-32), each half-open and on the rollup grid
    /// (TOBS-143). The rate is read from the rollup on the Postgres and ClickHouse tiers, which holds whole minutes, so
    /// a boundary inside a minute would put that minute wholly on one side there while a tier scanning raw spans split
    /// it, and the two disagreed. On the grid every tier counts the same spans: Before is
    /// <c>[deploy minute - window, deploy minute)</c> and After is <c>[deploy minute, min(deploy minute + window, end
    /// of the current minute))</c>, so the deploy minute counts as After, and After includes the minute in progress.
    /// After is null when the deploy is not yet in the past.
    /// </summary>
    internal static async Task<(ReleaseWindow? Before, ReleaseWindow? After)> RatesAroundAsync(
        IObservabilityStore store, Guid projectId, Guid serviceId, long deployNanos, long nowNanos, TimeSpan window,
        Guid? environmentId = null, CancellationToken ct = default)
    {
        var deploy = RollupGrid.Floor(deployNanos);
        var span = RollupGrid.Ceiling(window.Ticks * NanosPerTick);
        var before = await RateAsync(store, projectId, serviceId, environmentId, deploy - span, deploy, ct);
        var after = deployNanos < nowNanos
            ? await RateAsync(store, projectId, serviceId, environmentId, deploy, Math.Min(deploy + span, RollupGrid.Ceiling(nowNanos)), ct)
            : null;
        return (before, after);
    }

    private static async Task<ReleaseWindow?> RateAsync(
        IObservabilityStore store, Guid projectId, Guid serviceId, Guid? environmentId, long start, long end, CancellationToken ct)
    {
        if (end <= start)
            return null;
        var buckets = await store.GetSpanSeriesAsync(
            new SpanQuery(projectId, new TimeWindow(start, end), serviceId, environmentId), 1, ct);
        var requests = buckets.Sum(b => b.Count);
        var errors = buckets.Sum(b => b.ErrorCount);
        return new ReleaseWindow(start, end, requests, errors, requests > 0 ? (double)errors / requests : null);
    }

    private static long ToNanos(DateTimeOffset t) => (t.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * NanosPerTick;
}
