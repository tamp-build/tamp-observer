using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-146: the API says "not found" and "bad request" when it means them. An unmatched API path is a JSON 404, not
/// the SPA's index.html; a session id the blob store cannot address, a trace with nothing stored and a project that
/// does not exist are 404s, not a 500 or an empty 200; and a query parameter that was given but cannot mean anything
/// is a 400 validation problem naming it, never silently replaced by a default.
/// </summary>
public sealed class ApiCorrectnessTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly string Session = Guid.NewGuid().ToString();

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)status, doc.RootElement.GetProperty("status").GetInt32());
        return doc.RootElement.Clone();
    }

    // ----- 1. Unmatched API paths -----

    [Theory]
    [InlineData("GET", "/api/does-not-exist")]
    [InlineData("GET", "/api")]
    [InlineData("GET", "/api/projects/not-a-guid/latency?start=0&end=1")]
    [InlineData("GET", "/api/projects/not-a-guid/issues")]
    [InlineData("POST", "/api/does-not-exist")]
    [InlineData("DELETE", "/api/does-not-exist")]
    [InlineData("GET", "/ingest/does-not-exist")]
    [InlineData("GET", "/openapi/does-not-exist")]
    public async Task An_unmatched_api_path_is_a_json_404_even_for_an_anonymous_caller(string method, string url)
    {
        using var app = new ApiFactory();
        using var anonymous = app.CreateClient();
        using var authed = app.CreateAuthedClient();

        foreach (var client in new[] { anonymous, authed })
        {
            var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

            var problem = await ProblemAsync(response, HttpStatusCode.NotFound);
            // Nothing beyond the 404 itself: no detail, no route list, no page.
            Assert.False(problem.TryGetProperty("detail", out _));
            Assert.Equal("Not Found", problem.GetProperty("title").GetString());
        }
    }

    [Fact]
    public async Task A_real_route_called_with_the_wrong_method_is_still_405()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.DeleteAsync("/api/projects");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    // TOBS-162: the GET and HEAD fallback above accepts the method, so the router picks it over its own 405 for a path
    // real routes own only for other methods. The fallback answers that 405 itself, with Allow and the TOBS-160 body.
    [Theory]
    [InlineData("GET", "/api/users/allow", "POST")]
    [InlineData("GET", "/api/channels/config", "PUT")]
    [InlineData("GET", "/api/projects/{p}/issues/{i}/status", "POST")]
    [InlineData("GET", "/api/projects/{p}/issues/{i}/areas/{i}", "DELETE, PUT")]
    [InlineData("GET", "/ingest/replay", "POST")]
    [InlineData("GET", "/API/Users/Allow", "POST")]
    public async Task A_get_to_a_path_owned_only_by_other_methods_is_a_405_problem_with_allow(string method, string path, string allow)
    {
        using var app = new ApiFactory();
        using var anonymous = app.CreateClient();
        using var authed = app.CreateAuthedClient();
        var url = path.Replace("{p}", Project.ToString()).Replace("{i}", Guid.NewGuid().ToString());

        foreach (var client in new[] { anonymous, authed })
        {
            var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

            var problem = await ProblemAsync(response, HttpStatusCode.MethodNotAllowed);
            Assert.Equal("Method Not Allowed", problem.GetProperty("title").GetString());
            Assert.Equal(allow, string.Join(", ", response.Content.Headers.Allow));
            Assert.Equal($"{method} is not allowed here; this path accepts {allow}.", problem.GetProperty("detail").GetString());
        }
    }

    [Theory]
    [InlineData("/api/users/allow", "POST")]
    [InlineData("/api/projects", "GET")]
    public async Task A_head_to_a_path_owned_only_by_other_methods_is_a_405_with_allow(string path, string allow)
    {
        // HEAD is not served as GET by the API's routes, the same as without the fallback: a HEAD to a GET route is a
        // 405 naming GET, not a 404 claiming the path does not exist.
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, path));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(allow, string.Join(", ", response.Content.Headers.Allow));
    }

    [Theory]
    [InlineData("GET", "/api/users/allow/extra")]
    [InlineData("HEAD", "/api/does-not-exist")]
    [InlineData("GET", "/api/projects/not-a-guid/issues")]
    [InlineData("HEAD", "/ingest/replay/extra")]
    public async Task A_path_no_route_owns_is_still_a_404_for_get_and_head(string method, string url)
    {
        // A route constraint failing (a project id that is not a GUID) on a path whose route does take the method is
        // a 404 like any other unmatched path, not a 405. (With a method the route does not take, the router answers
        // 405 before it looks at constraints, and so does the fallback.)
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(response.Content.Headers.Allow);
        if (method == "GET")
            await ProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_spa_fallback_still_serves_index_html_for_its_own_paths()
    {
        var root = Directory.CreateTempSubdirectory("tobs-146-web").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "index.html"), "<!doctype html><title>spa</title>");
            using var app = new ApiFactory().WithWebHostBuilder(b => b.UseSetting(WebHostDefaults.WebRootKey, root));
            using var client = app.CreateClient();

            var page = await client.GetAsync("/p/some-project/issues");
            // The tail of a POST-only API route, outside the API prefix: the SPA's, not a 405 (TOBS-162).
            var lookalike = await client.GetAsync("/users/allow");
            var api = await client.GetAsync("/api/does-not-exist");
            var postOnly = await client.GetAsync("/api/users/allow");

            foreach (var spa in new[] { page, lookalike })
            {
                Assert.Equal(HttpStatusCode.OK, spa.StatusCode);
                Assert.Equal("text/html", spa.Content.Headers.ContentType?.MediaType);
                Assert.Contains("<title>spa</title>", await spa.Content.ReadAsStringAsync());
            }
            await ProblemAsync(api, HttpStatusCode.NotFound);
            await ProblemAsync(postOnly, HttpStatusCode.MethodNotAllowed);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ----- 2. Ids the stores cannot address -----

    [Theory]
    [InlineData("not-a-uuid")]
    [InlineData("..")]
    public async Task Session_events_for_a_non_uuid_id_are_not_found(string sessionId)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/sessions/{Uri.EscapeDataString(sessionId)}/events");

        await ProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Session_events_with_nothing_stored_are_not_found_and_stored_ones_are_served()
    {
        using var app = new ApiFactory();
        app.Blobs.Seed(Project, Session, """[{"type":4,"timestamp":1}]""");
        using var client = app.CreateAuthedClient();

        var missing = await client.GetAsync($"/api/projects/{Project}/sessions/{Guid.NewGuid()}/events");
        var stored = await client.GetAsync($"/api/projects/{Project}/sessions/{Session}/events");

        await ProblemAsync(missing, HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        Assert.Equal("""[{"type":4,"timestamp":1}]""", await stored.Content.ReadAsStringAsync());
    }

    // ----- 3. Missing trace, unknown project -----

    [Fact]
    public async Task A_trace_with_nothing_stored_is_not_found()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/traces/0123456789abcdef0123456789abcdef");

        var problem = await ProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("trace not found", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_trace_with_only_logs_is_still_served()
    {
        using var app = new ApiFactory();
        app.Store.Traces["t-logs"] = new TraceView([], [ReadEndpointTests.Log("t-logs", 9, "only a log")]);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/traces/t-logs");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Every project-scoped read, with the parameters it needs to be valid.</summary>
    public static TheoryData<string> ProjectReads() =>
    [
        "/services", "/environments", "/versions", "/latency?start=0&end=1", "/series?start=0&end=1",
        "/issues/series?start=0&end=1", "/issues/sessions?start=0&end=1", "/operations?start=0&end=1", "/operations/series?start=0&end=1",
        "/operations/issues?start=0&end=1", "/releases", "/metrics?start=0&end=1", "/metrics/series?start=0&end=1&name=up",
        "/traces/t-1", "/traces/t-1/correlation", "/sessions", $"/sessions/{Session}", $"/sessions/{Session}/events",
        $"/sessions/{Session}/correlation", "/issues", $"/issues/{Guid.NewGuid()}", "/issues/by-fingerprint?fingerprint=f",
        "/issues/counts", "/issues/triage", "/symbols", $"/versions/{Guid.NewGuid()}/symbols/missing",
        "/logs?start=0&end=1", "/logs/tail", "/alerts", $"/issues/{Guid.NewGuid()}/last-alert", "/areas", "/assignees",
    ];

    [Theory]
    [MemberData(nameof(ProjectReads))]
    public async Task A_project_scoped_read_of_an_unknown_project_is_not_found(string path)
    {
        using var app = new ApiFactory();
        app.Projects.Missing.Add(Project);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}{path}");

        var problem = await ProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal(ProjectScope.NotFoundTitle, problem.GetProperty("title").GetString());
        // Refused before any read.
        Assert.Null(app.Store.LastSpanQuery);
        Assert.Null(app.Store.LastLogQuery);
        Assert.Null(app.Issues.LastFilter);
    }

    [Fact]
    public async Task A_project_scoped_mutation_of_an_unknown_project_is_not_found()
    {
        using var app = new ApiFactory();
        app.Projects.Missing.Add(Project);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsync($"/api/projects/{Project}/issues/{Guid.NewGuid()}/status",
            JsonContent("""{"status":"resolved"}"""));

        await ProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_unknown_project_reveals_nothing_before_admission()
    {
        using var app = new ApiFactory(allowlisted: false);
        app.Projects.Missing.Add(Project);
        using var anonymous = app.CreateClient();
        using var unadmitted = app.CreateAuthedClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/projects/{Project}/issues")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unadmitted.GetAsync($"/api/projects/{Project}/issues")).StatusCode);
    }

    [Fact]
    public async Task A_known_project_is_served_as_before()
    {
        using var app = new ApiFactory();
        app.Projects.Missing.Add(Guid.NewGuid());
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/issues");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ----- 4. Parameter validation -----

    [Theory]
    [InlineData("/issues?status=bogus", "status")]
    [InlineData("/issues?status=7", "status")]
    [InlineData("/issues?q=is:bogus", "q")]
    [InlineData("/issues?sort=newest", "sort")]
    [InlineData("/issues?limit=0", "limit")]
    [InlineData("/series?start=0&end=10&buckets=0", "buckets")]
    [InlineData("/series?start=0&end=10&buckets=-4", "buckets")]
    [InlineData("/series?start=0&end=10&buckets=501", "buckets")]
    [InlineData("/series?start=10&end=0", "start")]
    [InlineData("/issues/series?start=0&end=10&buckets=0", "buckets")]
    [InlineData("/issues/series?start=10&end=0", "start")]
    [InlineData("/latency?start=10&end=0", "start")]
    [InlineData("/issues/sessions?start=10&end=0", "start")]
    [InlineData("/operations?start=0&end=10&limit=-1", "limit")]
    [InlineData("/operations?start=0&end=10&limit=0", "limit")]
    [InlineData("/operations?start=10&end=0", "start")]
    [InlineData("/operations/series?start=0&end=10&limit=0", "limit")]
    [InlineData("/operations/series?start=0&end=10&buckets=0", "buckets")]
    [InlineData("/operations/issues?start=10&end=0", "start")]
    [InlineData("/metrics?start=10&end=0", "start")]
    [InlineData("/metrics/series?start=10&end=0&name=up", "start")]
    [InlineData("/metrics/series?start=0&end=10&name=up&buckets=0", "buckets")]
    [InlineData("/logs?start=10&end=0", "start")]
    [InlineData("/logs?start=0&end=10&limit=0", "limit")]
    [InlineData("/logs?start=0&end=10&minSeverity=0", "minSeverity")]
    [InlineData("/logs?start=0&end=10&minSeverity=25", "minSeverity")]
    [InlineData("/logs?start=0&end=10&cursor=not-a-cursor", "cursor")]
    [InlineData("/logs/tail?limit=-1", "limit")]
    [InlineData("/logs/tail?minSeverity=99", "minSeverity")]
    [InlineData("/logs/tail?cursor=not-a-cursor", "cursor")]
    [InlineData("/sessions?limit=0", "limit")]
    [InlineData("/sessions?limit=1001", "limit")]
    [InlineData("/alerts?limit=0", "limit")]
    [InlineData("/alerts?cursor=not-a-cursor", "cursor")]
    [InlineData("/releases?limit=0", "limit")]
    [InlineData("/releases?hours=-1", "hours")]
    [InlineData("/issues/by-fingerprint?fingerprint=%20", "fingerprint")]
    public async Task A_given_parameter_that_cannot_mean_anything_is_a_validation_problem_naming_it(string path, string parameter)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}{path}");

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty(parameter, out var messages), $"no error for {parameter}: {errors}");
        Assert.NotEqual(0, messages.GetArrayLength());
        // Refused before any read.
        Assert.Null(app.Store.LastSpanQuery);
        Assert.Null(app.Store.LastLogQuery);
        Assert.Null(app.Store.LastWindow);
        Assert.Null(app.Issues.LastFilter);
        Assert.Null(app.AlertHistory.LastPage);
        Assert.Null(app.Replays.LastListLimit);
    }

    [Theory]
    [InlineData("", 50)]
    [InlineData("?limit=1", 1)]
    [InlineData("?limit=1000", 1000)]
    public async Task The_session_list_serves_any_limit_up_to_its_cap(string query, int asked)
    {
        // TOBS-176: the cap is the most one read returns, so the issue counts are never asked for more ids than that.
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/sessions{query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(asked, app.Replays.LastListLimit);
    }

    [Fact]
    public async Task Every_refused_parameter_is_named_at_once()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/logs?start=10&end=0&limit=0&minSeverity=30");

        var errors = (await ProblemAsync(response, HttpStatusCode.BadRequest)).GetProperty("errors");
        Assert.Equal(["limit", "minSeverity", "start"], errors.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("/health/events?hours=0", "hours")]
    [InlineData("/health/overview?window=2h", "window")]
    public async Task Instance_reads_validate_the_same_way(string path, string parameter)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api{path}");

        Assert.True((await ProblemAsync(response, HttpStatusCode.BadRequest)).GetProperty("errors").TryGetProperty(parameter, out _));
    }

    [Theory]
    [InlineData("/latency?start=10&end=10")]
    [InlineData("/series?start=0&end=10&buckets=1")]
    [InlineData("/series?start=0&end=10&buckets=500")]
    [InlineData("/logs?start=0&end=10&minSeverity=1&limit=1")]
    [InlineData("/logs?start=0&end=10&minSeverity=24")]
    [InlineData("/issues?status=Ignored&limit=1&sort=events")]
    [InlineData("/alerts?limit=1000")]
    public async Task Values_at_the_edges_of_what_is_accepted_are_served(string path)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}{path}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("ignored", IssueStatus.Ignored)]
    [InlineData(" Unresolved ", IssueStatus.Unresolved)]
    public void Issue_status_parses_by_name_only(string raw, IssueStatus expected)
    {
        Assert.True(ReadQuery.TryParseIssueStatus(raw, out var status));
        Assert.Equal(expected, status);
        Assert.False(ReadQuery.TryParseIssueStatus("1", out _));
        Assert.False(ReadQuery.TryParseIssueStatus("open", out _));
    }

    [Fact]
    public void Health_chart_windows_are_the_three_the_page_offers()
    {
        Assert.True(HealthLogic.IsWindow("6H"));
        Assert.True(HealthLogic.IsWindow("1h"));
        Assert.True(HealthLogic.IsWindow("24h"));
        Assert.False(HealthLogic.IsWindow("2h"));
    }

    private static StringContent JsonContent(string json) => new(json, System.Text.Encoding.UTF8, "application/json");
}
