using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>The Overview's derived reads (TOBS-32): top issue per operation and the Releases rail. Mapped from
/// Program.cs onto the authorized /api group, so admission is already enforced; each read adds its capability.</summary>
public static class OverviewEndpoints
{
    public static RouteGroupBuilder MapOverviewEndpoints(this RouteGroupBuilder api)
    {
        // The issue each operation hits most in the window, from the error spans' fingerprints, narrowed by the filter
        // bar's environment and version (TOBS-141). ViewErrors.
        api.MapGet("/projects/{projectId:guid}/operations/issues", async (
                Guid projectId, long start, long end, Guid? service, Guid? environment, Guid? version,
                HttpContext http, IAllowedIdentityStore allow, IObservabilityStore store, IIssueStore issues,
                IScopeCatalog catalog, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
                if (denied is not null)
                    return denied;
                var check = ReadQuery.Check().Window(start, end);
                var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
                if (check.Problem is { } invalid)
                    return invalid;
                var rows = await OverviewReads.TopIssuePerOperationAsync(
                    new SpanQuery(projectId, new TimeWindow(start, end), service, scope.EnvironmentId, scope.VersionId),
                    store, issues, ct);
                return Results.Ok(rows);
            })
            .WithName("OperationTopIssues")
            .Produces<IReadOnlyList<OperationTopIssue>>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status403Forbidden);

        // Recent releases with deploy time (version first seen), issue deltas and the error rate in `hours` either
        // side of the deploy, from the span rollup. ViewErrors.
        api.MapGet("/projects/{projectId:guid}/releases", async (
                Guid projectId, int? limit, int? hours,
                HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, IObservabilityStore store, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
                if (denied is not null)
                    return denied;
                if (ReadQuery.Check().Positive("limit", limit).Positive("hours", hours).Problem is { } invalid)
                    return invalid;
                await using var s = docs.QuerySession();
                var versions = await s.Query<ServiceVersion>().Where(v => v.ProjectId == projectId).ToListAsync(ct);
                var services = await s.Query<Service>().Where(v => v.ProjectId == projectId).ToListAsync(ct);
                var projectIssues = await s.Query<Issue>().Where(i => i.ProjectId == projectId).ToListAsync(ct);
                var rail = await OverviewReads.ReleasesAsync(
                    projectId, versions, services, projectIssues, store, DateTimeOffset.UtcNow,
                    TimeSpan.FromHours(Math.Clamp(hours ?? 6, 1, 168)), limit ?? 5, ct);
                return Results.Ok(rail);
            })
            .WithName("ListReleases")
            .RefusesReadScope()
            .Produces<IReadOnlyList<ReleaseView>>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status403Forbidden);

        return api;
    }
}
