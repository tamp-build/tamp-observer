using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-153, what TOBS-146 left over: the trace and session correlation walks 404 what does not exist, as the trace and
/// session reads do; a request the framework cannot bind (a required query parameter left out, a value that does not
/// parse, a missing or malformed body) is a 400 validation problem naming the parameter, not a bare 400; the routing
/// save names an unknown kind or channel instead of dropping it; and admitting a user without an email is a validation
/// problem keyed <c>email</c>.
/// </summary>
public sealed class ApiLeftoversTests
{
    private static readonly Guid Project = Guid.NewGuid();

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)status, doc.RootElement.GetProperty("status").GetInt32());
        return doc.RootElement.Clone();
    }

    /// <summary>The validation problem's errors, by key.</summary>
    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        return problem.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;
    }

    private static StringContent Json(string json) => new(json, System.Text.Encoding.UTF8, "application/json");

    // ----- 1. Correlation of a trace or session that does not exist -----

    [Fact]
    public async Task Trace_correlation_of_a_trace_with_nothing_stored_is_not_found()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/traces/0123456789abcdef0123456789abcdef/correlation");

        var problem = await ProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("trace not found", problem.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Trace_correlation_of_a_stored_trace_without_an_error_is_served(bool spans, bool logs)
    {
        using var app = new ApiFactory();
        app.Store.Traces["t-ok"] = new TraceView(
            spans ? [ReadEndpointTests.Span("t-ok", "s-1", "GET /a", 0, 10, 0)] : [],
            logs ? [ReadEndpointTests.Log("t-ok", 9, "a log")] : []);
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/traces/t-ok/correlation");

        Assert.Equal("t-ok", view!.TraceId);
        Assert.False(view.HasError);
    }

    [Fact]
    public async Task Trace_correlation_with_an_error_occurrence_is_served_even_when_the_trace_has_aged_out()
    {
        using var app = new ApiFactory();
        app.Store.OccurrencesByTrace["t-gone"] = new IssueOccurrence("span", 5, "t-gone", "s-1", null, Guid.Empty, "fp");
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/traces/t-gone/correlation");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Session_correlation_of_a_session_with_no_recording_and_no_error_is_not_found()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/sessions/{Guid.NewGuid()}/correlation");

        var problem = await ProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("session not found", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Session_correlation_of_a_session_with_only_an_error_is_served()
    {
        // A session whose recording never arrived (or aged out) still correlates through its error occurrence.
        using var app = new ApiFactory();
        app.Store.OccurrencesBySession["sess-err"] = new IssueOccurrence("log", 5, null, null, "sess-err", Guid.Empty, "fp");
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/sessions/sess-err/correlation");

        Assert.Equal(new ReplayLink("sess-err", false, 0), view!.Replay);
        Assert.True(view.HasError);
    }

    // ----- 2. Requests the framework cannot bind -----

    /// <summary>Every read with a required query parameter, with that parameter left out, and its name.</summary>
    public static TheoryData<string, string> MissingQueryParameters() => new()
    {
        { "/latency?end=1", "start" },
        { "/series?start=0", "end" },
        { "/issues/series?end=1", "start" },
        { "/issues/sessions?end=1", "start" },
        { "/operations?end=1", "start" },
        { "/operations/series?end=1", "start" },
        { "/operations/issues?end=1", "start" },
        { "/metrics?end=1", "start" },
        { "/metrics/series?start=0&end=1", "name" },
        { $"/issues/{Guid.NewGuid()}/environments?end=1", "start" },
        { "/issues/by-fingerprint", "fingerprint" },
        { "/logs?start=0", "end" },
        // /logs/tail has no required parameter since TOBS-150 (the tail cursor is optional).
    };

    [Theory]
    [MemberData(nameof(MissingQueryParameters))]
    public async Task A_missing_required_query_parameter_is_a_validation_problem_naming_it(string path, string parameter)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var errors = await ErrorsAsync(await client.GetAsync($"/api/projects/{Project}{path}"));

        Assert.Equal([parameter], errors.Keys);
        Assert.Equal([$"{parameter} is required"], errors[parameter]);
        Assert.Null(app.Store.LastSpanQuery);
        Assert.Null(app.Store.LastLogQuery);
    }

    [Theory]
    [InlineData("/latency?start=abc&end=1", "start", "start must be an integer")]
    [InlineData("/latency?start=0&end=1&service=nope", "service", "service must be a GUID")]
    [InlineData("/operations?start=0&end=1&limit=ten", "limit", "limit must be an integer")]
    public async Task A_query_parameter_that_does_not_parse_is_a_validation_problem_naming_it(string path, string parameter, string message)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var errors = await ErrorsAsync(await client.GetAsync($"/api/projects/{Project}{path}"));

        Assert.Equal([parameter], errors.Keys);
        Assert.Equal([message], errors[parameter]);
    }

    [Fact]
    public async Task A_missing_required_query_parameter_on_a_write_is_a_validation_problem_naming_it()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var errors = await ErrorsAsync(await client.DeleteAsync($"/api/projects/{Project}/versions/{Guid.NewGuid()}/symbols"));

        Assert.Equal(["file"], errors.Keys);
    }

    [Fact]
    public async Task A_missing_or_malformed_json_body_is_a_validation_problem()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var missing = await ErrorsAsync(await client.PostAsync("/api/users/allow", Json("")));
        var malformed = await ErrorsAsync(await client.PostAsync("/api/users/allow", Json("{\"email\":")));
        var wrongShape = await ErrorsAsync(await client.PutAsync("/api/channels/routing", Json("""{"rows":"smtp"}""")));

        Assert.Equal(["body is required"], missing["body"]);
        Assert.Equal(["the request body is not valid JSON for this endpoint"], malformed["body"]);
        Assert.Equal(["body"], wrongShape.Keys);
    }

    [Fact]
    public async Task A_body_that_is_not_json_is_still_415()
    {
        // The router refuses the content type before binding runs; that is not a binding failure to rewrite.
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsync("/api/users/allow",
            new StringContent("email=a@b.c", System.Text.Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public void A_bad_request_exception_that_is_not_a_400_keeps_its_status()
    {
        var result = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(
            BindingFailures.Result(new BadHttpRequestException("Expected a supported JSON media type", StatusCodes.Status415UnsupportedMediaType)));

        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, result.StatusCode);
    }

    [Fact]
    public async Task A_request_that_cannot_be_bound_reveals_nothing_before_admission()
    {
        using var app = new ApiFactory(allowlisted: false);
        using var anonymous = app.CreateClient();
        using var unadmitted = app.CreateAuthedClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/projects/{Project}/latency")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unadmitted.GetAsync($"/api/projects/{Project}/latency")).StatusCode);
    }

    [Theory]
    [InlineData("""Required parameter "long start" was not provided from query string.""", "start", "start is required")]
    [InlineData("""Implicit body inferred for parameter "body" but no body was provided. Did you mean to use a Service interface?""", "body", "body is required")]
    [InlineData("""Failed to bind parameter "Guid? service" from "x".""", "service", "service must be a GUID")]
    [InlineData("""Failed to bind parameter "Nullable<int> limit" from "x".""", "limit", "limit must be an integer")]
    [InlineData("""Failed to bind parameter "Dictionary<string, int> map" from "x".""", "map", "map must be a valid value")]
    [InlineData("""Failed to read parameter "RoutingUpdate body" from the request body as JSON.""", "body", "the request body is not valid JSON for this endpoint")]
    [InlineData("""Something else went wrong.""", BindingFailures.RequestKey, "Something else went wrong.")]
    public void Binding_messages_are_read_for_the_parameter_they_name(string frameworkMessage, string name, string message)
    {
        Assert.Equal((name, message), BindingFailures.Describe(frameworkMessage));
    }

    // ----- 4. Routing with unknown names -----

    [Fact]
    public async Task Routing_with_an_unknown_kind_or_channel_is_a_validation_problem_naming_them()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        // Refused before the stored settings are read: this host has no database, so reaching it would be a 500.
        var errors = await ErrorsAsync(await client.PutAsJsonAsync("/api/channels/routing", new RoutingUpdate(
        [
            new RoutingRow("NewIssue", ["smtp", "fax"]),
            new RoutingRow("NotAKind", ["smtp"]),
        ])));

        Assert.Equal(["rows[0].channels", "rows[1].kind"], errors.Keys.Order());
        Assert.Contains("'fax'", errors["rows[0].channels"][0]);
        Assert.Contains("'NotAKind'", errors["rows[1].kind"][0]);
    }

    // ----- 5. Admitting a user without an email -----

    [Theory]
    [InlineData("""{"role":"Viewer"}""")]
    [InlineData("""{"email":"   ","role":"Admin"}""")]
    [InlineData("""{"email":null}""")]
    public async Task Allow_user_without_an_email_is_a_validation_problem_keyed_email(string body)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var errors = await ErrorsAsync(await client.PostAsync("/api/users/allow", Json(body)));
        var users = await client.GetFromJsonAsync<List<UserView>>("/api/users");

        Assert.Equal(["email is required"], errors["email"]);
        Assert.Empty(users!);
    }
}
