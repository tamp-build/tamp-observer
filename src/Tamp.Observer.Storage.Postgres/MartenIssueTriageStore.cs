using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Marten implementation of Issue triage and the Area vocabulary (TOBS-26, ADR 0007). The triage document carries
/// optimistic concurrency (see <see cref="ObserverStoreConfiguration"/>), and every mutation is a
/// load-apply-save that retries on a version conflict, so two people tagging the same Issue at once (or a bulk
/// loop racing a single edit) both land instead of one silently overwriting the other.
/// </summary>
public sealed class MartenIssueTriageStore(IDocumentStore store) : IIssueTriageStore
{
    // A conflict means someone else wrote between our load and our save. Each round at least one contender wins, so
    // N simultaneous writers to one Issue need at most N rounds; this budget covers far more contention than
    // human-paced edits (or a bulk loop racing a single edit) produce, and the jittered pause keeps the losers from
    // colliding again in lockstep.
    private const int MaxAttempts = 12;

    private readonly IDocumentStore _store = store;

    public async Task<IssueTriage?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        var triage = await s.LoadAsync<IssueTriage>(issueId, ct);
        return triage?.ProjectId == projectId ? triage : null;
    }

    public async Task<IReadOnlyList<IssueTriage>> ListAsync(Guid projectId, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        return await s.Query<IssueTriage>().Where(t => t.ProjectId == projectId).ToListAsync(ct);
    }

    public async Task<TriageResult> AssignAsync(
        Guid projectId, Guid issueId, string? assigneeEmail, string? actor, CancellationToken ct = default)
    {
        string? normalized = null;
        await using (var q = _store.QuerySession())
        {
            if (!await IssueExists(q, projectId, issueId, ct))
                return TriageResult.Of(TriageOutcome.IssueNotFound);
            if (assigneeEmail is not null)
            {
                normalized = AllowedIdentity.Normalize(assigneeEmail);
                var known = await q.Query<AllowedIdentity>().AnyAsync(x => x.Email == normalized, ct);
                if (!known)
                    return TriageResult.Of(TriageOutcome.UnknownAssignee);
            }
        }

        return await MutateAsync(projectId, issueId, actor, t =>
        {
            if (t.AssigneeEmail == normalized)
                return false;
            t.AssigneeEmail = normalized;
            return true;
        }, ct);
    }

    public async Task<TriageResult> AddAreaAsync(
        Guid projectId, Guid issueId, Guid areaId, string? actor, CancellationToken ct = default)
    {
        await using (var q = _store.QuerySession())
        {
            if (!await IssueExists(q, projectId, issueId, ct))
                return TriageResult.Of(TriageOutcome.IssueNotFound);
            var known = await q.Query<Area>().AnyAsync(a => a.ProjectId == projectId && a.Id == areaId, ct);
            if (!known)
                return TriageResult.Of(TriageOutcome.UnknownArea);
        }

        return await MutateAsync(projectId, issueId, actor, t =>
        {
            if (t.AreaIds.Contains(areaId))
                return false;
            t.AreaIds.Add(areaId);
            return true;
        }, ct);
    }

    public async Task<TriageResult> RemoveAreaAsync(
        Guid projectId, Guid issueId, Guid areaId, string? actor, CancellationToken ct = default)
    {
        await using (var q = _store.QuerySession())
        {
            if (!await IssueExists(q, projectId, issueId, ct))
                return TriageResult.Of(TriageOutcome.IssueNotFound);
        }

        return await MutateAsync(projectId, issueId, actor, t => t.AreaIds.Remove(areaId), ct);
    }

    public async Task<IReadOnlyList<Area>> ListAreasAsync(Guid projectId, CancellationToken ct = default)
    {
        await using var s = _store.QuerySession();
        return await s.Query<Area>().Where(a => a.ProjectId == projectId).OrderBy(a => a.Name).ToListAsync(ct);
    }

    public async Task<Area> EnsureAreaAsync(Guid projectId, string normalizedName, CancellationToken ct = default)
    {
        var existing = await FindAreaAsync(projectId, normalizedName, ct);
        if (existing is not null)
            return existing;

        var area = new Area { Id = Guid.NewGuid(), ProjectId = projectId, Name = normalizedName };
        try
        {
            await using var s = _store.LightweightSession();
            s.Insert(area);
            await s.SaveChangesAsync(ct);
            return area;
        }
        catch (Exception)
        {
            // Someone may have created the same name between our read and our insert, in which case the unique
            // (Project, Name) index refused ours and theirs is the answer. Anything else is a real failure.
            var raced = await FindAreaAsync(projectId, normalizedName, ct);
            if (raced is null)
                throw;
            return raced;
        }
    }

    private async Task<Area?> FindAreaAsync(Guid projectId, string name, CancellationToken ct)
    {
        await using var s = _store.QuerySession();
        return await s.Query<Area>().FirstOrDefaultAsync(a => a.ProjectId == projectId && a.Name == name, ct);
    }

    private static Task<bool> IssueExists(IQuerySession q, Guid projectId, Guid issueId, CancellationToken ct) =>
        q.Query<Issue>().AnyAsync(i => i.ProjectId == projectId && i.Id == issueId, ct);

    /// <summary>Load (or start) the Issue's triage document, apply the change, and save it under optimistic
    /// concurrency, reloading and reapplying on a conflict. <paramref name="apply"/> returns false when the
    /// document is already in the requested state, in which case nothing is written.</summary>
    private async Task<TriageResult> MutateAsync(
        Guid projectId, Guid issueId, string? actor, Func<IssueTriage, bool> apply, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var s = _store.LightweightSession();
            var existing = await s.LoadAsync<IssueTriage>(issueId, ct);
            var triage = existing ?? new IssueTriage { Id = issueId, ProjectId = projectId };
            if (!apply(triage))
                return new TriageResult(TriageOutcome.Ok, triage);

            triage.UpdatedAtUtc = DateTimeOffset.UtcNow;
            triage.UpdatedBy = actor is null ? null : AllowedIdentity.Normalize(actor);
            if (existing is null)
                s.Insert(triage);
            else
                s.Update(triage);

            try
            {
                await s.SaveChangesAsync(ct);
                return new TriageResult(TriageOutcome.Ok, triage);
            }
            catch (Exception ex) when (attempt < MaxAttempts && IsWriteConflict(ex))
            {
                // Someone else wrote first: pause briefly, then go round again on a fresh load. The jitter only
                // spreads retries apart; it is not security-sensitive.
                await Task.Delay(Random.Shared.Next(1, 5 * attempt + 2), ct);
            }
        }
    }

    // Marten reports a lost optimistic-concurrency race as a concurrency exception, and a lost race to create the
    // document as an already-exists exception; either may arrive wrapped in an AggregateException.
    private static bool IsWriteConflict(Exception ex) => ex switch
    {
        AggregateException agg => agg.InnerExceptions.Count > 0 && agg.InnerExceptions.All(IsWriteConflict),
        _ => ex is JasperFx.ConcurrencyException or JasperFx.DocumentAlreadyExistsException,
    };
}
