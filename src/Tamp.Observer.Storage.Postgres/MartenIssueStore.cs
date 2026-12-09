using System.Linq.Expressions;
using Marten;
using Marten.Linq.MatchesSql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Marten implementation of the Issue read/write surface (ADR 0015). Issues are Postgres-canonical.
///
/// The Issue document carries optimistic concurrency (TOBS-73, see <see cref="ObserverStoreConfiguration"/>): the
/// evaluator rewrites the whole Issue on every admit pass that touches it, so a status change is a
/// load-apply-save that retries from a fresh load when the evaluator (or another person) saved in between. Neither
/// side can overwrite the other: the status change keeps the evaluator's counts, and the evaluator's next pass
/// re-projects on top of the status.
/// </summary>
public sealed class MartenIssueStore(IDocumentStore store) : IIssueStore
{
    // A conflict means another writer saved between our load and our save; each round at least one contender wins.
    // The evaluator writes a hot Issue at most once per admitted event, so this covers far more contention than a
    // single status change meets.
    private const int MaxAttempts = 12;

    private readonly IDocumentStore _store = store;

    public async Task<IReadOnlyList<Issue>> ListAsync(
        Guid projectId, IssueStatus? status = null, Guid? serviceId = null, int limit = 100, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        var q = s.Query<Issue>().Where(i => i.ProjectId == projectId);
        if (status is { } st)
            q = q.Where(i => i.Status == st);
        if (serviceId is { } svc)
            q = q.Where(i => i.ServiceId == svc);
        return await q.OrderByDescending(i => i.LastSeenAtUtc).Take(limit <= 0 ? 100 : limit).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Issue>> QueryAsync(IssueFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.MatchesNothing)
            return [];

        await using var s = _store.QuerySession();
        var q = await ConstrainedAsync(s, filter, ct);
        if (filter.Statuses is { Count: > 0 } statuses)
        {
            var st = statuses.Distinct().ToArray();
            q = q.Where(i => st.Contains(i.Status));
        }

        var limit = filter.Limit <= 0 ? 100 : filter.Limit;
        var ordered = filter.Sort switch
        {
            IssueSort.FirstSeen => q.OrderByDescending(i => i.FirstSeenAtUtc),
            IssueSort.Events => q.OrderByDescending(i => i.Count).ThenByDescending(i => i.LastSeenAtUtc),
            _ => q.OrderByDescending(i => i.LastSeenAtUtc),
        };
        return await ordered.Take(limit).ToListAsync(ct);
    }

    // Every constraint of the filter except its statuses, sort and limit: shared by the list and the counts, so a
    // scoped count always counts exactly the Issues the scoped list would show.
    private static async Task<IQueryable<Issue>> ConstrainedAsync(IQuerySession s, IssueFilter filter, CancellationToken ct)
    {
        var projectId = filter.ProjectId;
        var q = s.Query<Issue>().Where(i => i.ProjectId == projectId);
        if (filter.ServiceIds is { Count: > 0 } serviceIds)
        {
            var ids = serviceIds.Distinct().ToArray();
            q = q.Where(i => ids.Contains(i.ServiceId));
        }
        if (filter.Fingerprints is { Count: > 0 } fingerprints)
        {
            var fps = fingerprints.Distinct(StringComparer.Ordinal).ToArray();
            q = q.Where(i => fps.Contains(i.Fingerprint));
        }
        if (filter.ShortIds is { Count: > 0 } shortIds)
        {
            var nums = shortIds.Distinct().Select(n => (long?)n).ToArray();
            q = q.Where(i => nums.Contains(i.ShortId));
        }
        if (filter.Versions is { Count: > 0 } versions)
            q = q.Where(AnyOf(versions.Distinct().Select(VersionMatch)));
        if (filter.AffectedBy is { } affectedBy)
            q = q.Where(VersionMatch(affectedBy));
        if (filter.Areas is { } areas)
            q = q.Where(await AreaMatchAsync(s, projectId, areas, ct));
        foreach (var term in filter.Text ?? [])
        {
            if (!string.IsNullOrWhiteSpace(term))
                q = q.Where(TextMatch(term.Trim().ToLowerInvariant()));
        }
        return q;
    }

    // An issue is affected by a version when it is on that version's Service and lists its sequence (ADR 0008:
    // sequences are per-Service). Each call captures its own locals so the expression carries constants.
    private static Expression<Func<Issue, bool>> VersionMatch(IssueVersionRef v)
    {
        var svc = v.ServiceId;
        var seq = v.Sequence;
        return i => i.ServiceId == svc && i.AffectedVersionSequences.Contains(seq);
    }

