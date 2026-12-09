using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Removes Areas whose project does not exist (TOBS-153). Before TOBS-146 the API created an Area under any project
/// id it was given, so a mistyped or stale id left vocabulary rows behind that no project owns and no read can reach.
/// The API now refuses that, and projects are never removed, so no new orphan can appear: this only clears the old
/// ones. Run by every retention pass (<see cref="RetentionRunner"/>); idempotent, so a pass with nothing to clear
/// deletes nothing. Issue triage only ever references an Area of the Issue's own (existing) project, so no tag points
/// at an orphan.
/// </summary>
public static class OrphanAreas
{
    /// <summary>Delete every Area whose project does not exist, returning how many were removed.</summary>
    public static async Task<int> RemoveAsync(IDocumentStore store, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        await using var session = store.LightweightSession();
        // Both are small: the human-managed Area vocabulary and the projects. Areas are read first: an Area is only
        // created under a project that already exists, so every project an Area read here can belong to is in the
        // project read that follows, and an Area created meanwhile for a brand-new project is never taken for an orphan.
        var areas = await session.Query<Area>().ToListAsync(ct);
        var projects = (await session.Query<Project>().Select(p => p.Id).ToListAsync(ct)).ToHashSet();
        var orphans = areas.Where(a => !projects.Contains(a.ProjectId)).ToList();
        if (orphans.Count == 0)
            return 0;
        foreach (var orphan in orphans)
            session.Delete(orphan);
        await session.SaveChangesAsync(ct);
        return orphans.Count;
    }
}
