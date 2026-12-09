using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

/// <summary>
/// The two reads the source-map upload needs (ADR 0017, ADR 0019): the release being uploaded to, and the key of
/// the project in the route, which a machine identity's upload scope is written in. A seam so the upload's
/// authorization is testable without a database.
/// </summary>
public interface ISymbolUploadTargets
{
    /// <summary>The project's key, or null when no such project exists.</summary>
    Task<string?> FindProjectKeyAsync(Guid projectId, CancellationToken ct = default);

    /// <summary>The release, or null when no such version exists.</summary>
    Task<ServiceVersion?> FindVersionAsync(Guid versionId, CancellationToken ct = default);
}

/// <summary>The Marten-backed upload targets (the Postgres floor).</summary>
public sealed class MartenSymbolUploadTargets(IDocumentStore docs) : ISymbolUploadTargets
{
    public async Task<string?> FindProjectKeyAsync(Guid projectId, CancellationToken ct = default)
    {
        await using var session = docs.QuerySession();
        return (await session.LoadAsync<Project>(projectId, ct))?.Key;
    }

    public async Task<ServiceVersion?> FindVersionAsync(Guid versionId, CancellationToken ct = default)
    {
        await using var session = docs.QuerySession();
        return await session.LoadAsync<ServiceVersion>(versionId, ct);
    }
}
