using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>Marten-backed symbol artifact store (ADR 0017): artifacts keyed by project/service/version/file;
/// saving the same key again replaces the stored artifact.</summary>
public sealed class MartenSymbolArtifactStore(IDocumentStore store) : ISymbolArtifactStore
{
    public async Task<SymbolArtifact?> FindAsync(Guid projectId, Guid serviceId, Guid versionId, string generatedFile, CancellationToken ct = default)
    {
        await using var session = store.QuerySession();
        return await session.Query<SymbolArtifact>()
            .SingleOrDefaultAsync(
                a => a.ProjectId == projectId && a.ServiceId == serviceId && a.VersionId == versionId && a.GeneratedFile == generatedFile,
                ct);
    }

    public async Task SaveAsync(SymbolArtifact artifact, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        if (artifact.Id == Guid.Empty)
        {
            // Re-uploading the map for the same release file replaces it (the unique index allows one), so
            // an upload without an id takes over the existing document's id.
            var existing = await FindAsync(artifact.ProjectId, artifact.ServiceId, artifact.VersionId, artifact.GeneratedFile, ct);
            artifact.Id = existing?.Id ?? Guid.NewGuid();
        }
        if (artifact.UploadedAtUtc == default)
            artifact.UploadedAtUtc = DateTimeOffset.UtcNow;

        if (artifact.Bytes == 0)
            artifact.Bytes = System.Text.Encoding.UTF8.GetByteCount(artifact.Content);

        await using var session = store.LightweightSession();
        session.Store(artifact);
        await session.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SymbolArtifactInfo>> ListAsync(Guid projectId, Guid? versionId = null, CancellationToken ct = default)
    {
        await using var session = store.QuerySession();
        var query = session.Query<SymbolArtifact>().Where(a => a.ProjectId == projectId);
        if (versionId is Guid v)
            query = query.Where(a => a.VersionId == v);
        // Project the listing columns only: a map can be megabytes and the page never needs it.
        var rows = await query
            .Select(a => new { a.Id, a.ServiceId, a.VersionId, a.GeneratedFile, a.Bytes, a.UploadedAtUtc, a.UploadedBy })
            .ToListAsync(ct);
        return rows
            .Select(a => new SymbolArtifactInfo(a.Id, a.ServiceId, a.VersionId, a.GeneratedFile, a.Bytes, a.UploadedAtUtc, a.UploadedBy))
            .OrderBy(a => a.GeneratedFile, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<bool> DeleteAsync(Guid projectId, Guid serviceId, Guid versionId, string generatedFile, CancellationToken ct = default)
    {
        var existing = await FindAsync(projectId, serviceId, versionId, generatedFile, ct);
        if (existing is null)
            return false;
        await using var session = store.LightweightSession();
        session.Delete<SymbolArtifact>(existing.Id);
        await session.SaveChangesAsync(ct);
        return true;
    }
}
