using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-160, what TOBS-153 left over: a request with several parameters that cannot be bound names every one of them,
/// not only the first the framework stopped at; the router's own 405 and 415 under the API carry a problem body; and
/// the message shapes BindingFailures reads the parameter name from are pinned against the running framework.
/// (The area name and assignee refusals are in IssueTriageApiTests.)
/// </summary>
public sealed class ValidationLeftoversTests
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

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        return problem.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    // ----- 1. Every parameter that cannot be bound is named -----

    [Theory]
    [InlineData("/latency?start=abc&end=xyz&service=nope",
        "start=start must be an integer|end=end must be an integer|service=service must be a GUID")]
    [InlineData("/logs", "start=start is required|end=end is required")]
    [InlineData("/logs?limit=ten&minSeverity=high&environment=x",
        "start=start is required|end=end is required|limit=limit must be an integer|minSeverity=minSeverity must be an integer|environment=environment must be a GUID")]
    [InlineData("/operations?end=1&limit=ten", "start=start is required|limit=limit must be an integer")]
    [InlineData("/metrics/series?start=a", "start=start must be an integer|end=end is required|name=name is required")]
    public async Task Every_query_parameter_that_cannot_be_bound_is_named(string path, string expected)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var errors = await ErrorsAsync(await client.GetAsync($"/api/projects/{Project}{path}"));

        var want = expected.Split('|').Select(e => e.Split('=', 2)).ToDictionary(e => e[0], e => e[1]);
        Assert.Equal(want.Keys.Order(), errors.Keys.Order());
        foreach (var (name, message) in want)
            Assert.Equal([message], errors[name]);
        Assert.Null(app.Store.LastSpanQuery);
        Assert.Null(app.Store.LastLogQuery);
    }

    [Theory]
    // An empty value for an optional parameter is no value, as the framework reads it; a valid one is not refused.
    [InlineData("/operations?start=abc&end=1&limit=&service=")]
    [InlineData("/latency?start=abc&end=1&service=0c0ffee0-0000-4000-8000-000000000001")]
    [InlineData("/logs?start=abc&end=1&q=anything&category=x&limit=5")]
    public async Task Only_the_parameters_at_fault_are_named(string path)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var errors = await ErrorsAsync(await client.GetAsync($"/api/projects/{Project}{path}"));

        Assert.Equal(["start"], errors.Keys);
    }

    [Fact]
    public async Task Every_bad_query_parameter_is_named_whatever_the_handler_declares()
    {
        // The shapes this API does not use today, on a host of their own: [FromQuery] under another name, an array,
        // an enum, a defaulted parameter, a header (never read from the query) and a JSON body beside query parameters.
        await using var host = await SyntheticHost.StartAsync();
        using var client = host.Client;

        var shapes = await ErrorsAsync(await client.GetAsync("/shapes?ids=1&ids=x&color=Purple&page=z&header=abc"));
        Assert.Equal(["color", "ids", "n", "page"], shapes.Keys.Order());
        Assert.Equal(["n is required"], shapes["n"]);
        Assert.Equal(["ids must be an integer"], shapes["ids"]);
        Assert.Equal(["color must be a valid value"], shapes["color"]);
        Assert.Equal(["page must be an integer"], shapes["page"]);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/shapes?n=1&ids=1&ids=2&color=Red&page=3")).StatusCode);

        // The body and the query parameters are bound separately; the body is read whole, so it is named as "body".
        var both = await ErrorsAsync(await client.PostAsync("/both?limit=ten", Json("{")));
        Assert.Equal(["body", "limit", "start"], both.Keys.Order());
        Assert.Equal(["the request body is not valid JSON for this endpoint"], both["body"]);
    }

    // ----- 2. The router's 405 and 415 carry a problem body -----

    [Theory]
    [InlineData("POST", "/api/projects/{p}/latency?start=0&end=1", "GET")]
    [InlineData("DELETE", "/api/users/allow", "POST")]
    [InlineData("PUT", "/api/channels/{type}/test", "POST")]
    public async Task A_method_the_route_does_not_accept_is_a_405_problem(string method, string path, string allowed)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();
        var url = path.Replace("{p}", Project.ToString()).Replace("{type}", "smtp");

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url) { Content = Json("{}") });

        var problem = await ProblemAsync(response, HttpStatusCode.MethodNotAllowed);
        Assert.Equal("Method Not Allowed", problem.GetProperty("title").GetString());
        Assert.Contains(allowed, response.Content.Headers.Allow);
        Assert.Contains(allowed, problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_content_type_the_route_does_not_accept_is_a_415_problem()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var textPlain = await client.PostAsync("/api/users/allow", new StringContent("email=a@b.c", Encoding.UTF8, "text/plain"));
        var noType = await client.PostAsync("/api/users/allow", new ByteArrayContent("{}"u8.ToArray()));

        var problem = await ProblemAsync(textPlain, HttpStatusCode.UnsupportedMediaType);
        Assert.Equal("Unsupported Media Type", problem.GetProperty("title").GetString());
        Assert.Contains("text/plain", problem.GetProperty("detail").GetString());
        await ProblemAsync(noType, HttpStatusCode.UnsupportedMediaType);
    }

    [Fact]
    public async Task A_405_or_415_outside_the_api_is_left_alone()
    {
        // The SPA's own paths keep whatever the SPA fallback answers: no problem body is added there.
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsync("/issues/some-deep-link", Json("{}"));

        Assert.NotEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    // ----- 4. The framework messages BindingFailures reads -----

    // Each shape of message Describe parses, produced by the framework itself rather than copied from it: when an
    // upgrade rewords one, this fails, instead of every such failure quietly falling back to the "request" key.
    // Read off .NET 10 (Microsoft.AspNetCore.App 10.0).
    public static TheoryData<string, string, string, string> FrameworkMessages() => new()
    {
        { "GET", "/required", "start", "start is required" },
        { "GET", "/required?start=abc", "start", "start must be an integer" },
        { "GET", "/required?start=1&service=x", "service", "service must be a GUID" },
        { "POST", "/body", "body", "body is required" },
        { "POST", "/body|{", "body", "the request body is not valid JSON for this endpoint" },
        { "POST", "/body|{\"name\":5}", "body", "the request body is not valid JSON for this endpoint" },
        { "GET", "/query-attribute", "file", "file is required" },
    };

    [Theory]
    [MemberData(nameof(FrameworkMessages))]
    public async Task The_framework_messages_are_read_for_the_parameter_they_name(string method, string target, string name, string message)
    {
        await using var host = await SyntheticHost.StartAsync(rewrite: false);
        using var client = host.Client;
        var (path, body) = target.Split('|') is [var p, var b] ? (p, b) : (target, null);

        await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = method == "POST" ? Json(body ?? "") : null,
        });

        var thrown = Assert.Single(host.Thrown);
        Assert.Equal((name, message), BindingFailures.Describe(thrown.Message));
    }

    /// <summary>A minimal host with handlers in the shapes the tests need, and the API's binding failure handling.
    /// Without <c>rewrite</c> it records the framework's exceptions instead of answering them.</summary>
    private sealed class SyntheticHost : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private SyntheticHost(WebApplication app) => _app = app;

        public List<BadHttpRequestException> Thrown { get; } = [];

        public HttpClient Client => _app.GetTestClient();

        public static async Task<SyntheticHost> StartAsync(bool rewrite = true)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
            builder.WebHost.UseTestServer();
            builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
            var app = builder.Build();
            var host = new SyntheticHost(app);
            if (rewrite)
            {
                app.Use(BindingFailures.Middleware);
            }
            else
            {
                app.Use(async (http, next) =>
                {
                    try
                    {
                        await next(http);
                    }
                    catch (BadHttpRequestException ex)
                    {
                        host.Thrown.Add(ex);
                        http.Response.StatusCode = ex.StatusCode;
                    }
                });
            }

            app.MapGet("/required", (long start, Guid? service) => Results.Ok());
            app.MapPost("/body", (SyntheticBody body) => Results.Ok());
            app.MapGet("/query-attribute", ([FromQuery] string file) => Results.Ok());
            app.MapGet("/shapes", (
                [FromQuery(Name = "n")] int count, long[]? ids, SyntheticColor? color,
                [FromHeader(Name = "X-Header")] int? header, string? q, int page = 1) => Results.Ok());
            app.MapPost("/both", (SyntheticBody body, long start, int? limit) => Results.Ok());

            await app.StartAsync();
            return host;
        }

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();
    }
}

public sealed record SyntheticBody(string Name);

public enum SyntheticColor
{
    Red,
    Green,
}
