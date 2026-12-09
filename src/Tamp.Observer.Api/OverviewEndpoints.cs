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
        // side of the deploy, from the span rollup. Reads only the versions, Services and Issues the rail shows
        // (TOBS-176). The filter bar's version narrows the rail to that release and its environment narrows the error
        // rates (TOBS-161). ViewErrors.
        api.MapGet("/projects/{projectId:guid}/releases", async (
                Guid projectId, int? limit, int? hours, Guid? environment, Guid? version,
                HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, IObservabilityStore store,
                IScopeCatalog catalog, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
                if (denied is not null)
                    return denied;
                var check = ReadQuery.Check().Positive("limit", limit).Positive("hours", hours);
                var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
                if (check.Problem is { } invalid)
                    return invalid;
                await using var s = docs.QuerySession();
                var rail = await OverviewReads.LoadReleasesAsync(
                    projectId, s, store, DateTimeOffset.UtcNow, TimeSpan.FromHours(Math.Clamp(hours ?? 6, 1, 168)), limit ?? 5,
                    scope.EnvironmentId, scope.VersionId, ct);
                return Results.Ok(rail);
            })
            .WithName("ListReleases")
            .Produces<IReadOnlyList<ReleaseView>>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status403Forbidden);

        return api;
    }
}
