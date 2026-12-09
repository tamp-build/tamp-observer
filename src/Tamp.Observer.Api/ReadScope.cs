using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

/// <summary>Looks up a project's discovered Environments and Versions by id (TOBS-141). A seam so the read endpoints
/// check the filter bar's scope without a database in the fast lane.</summary>
public interface IScopeCatalog
{
    /// <summary>The project's Environment with this id, or null when the project has none by that id.</summary>
    Task<DeploymentEnvironment?> FindEnvironmentAsync(Guid projectId, Guid environmentId, CancellationToken ct = default);

    /// <summary>The project's Service version with this id, or null when the project has none by that id.</summary>
    Task<ServiceVersion?> FindVersionAsync(Guid projectId, Guid versionId, CancellationToken ct = default);
}

/// <summary>The Marten-backed catalog (the Postgres floor, where discovery writes the entities).</summary>
public sealed class MartenScopeCatalog(IDocumentStore docs) : IScopeCatalog
{
    public async Task<DeploymentEnvironment?> FindEnvironmentAsync(Guid projectId, Guid environmentId, CancellationToken ct = default)
    {
        await using var s = docs.QuerySession();
        return await s.Query<DeploymentEnvironment>()
            .FirstOrDefaultAsync(e => e.ProjectId == projectId && e.Id == environmentId, ct);
    }

    public async Task<ServiceVersion?> FindVersionAsync(Guid projectId, Guid versionId, CancellationToken ct = default)
    {
        await using var s = docs.QuerySession();
        return await s.Query<ServiceVersion>()
            .FirstOrDefaultAsync(v => v.ProjectId == projectId && v.Id == versionId, ct);
    }
}

/// <summary>
/// The filter bar's Environment and Version for one read (TOBS-141), resolved against the project's catalog. The read
/// endpoints take them as the <c>environment</c> and <c>version</c> query parameters, by id (the ids
/// <c>GET /projects/{id}/environments</c> and <c>/versions</c> list). An id that is not one of this project's is a
/// 400 validation problem naming the parameter, with the rest of the query's problems (<see cref="ReadQuery"/>): the
/// project is real (an unknown project is already a 404, <see cref="ProjectScope"/>), but the value given for the
/// parameter cannot mean anything in it. Omitted, the read covers every Environment and Version.
/// </summary>
public sealed record ReadScope(DeploymentEnvironment? Environment, ServiceVersion? Version)
{
    /// <summary>The parameter names, as the endpoints bind and the validation problem keys them.</summary>
    public const string EnvironmentParameter = "environment";
    public const string VersionParameter = "version";

    /// <summary>Every Environment and Version: no scope.</summary>
    public static readonly ReadScope All = new(null, null);

    public Guid? EnvironmentId => Environment?.Id;
    public Guid? VersionId => Version?.Id;

    /// <summary>Resolve the given ids within the project, recording a problem on <paramref name="check"/> for each
    /// that is not the project's. The returned scope holds only the ids that resolved.</summary>
    public static async Task<ReadScope> ResolveAsync(
        IScopeCatalog catalog, Guid projectId, Guid? environment, Guid? version, ReadQuery check, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(check);
        DeploymentEnvironment? env = null;
        ServiceVersion? ver = null;
        if (environment is { } e)
        {
            env = await catalog.FindEnvironmentAsync(projectId, e, ct);
            if (env is null)
                check.Error(EnvironmentParameter, "environment is not an environment of this project");
        }
        if (version is { } v)
        {
            ver = await catalog.FindVersionAsync(projectId, v, ct);
            if (ver is null)
                check.Error(VersionParameter, "version is not a version of this project");
        }
        return env is null && ver is null ? All : new ReadScope(env, ver);
    }
}

/// <summary>
/// The reads that cannot be narrowed to an Environment or Version (TOBS-141): the ones served from the materialized
/// rollup, which is keyed by (project, service, bucket) and carries neither. Such a read refuses an
/// <c>environment</c> or <c>version</c> parameter with a 400 validation problem naming it, so a caller cannot take an
/// all-environments answer for a scoped one. Applied per endpoint; the parameters stay out of its contract.
/// </summary>
public static class UnscopedRead
{
    public static RouteHandlerBuilder RefusesReadScope(this RouteHandlerBuilder builder)
    {
        builder.AddEndpointFilter(async (invocation, next) =>
        {
            var query = invocation.HttpContext.Request.Query;
            var check = ReadQuery.Check();
            foreach (var name in new[] { ReadScope.EnvironmentParameter, ReadScope.VersionParameter })
            {
                if (query.ContainsKey(name))
                    check.Error(name, $"this read cannot be narrowed by {name}: it is served from the rollup, which has no {name} dimension");
            }
            return check.Problem ?? await next(invocation);
        });
        return builder.ProducesValidationProblem();
    }
}
