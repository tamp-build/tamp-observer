using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-218: the SPA's responses carry a strict Content-Security-Policy, and the API's own responses do not. Booted
/// through the real host over a temporary wwwroot. The OIDC authority is read from the process environment, so this
/// class runs in the environment collection and states the authority (or its absence) in every test.
/// </summary>
[Collection(EnvironmentCollection.Name)]
public sealed class SpaContentSecurityPolicyTests : IDisposable
{
    private const string Authority = "OBSERVER_OIDC_AUTHORITY";

    // The exact policy with no authority and no origin settings.
    private const string Floor =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; "
        + "font-src 'self' data:; media-src 'self'; connect-src 'self'; frame-src 'none'; object-src 'none'; "
        + "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    private readonly string _webRoot = Directory.CreateTempSubdirectory("tobs-218-web").FullName;

    public SpaContentSecurityPolicyTests()
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<!doctype html><title>spa</title>");
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "assets", "index-abc.js"), "export {};");
        File.WriteAllText(Path.Combine(_webRoot, "assets", "index-abc.css"), "body{margin:0}");
    }

    public void Dispose() => Directory.Delete(_webRoot, recursive: true);

    private WebApplicationFactory<Program> Host(Dictionary<string, string>? settings = null) =>
        new ApiFactory(settings: settings).WithWebHostBuilder(b => b.UseSetting(WebHostDefaults.WebRootKey, _webRoot));

    private static string? Csp(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Content-Security-Policy", out var values) ? string.Join(",", values) : null;

    private static Dictionary<string, string> Directives(string policy) =>
        policy.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(d => d.Split(' ')[0], d => d[(d.IndexOf(' ') + 1)..]);

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/p/some-project/replays/abc")]
    [InlineData("/assets/index-abc.js")]
    [InlineData("/assets/index-abc.css")]
    public async Task Spa_responses_carry_the_exact_policy(string path)
    {
        using var env = new EnvScope((Authority, null));
        using var app = Host();
        using var client = app.CreateClient();

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Floor, Csp(response));
    }

    [Fact]
    public async Task The_index_page_allows_no_inline_or_evaluated_script_and_no_webassembly()
    {
        using var env = new EnvScope((Authority, null));
        using var app = Host();
        using var client = app.CreateClient();

        var directives = Directives(Csp(await client.GetAsync("/"))!);

        Assert.Equal("'self'", directives["script-src"]);
        Assert.Equal("'self'", directives["default-src"]);
        Assert.Equal("'none'", directives["object-src"]);
        Assert.Equal("'none'", directives["frame-ancestors"]);
        Assert.DoesNotContain(directives.Values, v => v.Contains("unsafe-eval") || v.Contains("wasm-unsafe-eval"));
        Assert.DoesNotContain("unsafe-inline", directives["script-src"]);
    }

    [Theory]
    [InlineData("http://id.localhost:5556/dex", "http://id.localhost:5556")]
    [InlineData("https://Auth.Example.com/realms/observer", "https://auth.example.com")]
    [InlineData("https://auth.example.com:443/dex", "https://auth.example.com")]
    [InlineData("https://auth.example.com:8443/dex", "https://auth.example.com:8443")]
    public async Task The_oidc_authority_origin_lands_in_connect_src(string authority, string origin)
    {
        using var env = new EnvScope((Authority, authority));
        using var app = Host();
        using var client = app.CreateClient();

        var directives = Directives(Csp(await client.GetAsync("/"))!);

        Assert.Equal($"'self' {origin}", directives["connect-src"]);
    }

    [Fact]
    public async Task Configured_origins_extend_connect_src_and_the_replay_asset_directives()
    {
        using var env = new EnvScope((Authority, "https://auth.example.com/dex"));
        using var app = Host(new Dictionary<string, string>
        {
            // A repeat of the authority, a path, and comma and space separators all reduce to distinct origins.
            [SpaContentSecurityPolicy.ConnectOriginsKey] = "https://api.example.com/v1, https://auth.example.com  wss://push.example.com",
            [SpaContentSecurityPolicy.ReplayOriginsKey] = "https://app.example.com https://cdn.example.com:8443/static",
        });
        using var client = app.CreateClient();

        var directives = Directives(Csp(await client.GetAsync("/"))!);

        Assert.Equal("'self' https://auth.example.com https://api.example.com wss://push.example.com", directives["connect-src"]);
        const string replay = "https://app.example.com https://cdn.example.com:8443";
        Assert.Equal($"'self' 'unsafe-inline' {replay}", directives["style-src"]);
        Assert.Equal($"'self' data: {replay}", directives["img-src"]);
        Assert.Equal($"'self' data: {replay}", directives["font-src"]);
        Assert.Equal($"'self' {replay}", directives["media-src"]);
        Assert.Equal("'self'", directives["script-src"]);
    }

    [Theory]
    [InlineData(SpaContentSecurityPolicy.ConnectOriginsKey, "api.example.com")]
    [InlineData(SpaContentSecurityPolicy.ConnectOriginsKey, "'unsafe-inline'")]
    [InlineData(SpaContentSecurityPolicy.ConnectOriginsKey, "ftp://files.example.com")]
    [InlineData(SpaContentSecurityPolicy.ReplayOriginsKey, "wss://push.example.com")]
    [InlineData(SpaContentSecurityPolicy.ReplayOriginsKey, "*")]
    public void A_setting_that_is_not_an_origin_refuses_to_boot(string key, string value)
    {
        using var env = new EnvScope((Authority, null));
        using var app = Host(new Dictionary<string, string> { [key] = value });

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        var messages = string.Join(" | ", Unwrap(ex).Select(e => e.Message));
        Assert.Contains($"{key}: '{value}' is not an origin", messages);
    }

    [Theory]
    [InlineData("GET", "/health", HttpStatusCode.OK)]
    [InlineData("GET", "/config.json", HttpStatusCode.OK)]
    [InlineData("GET", "/openapi/v1.json", HttpStatusCode.OK)]
    [InlineData("GET", "/api/me", HttpStatusCode.Unauthorized)]
    [InlineData("GET", "/api/does-not-exist", HttpStatusCode.NotFound)]
    [InlineData("GET", "/ingest/replay/policy", HttpStatusCode.Unauthorized)]
    [InlineData("POST", "/ingest/client", HttpStatusCode.UnsupportedMediaType)]
    public async Task Api_responses_carry_no_policy_and_answer_as_before(string method, string path, HttpStatusCode status)
    {
        using var env = new EnvScope((Authority, "https://auth.example.com/dex"));
        using var app = Host();
        using var client = app.CreateClient();

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(status, response.StatusCode);
        Assert.Null(Csp(response));
        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("/", true)]
    [InlineData("/p/x/issues", true)]
    [InlineData("/assets/index-abc.js", true)]
    [InlineData("/apiary", true)]
    [InlineData("/healthy", true)]
    [InlineData("/api", false)]
    [InlineData("/API/projects", false)]
    [InlineData("/ingest/replay", false)]
    [InlineData("/openapi/v1.json", false)]
    [InlineData("/health", false)]
    [InlineData("/config.json", false)]
    public void Only_spa_paths_are_covered(string path, bool covered) =>
        Assert.Equal(covered, SpaContentSecurityPolicy.Covers(path));

    private static IEnumerable<Exception> Unwrap(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            yield return e;
            if (e is AggregateException agg)
                foreach (var inner in agg.InnerExceptions.SelectMany(Unwrap))
                    yield return inner;
        }
    }
}
