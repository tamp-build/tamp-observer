using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Marten implementation of the replay capture flags (ADR 0011 section 2, TOBS-230): one small document per
/// (Project, SessionId), found through the unique (SessionId, ProjectId) index and listed per project. Writes are plain
/// upserts by document id; a new flag takes <see cref="ReplayCaptureTrigger.IdFor"/>, so two concurrent requests for
/// one session write the same document rather than racing on the unique index.
/// </summary>
public sealed class MartenReplayCaptureTriggerStore(IDocumentStore store) : IReplayCaptureTriggerStore
{
    public async Task<ReplayCaptureTrigger?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default)
    {
        await using var s = store.QuerySession();
        return await s.Query<ReplayCaptureTrigger>()
            .Where(t => t.SessionId == sessionId && t.ProjectId == projectId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<ReplayCaptureTrigger>> ListAsync(Guid projectId, int limit, CancellationToken ct = default)
    {
        var take = Math.Clamp(limit, 1, IReplayCaptureTriggerStore.MaxListLimit);
        await using var s = store.QuerySession();
        return await s.Query<ReplayCaptureTrigger>()
            .Where(t => t.ProjectId == projectId)
            .OrderByDescending(t => t.TriggeredAtUtc)
            .Take(take)
            .ToListAsync(ct);
    }

    public async Task SaveAsync(ReplayCaptureTrigger trigger, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        await using var s = store.LightweightSession();
        s.Store(trigger);
        await s.SaveChangesAsync(ct);
    }
}
