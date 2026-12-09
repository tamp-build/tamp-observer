using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Marten;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing.Template;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

/// <summary>Whether a project exists (TOBS-146). A seam so the project-scope check runs without a database in the
/// fast lane.</summary>
public interface IProjectDirectory
{
    Task<bool> ExistsAsync(Guid projectId, CancellationToken ct = default);
}

/// <summary>
/// The Marten-backed project directory (the Postgres floor). Projects are created by ingestion and never removed,
/// so a project seen once is remembered for the life of the process: the check costs one read per project, not one
/// per request. An unknown id is never remembered, so a project created after a miss is found on the next request.
/// </summary>
public sealed class MartenProjectDirectory(IDocumentStore docs) : IProjectDirectory
{
    private readonly ConcurrentDictionary<Guid, byte> _known = new();

    public async Task<bool> ExistsAsync(Guid projectId, CancellationToken ct = default)
    {
        if (_known.ContainsKey(projectId))
            return true;
        await using var session = docs.QuerySession();
        if (!await session.Query<Project>().AnyAsync(p => p.Id == projectId, ct))
            return false;
        _known.TryAdd(projectId, 0);
        return true;
    }
}

/// <summary>
/// Project-scoped routes answer 404 for a project that does not exist (TOBS-146), rather than an empty list, an empty
/// trace or a zero count that reads as a real, quiet project. Applied once to the /api group: every route whose
/// pattern carries <c>{projectId}</c> checks it before its handler runs. Admission has already run by then, so an
/// anonymous or unadmitted caller learns nothing about which projects exist.
///
/// The source-map upload is the exception: it admits CI machine identities, which must get a 403 (not a 404) for a
/// project outside their scope so they cannot probe for projects (ADR 0019); that handler answers for itself.
/// </summary>
public static class ProjectScope
{
    /// <summary>The route parameter that names the project.</summary>
    public const string RouteParameter = "projectId";

    /// <summary>The problem title an unknown project answers with.</summary>
    public const string NotFoundTitle = "project not found";

    public static RouteGroupBuilder RequireKnownProject(this RouteGroupBuilder group)
    {
        ((IEndpointConventionBuilder)group).Add(builder =>
        {
            if (builder is not RouteEndpointBuilder route || route.RoutePattern.GetParameter(RouteParameter) is null)
                return;
            builder.Metadata.Add(new ProducesResponseTypeMetadata(
                StatusCodes.Status404NotFound, typeof(ProblemDetails), ["application/problem+json"]));
            builder.FilterFactories.Add((_, next) => async invocation =>
                await IsUnknownAsync(invocation.HttpContext) ? NotFound() : await next(invocation));
        });
        return group;
    }

    /// <summary>The 404 an unknown project answers with.</summary>
    public static IResult NotFound() =>
        Results.Problem(statusCode: StatusCodes.Status404NotFound, title: NotFoundTitle);

    private static async Task<bool> IsUnknownAsync(HttpContext http)
    {
        if (SymbolUploadClientEndpoints.AdmitsSymbolUploadClients(http.GetEndpoint()))
            return false;
        // The route constraint ({projectId:guid}) has already refused anything that is not a GUID.
        if (http.Request.RouteValues[RouteParameter] is not string raw || !Guid.TryParse(raw, out var projectId))
            return false;
        var directory = http.RequestServices.GetRequiredService<IProjectDirectory>();
        return !await directory.ExistsAsync(projectId, http.RequestAborted);
    }
}

/// <summary>
/// Paths under the API's own prefixes that no endpoint matches (TOBS-146). They answer a JSON 404 problem, the same
/// for every caller and every such path, instead of falling through to the SPA (index.html with a 200), an empty 404
/// or a 405 that only the SPA's GET fallback caused. A GET or HEAD is answered by a fallback endpoint per prefix
/// (Program.cs); any other method by <see cref="Middleware"/>. The router's own 405 and 415 for a path a real endpoint
/// owns still stand: only a path no real endpoint's template matches is turned into the 404.
/// </summary>
public static class UnmatchedPaths
{
    public static readonly string[] Prefixes = ["/api", "/ingest", "/openapi"];

    private static readonly ConditionalWeakTable<EndpointDataSource, TemplateMatcher[]> Templates = new();

    public static IResult NotFound() => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not Found");

    public static bool IsApiPath(PathString path) => Prefixes.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));

    public static async Task Middleware(HttpContext http, RequestDelegate next)
    {
        if (IsApiPath(http.Request.Path) && http.GetEndpoint() switch
            {
                null => true,
                // A 405 or 415 rejection is a plain endpoint, not a route; it is only right when a real route owns the path.
                RouteEndpoint => false,
                _ => !OwnedByARoute(http),
            })
        {
            await NotFound().ExecuteAsync(http);
            return;
        }
        await next(http);
    }

    /// <summary>
    /// The router's own refusals under an API prefix answer a problem body (TOBS-160): a method the matched route does
    /// not accept is a 405 and a content type it does not accept is a 415, and the router's rejection endpoints for
    /// both write the status with no body. Only those two refusals are given a body here; anything else passes
    /// through untouched, and paths outside the API prefixes (the SPA and its fallback) are never seen.
    /// </summary>
    public static async Task RejectionMiddleware(HttpContext http, RequestDelegate next)
    {
        if (!IsApiPath(http.Request.Path) || http.GetEndpoint() is null or RouteEndpoint)
        {
            await next(http);
            return;
        }
        await next(http);
        if (http.Response.HasStarted)
            return;
        var problem = http.Response.StatusCode switch
        {
            StatusCodes.Status405MethodNotAllowed => Results.Problem(
                statusCode: StatusCodes.Status405MethodNotAllowed,
                detail: http.Response.Headers.Allow.ToString() is { Length: > 0 } allow
                    ? $"{http.Request.Method} is not allowed here; this path accepts {allow}."
                    : $"{http.Request.Method} is not allowed here."),
            StatusCodes.Status415UnsupportedMediaType => Results.Problem(
                statusCode: StatusCodes.Status415UnsupportedMediaType,
                detail: string.IsNullOrEmpty(http.Request.ContentType)
                    ? "The request has no Content-Type; this endpoint accepts application/json."
                    : $"Content-Type '{http.Request.ContentType}' is not accepted here; this endpoint accepts application/json."),
            _ => null,
        };
        if (problem is not null)
            await problem.ExecuteAsync(http);
    }

    /// <summary>Whether a real endpoint (not a fallback) has a template matching the path, constraints aside.</summary>
    private static bool OwnedByARoute(HttpContext http)
    {
        var source = http.RequestServices.GetRequiredService<EndpointDataSource>();
        var matchers = Templates.GetValue(source, s => s.Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Order != int.MaxValue)
            .Select(e => new TemplateMatcher(new RouteTemplate(e.RoutePattern), new RouteValueDictionary()))
            .ToArray());
        return matchers.Any(m => m.TryMatch(http.Request.Path, new RouteValueDictionary()));
    }
}
