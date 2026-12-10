using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// Pins every route a caller reaches without a token (TOBS-233). ADR 0009 keeps ingestion to OTLP plus deliberate front
/// doors, and ADR 0026 counts each anonymous door as attack surface with an auth story of its own; until this test,
/// nothing failed when another anonymous route appeared. The set is read from the API's own endpoint data source, so a
/// route added with <c>AllowAnonymous()</c>, or mapped outside the authorized <c>/api</c> group with no authorization at
/// all, changes it and fails here.
/// </summary>
public sealed class AnonymousRoutesTests
{
    // "METHODS route" for each anonymous endpoint, methods in the order the endpoint declares them, "*" for any method.
    private static readonly string[] Expected =
    [
        // Liveness and the SPA's runtime OIDC settings: anonymous so a probe and a signed-out browser can read them.
        "GET /health",
        "GET /config.json",
        // The OpenAPI document the typed client generates from.
        "GET /openapi/{documentName}.json",

        // The front doors (ADR 0009 section 2, ADR 0010, ADR 0026), keyed by the X-Tamp-Project-Key header.
        "POST /ingest/replay",
        "GET /ingest/replay/policy",
        "POST /ingest/client",

        // The JSON 404/405 answers for an unmatched path under each API prefix (TOBS-146, TOBS-162). They serve no data.
        "GET,HEAD /api/{**path}",
        "GET,HEAD /ingest/{**path}",
        "GET,HEAD /openapi/{**path}",

        // The SPA's index.html for its own client-side routes (static content).
        "GET,HEAD {*path:nonfile}",
    ];

    [Fact]
    public void The_anonymous_routes_are_exactly_the_known_set()
    {
        using var app = new ApiFactory();

        var actual = AnonymousRoutes(app).ToHashSet(StringComparer.Ordinal);

        var added = actual.Except(Expected, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var removed = Expected.Except(actual, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        Assert.True(added.Count == 0 && removed.Count == 0,
            "The set of routes that allow anonymous access changed.\n"
            + (added.Count > 0 ? $"  Now anonymous: {string.Join("; ", added)}\n" : "")
            + (removed.Count > 0 ? $"  No longer anonymous (or gone): {string.Join("; ", removed)}\n" : "")
            + "An anonymous route is a front door. ADR 0009 (docs/adr/0009-pure-otlp-with-session-front-door.md) keeps "
            + "ingestion to OTLP plus deliberate front doors, and ADR 0026 (docs/adr/0026-browser-error-front-door.md) "
            + "records what each anonymous door costs (attack surface, its auth story, its limits). Settle a new door "
            + "in an ADR before adding it to this list; a route that should need a token belongs in the authorized /api group.");
    }

    // A well-formed request for each front door, so the only thing wrong with it is the missing key.
    private static readonly Dictionary<string, string?> DoorBodies = new(StringComparer.Ordinal)
    {
        ["POST /ingest/replay"] = $$"""{"sessionId":"{{Guid.NewGuid()}}","events":[{"n":1}]}""",
        ["GET /ingest/replay/policy"] = null,
        ["POST /ingest/client"] = """{"events":[{"kind":"error","level":"error","message":"boom","atUnixMs":1}]}""",
    };

    [Fact]
    public async Task Every_anonymous_ingest_route_refuses_a_request_without_a_project_key()
    {
        // The front doors are anonymous to the IdP, not open: each one answers 401 to a well-formed request that carries
        // no X-Tamp-Project-Key. Read from the live endpoints, so a new /ingest door must say how it is keyed.
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        var doors = AnonymousRoutes(app)
            .Where(r => r.Contains(" /ingest/", StringComparison.Ordinal) && !r.EndsWith("/{**path}", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(DoorBodies.Keys.Order(StringComparer.Ordinal), doors);
        foreach (var door in doors)
        {
            var (method, path) = (door[..door.IndexOf(' ')], door[(door.IndexOf(' ') + 1)..]);
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (DoorBodies[door] is { } body)
                request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

            var response = await client.SendAsync(request);

            Assert.True(response.StatusCode == System.Net.HttpStatusCode.Unauthorized, $"{door} answered {(int)response.StatusCode}, not 401");
        }
        Assert.Empty(app.Replays.Sessions);
    }

    private static IEnumerable<string> AnonymousRoutes(ApiFactory app) =>
        app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(IsAnonymous)
            .Select(Describe);

    private static bool IsAnonymous(Endpoint endpoint) =>
        endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
        || (endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count == 0
            && endpoint.Metadata.GetMetadata<AuthorizationPolicy>() is null);

    private static string Describe(RouteEndpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
        return $"{(methods is { Count: > 0 } ? string.Join(",", methods) : "*")} {endpoint.RoutePattern.RawText}";
    }
}
