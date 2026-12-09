using Marten;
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

    public async Task<Issue?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        return await s.Query<Issue>().FirstOrDefaultAsync(i => i.ProjectId == projectId && i.Id == issueId, ct);
    }

    public async Task<Issue?> GetByFingerprintAsync(Guid projectId, string fingerprint, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        return await s.Query<Issue>()
            .FirstOrDefaultAsync(i => i.ProjectId == projectId && i.Fingerprint == fingerprint, ct);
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