    // area: (TOBS-72). The tags live on the triage documents, apart from the Issue (see IssueTriage): an issue matches
    // when it is tagged with a wanted Area, or, having no tag at all, sits on a Service in a wanted namespace. A tag
    // whose Area has left the vocabulary does not count as a tag, the same rule the triage view applies when it drops
    // such ids.
    //
    // The triage documents stay in the database (TOBS-124): each test is an EXISTS over the Issue's own triage row
    // inside the Issue query, served by the GIN index on AreaIds (see ObserverStoreConfiguration). Only the Area
    // vocabulary is read up front, a small human-managed list, so the tests can name the live Areas.
    private static async Task<Expression<Func<Issue, bool>>> AreaMatchAsync(
        IQuerySession s, Guid projectId, IssueAreaFilter areas, CancellationToken ct)
    {
        var known = await s.Query<Area>().Where(a => a.ProjectId == projectId).Select(a => a.Id).ToListAsync(ct);
        var options = s.DocumentStore.Options;
        var serializer = options.Serializer();
        // One single-element JSON array per Area, each a containment probe for the AreaIds array.
        string[] Probes(IEnumerable<Guid> ids) => ids.Distinct().Select(id => serializer.ToCleanJson(new[] { id })).ToArray();

        // Each is the whole parameter list of its fragment: the array binds as one text[] parameter.
        object[] wanted = [Probes(known.Intersect(areas.AreaIds))];
        object[] live = [Probes(known)];
        var triage = options.FindOrResolveDocumentType(typeof(IssueTriage)).TableName.QualifiedName;
        var taggedWith = $"EXISTS (SELECT 1 FROM {triage} t WHERE t.id = d.id AND (t.data -> 'AreaIds') @> ANY(^::jsonb[]))";

        var namespaced = areas.NamespaceServiceIds.Distinct().ToArray();
        if (namespaced.Length == 0)
            return i => i.MatchesSql('^', taggedWith, wanted);
        return i => i.MatchesSql('^', taggedWith, wanted)
            || (namespaced.Contains(i.ServiceId) && !i.MatchesSql('^', taggedWith, live));
    }

    // Free text: a case-insensitive substring of the title or error type, or a fingerprint prefix. The term is literal
    // (TOBS-124): Marten escapes '\', '%' and '_' in the LIKE pattern it builds, so they match only themselves.
    private static Expression<Func<Issue, bool>> TextMatch(string term) =>
        i => i.Title.ToLower().Contains(term)
            || (i.ErrorType != null && i.ErrorType.ToLower().Contains(term))
            || i.Fingerprint.StartsWith(term);

    // OR a set of predicates over one shared parameter, so Marten sees a single boolean expression.
    private static Expression<Func<Issue, bool>> AnyOf(IEnumerable<Expression<Func<Issue, bool>>> predicates)
    {
        var parameter = Expression.Parameter(typeof(Issue), "i");
        Expression? body = null;
        foreach (var p in predicates)
        {
            var rebound = new Rebind(p.Parameters[0], parameter).Visit(p.Body);
            body = body is null ? rebound : Expression.OrElse(body, rebound);
        }
        return Expression.Lambda<Func<Issue, bool>>(body ?? Expression.Constant(false), parameter);
    }

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }

    public async Task<Issue?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        return await s.Query<Issue>().FirstOrDefaultAsync(i => i.ProjectId == projectId && i.Id == issueId, ct);
    }

    public async Task<Issue?> GetByShortIdAsync(Guid projectId, long shortId, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        long? n = shortId;
        return await s.Query<Issue>().FirstOrDefaultAsync(i => i.ProjectId == projectId && i.ShortId == n, ct);
    }

    public async Task<Issue?> GetByFingerprintAsync(Guid projectId, string fingerprint, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        return await s.Query<Issue>()
            .FirstOrDefaultAsync(i => i.ProjectId == projectId && i.Fingerprint == fingerprint, ct);
    }

    public async Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(Guid projectId, CancellationToken ct = default)
    {
        // One COUNT per status, executed by Postgres: no Issue rows are loaded.
        await using var s = _store.QuerySession();
        var counts = new Dictionary<IssueStatus, int>();
        foreach (var status in Enum.GetValues<IssueStatus>())
            counts[status] = await s.Query<Issue>().CountAsync(i => i.ProjectId == projectId && i.Status == status, ct);
        return counts;
    }

    public async Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(IssueFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var counts = Enum.GetValues<IssueStatus>().ToDictionary(st => st, _ => 0);
        if ((filter with { Statuses = null }).MatchesNothing)
            return counts;
        // One COUNT per status over the constrained query, executed by Postgres, as the unscoped counts are.
        await using var s = _store.QuerySession();
        foreach (var status in Enum.GetValues<IssueStatus>())
        {
            var st = status;
            counts[status] = await (await ConstrainedAsync(s, filter, ct)).CountAsync(i => i.Status == st, ct);
        }
        return counts;
    }

    public Task<bool> SetStatusAsync(
        Guid projectId, Guid issueId, IssueStatus status, long? resolvedInVersionSequence = null, CancellationToken ct = default) =>
        WriteConflictRetry.RunAsync(async token =>
        {
            await using var s = _store.LightweightSession();
            var issue = await s.Query<Issue>().FirstOrDefaultAsync(i => i.ProjectId == projectId && i.Id == issueId, token);
            if (issue is null)
                return false;

            issue.ApplyStatus(status, resolvedInVersionSequence);

            // Update, not Store: saved only on top of the version just loaded, so a concurrent ingest pass makes this
            // attempt fail and go round again on the newer Issue rather than one of the two being lost.
            s.Update(issue);
            await s.SaveChangesAsync(token);
            return true;
        }, MartenWriteConflicts.IsWriteConflict, MaxAttempts, ct);
}
