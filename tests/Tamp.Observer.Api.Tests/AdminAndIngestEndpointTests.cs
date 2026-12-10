using System.Net;
using System.Net.Http.Json;
using System.Text;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// Admin-only surfaces (users, channels, storage health) and the two anonymous ingest front doors, through the
/// real pipeline with in-memory stores. Every case here is decided before the API touches its database: the
/// capability gate, request validation, and the ingest key check. The database-backed halves are covered by
/// <see cref="PostgresEndpointTests"/>.
/// </summary>
public sealed class AdminAndIngestEndpointTests
{
    private const string ProjectKeyHeader = "X-Tamp-Project-Key";

    public static TheoryData<string, string, string?> AdminRoutes => new()
    {
        { "GET", "/api/users", null },
        { "POST", "/api/users/allow", """{"email":"a@b.c","role":"Viewer"}""" },
        { "GET", "/api/channels", null },
        { "PUT", "/api/channels/config", """{"smtp":null,"slack":null,"telegram":null}""" },
        { "PUT", "/api/channels/routing", """{"rows":[]}""" },
        { "POST", "/api/channels/smtp/test", null },
        { "GET", "/api/health/storage", null },
        { "GET", "/api/health/overview", null },
    };

    private static HttpRequestMessage Request(string method, string path, string? json) =>
        new(new HttpMethod(method), path)
        {
            Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json"),
        };

    [Theory]
    [MemberData(nameof(AdminRoutes))]
    public async Task Admin_routes_are_forbidden_to_an_editor(string method, string path, string? json)
    {
        using var app = new ApiFactory(role: Role.Editor);
        using var client = app.CreateAuthedClient();

        var response = await client.SendAsync(Request(method, path, json));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(AdminRoutes))]
    public async Task Admin_routes_require_authentication(string method, string path, string? json)
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var response = await client.SendAsync(Request(method, path, json));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Allow_user_normalizes_the_email_and_parses_the_role()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync("/api/users/allow", new AllowUserRequest("  Dev@Example.TEST ", "editor"));
        var view = await response.Content.ReadFromJsonAsync<UserView>();
        var users = await client.GetFromJsonAsync<List<UserView>>("/api/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("dev@example.test", view!.Email);
        Assert.Equal("Editor", view.Role);
        var listed = Assert.Single(users!);
        Assert.Equal("dev@example.test", listed.Email);
        Assert.Equal("Editor", listed.Role);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Allow_user_with_no_role_admits_a_viewer(string? role)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var view = await (await client.PostAsJsonAsync("/api/users/allow", new AllowUserRequest("v@example.test", role)))
            .Content.ReadFromJsonAsync<UserView>();

        Assert.Equal("Viewer", view!.Role);
    }

    [Fact]
    public async Task Allow_user_without_an_email_is_a_bad_request()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync("/api/users/allow", new AllowUserRequest("   ", "Admin"));
        var users = await client.GetFromJsonAsync<List<UserView>>("/api/users");

        // A validation problem keyed by the field (TOBS-153), not a plain-text 400.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        Assert.Equal(["email is required"], problem!.Errors["email"]);
        Assert.Empty(users!);
    }

    [Fact]
    public async Task Storage_health_reports_the_postgres_write_tier()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var health = await client.GetFromJsonAsync<StorageHealth>("/api/health/storage");

        Assert.Equal("postgres", health!.WriteStore);
        Assert.False(string.IsNullOrEmpty(health.ReadStore));
    }

    [Fact]
    public async Task Channel_test_for_an_unknown_channel_type_is_404()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsync("/api/channels/carrier-pigeon/test", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Replay_ingest_without_a_project_key_is_unauthorized()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var response = await client.PostAsJsonAsync("/ingest/replay",
            new { sessionId = Guid.NewGuid().ToString(), events = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(app.Replays.Sessions);
    }

    [Fact]
    public async Task Replay_policy_without_a_project_key_is_unauthorized()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var response = await client.GetAsync("/ingest/replay/policy");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>ADR 0011 section 3: the recorder asks for its directive by session id, a UUID it minted; anything else is
    /// refused before any lookup.</summary>
    [Fact]
    public async Task A_replay_directive_for_a_session_that_is_not_a_uuid_is_a_bad_request()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(ProjectKeyHeader, "any-key");

        var response = await client.GetAsync("/ingest/replay/policy?session=nope");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("session", await response.Content.ReadAsStringAsync());
    }

    /// <summary>TOBS-192: a blank key names no project, so every front door refuses it before any lookup. Added
    /// without validation so the blank value reaches the API as sent.</summary>
    [Theory]
    [InlineData("GET", "/ingest/replay/policy")]
    [InlineData("POST", "/ingest/replay")]
    [InlineData("POST", "/ingest/client")]
    public async Task A_blank_project_key_is_unauthorized_at_every_front_door(string method, string path)
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        Assert.True(client.DefaultRequestHeaders.TryAddWithoutValidation(ProjectKeyHeader, " \t "));
        var body = path == "/ingest/client"
            ? """{"events":[{"kind":"error","level":"error","message":"boom","atUnixMs":1}]}"""
            : $$"""{"sessionId":"{{Guid.NewGuid()}}","events":[{"n":1}]}""";

        var response = await client.SendAsync(Request(method, path, method == "GET" ? null : body));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(app.Replays.Sessions);
    }

    [Fact]
    public async Task Replay_ingest_refuses_a_session_id_that_is_not_a_uuid()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(ProjectKeyHeader, "any-key");

        var response = await client.PostAsJsonAsync("/ingest/replay", new { sessionId = "nope", events = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("sessionId", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Replay_ingest_refuses_events_that_are_not_an_array()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(ProjectKeyHeader, "any-key");

        var response = await client.PostAsJsonAsync("/ingest/replay",
            new { sessionId = Guid.NewGuid().ToString(), events = new { type = 2 } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("events", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Client_ingest_without_a_project_key_is_unauthorized()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var response = await client.PostAsJsonAsync("/ingest/client",
            new ClientTelemetryRequest("s", "ua", [new ClientEvent("error", "error", "boom", "/", null, null, 1)]));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Client_ingest_of_an_empty_batch_is_no_content()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(ProjectKeyHeader, "any-key");

        var response = await client.PostAsJsonAsync("/ingest/client", new ClientTelemetryRequest("s", "ua", []));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Client_ingest_is_accepted_and_dropped_when_no_relay_is_configured()
    {
        // The floor runs without a self-telemetry collector, so browser events are acknowledged and dropped
        // without resolving the project key (no database read).
        Assert.True(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OBSERVER_SELF_OTLP"))
                    && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OBSERVER_SELF_OTLP_HTTP")),
            "this case assumes the relay is not configured in the test environment");
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(ProjectKeyHeader, "any-key");

        var response = await client.PostAsJsonAsync("/ingest/client",
            new ClientTelemetryRequest("s", "ua", [new ClientEvent("error", "error", "boom", "/", null, null, 1)]));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task Client_ingest_with_a_malformed_identity_is_not_rejected()
    {
        // TOBS-104: a malformed service name, version, environment or exception type falls back to the defaults in
        // the relay; it never turns a batch of real errors into a 400.
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(ProjectKeyHeader, "any-key");

        var response = await client.PostAsJsonAsync("/ingest/client", new ClientTelemetryRequest(
            "s", "ua", [new ClientEvent("error", "error", "boom", "/", null, null, 1, "<b>")],
            ServiceName: "<script>", ServiceVersion: "v1;drop", DeploymentEnvironment: new string('e', 500)));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task Session_header_does_not_disturb_the_request()
    {
        // The session-stamping middleware only tags the current Activity; the request itself proceeds untouched.
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Tamp-Session-Id", Guid.NewGuid().ToString());

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
