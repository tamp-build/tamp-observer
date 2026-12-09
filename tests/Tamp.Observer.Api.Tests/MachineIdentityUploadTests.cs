using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// CI source-map uploads by IdP machine identity (ADR 0019, TOBS-71), end to end through the real JwtBearer
/// scheme with test-issued JWTs. Pins the authorization model: a mapped client-credentials client uploads to its
/// listed projects only, is refused (403) on every other project and every other /api endpoint, an unmapped
/// client is refused everywhere, and human Editor uploads are unchanged.
/// </summary>
public sealed partial class MachineIdentityUploadTests
{
    private const string CiClient = "observer-ci";
    private const string OtherClient = "other-ci";
    private static readonly string FixtureMap =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "app.min.js.map"));

    private readonly Guid _allowed = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();
    private readonly FakeSymbolUploadTargets _targets = new();
    private readonly RecordingSymbolArtifactStore _artifacts = new();

    public MachineIdentityUploadTests()
    {
        _targets.Projects[_allowed] = "web-frontend";
        _targets.Projects[_other] = "back-office";
    }

    private JwtApiFactory Factory(bool humansAllowlisted = true, Role humanRole = Role.Editor) =>
        new(SymbolUploadClients.Parse($"{CiClient}=web-frontend", "tamp-observer"), _targets, _artifacts,
            humansAllowlisted, humanRole);

    private static Task<HttpResponseMessage> Upload(HttpClient client, Guid project, Guid version)
    {
        var body = new StringContent(FixtureMap, Encoding.UTF8, "application/json");
        return client.PutAsync($"/api/projects/{project}/versions/{version}/symbols?file=app.min.js", body);
    }

    [Fact]
    public async Task Upload_over_the_size_cap_is_a_clear_413_and_nothing_is_stored()
    {
        var version = _targets.AddVersion(_allowed);
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient, "azp"));
        // A little over the 20 MiB default; a valid-looking map document so only the size can refuse it.
        var big = "{\"version\":3,\"sources\":[],\"names\":[],\"mappings\":\"\",\"pad\":\""
            + new string('x', SymbolLimits.DefaultMaxUploadMb * 1024 * 1024) + "\"}";

        var response = await client.PutAsync(
            $"/api/projects/{_allowed}/versions/{version.Id}/symbols?file=app.min.js",
            new StringContent(big, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains(SymbolLimits.MaxUploadEnvVar, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(_artifacts.Saved);
    }

    [Theory]
    [InlineData("azp")]
    [InlineData("client_id")]
    [InlineData("appid")]
    public async Task Mapped_client_uploads_to_an_allowed_project(string clientIdClaim)
    {
        var version = _targets.AddVersion(_allowed);
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient, clientIdClaim));

        var response = await Upload(client, _allowed, version.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = Assert.Single(_artifacts.Saved);
        Assert.Equal(_allowed, saved.ProjectId);
        Assert.Equal(version.Id, saved.VersionId);
        Assert.Equal("app.min.js", saved.GeneratedFile);
    }

    [Fact]
    public async Task Mapped_client_is_forbidden_on_a_project_outside_its_mapping()
    {
        var version = _targets.AddVersion(_other);
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient));

        var response = await Upload(client, _other, version.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task Mapped_client_is_forbidden_on_an_unknown_project_rather_than_told_it_is_missing()
    {
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient));

        var response = await Upload(client, Guid.NewGuid(), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task Mapped_client_cannot_reach_another_projects_release_through_its_own_project()
    {
        // The route names the allowed project but the version belongs to another one: not found, nothing written.
        var foreign = _targets.AddVersion(_other);
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient));

        var response = await Upload(client, _allowed, foreign.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task Unmapped_client_is_forbidden()
    {
        var version = _targets.AddVersion(_allowed);
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(OtherClient));

        var response = await Upload(client, _allowed, version.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task Token_with_no_client_id_and_no_email_is_forbidden()
    {
        var version = _targets.AddVersion(_allowed);
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.MachineWithoutClientId());

        var response = await Upload(client, _allowed, version.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task No_mapping_configured_refuses_every_machine()
    {
        var version = _targets.AddVersion(_allowed);
        using var app = new JwtApiFactory(SymbolUploadClients.None, _targets, _artifacts);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient));

        var response = await Upload(client, _allowed, version.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Theory]
    [InlineData("wrong-audience")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-key")]
    public async Task Machine_token_not_from_the_configured_authority_and_audience_is_unauthenticated(string flaw)
    {
        var version = _targets.AddVersion(_allowed);
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(flaw switch
        {
            "wrong-audience" => TestTokens.Machine(CiClient, audience: "some-other-api"),
            "wrong-issuer" => TestTokens.Machine(CiClient, issuer: "https://elsewhere.test.invalid"),
            _ => TestTokens.Machine(CiClient, wrongKey: true),
        });

        var response = await Upload(client, _allowed, version.Id);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task Correctly_signed_but_expired_machine_token_is_unauthenticated()
    {
        // Same issuer, audience, key and a mapped client: the only flaw is that the token has lapsed.
        var version = _targets.AddVersion(_allowed);
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient, expired: true));

        var response = await Upload(client, _allowed, version.Id);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task Human_editor_upload_keeps_working()
    {
        var version = _targets.AddVersion(_other); // any project: humans are not scoped by the machine mapping
        using var app = Factory(humanRole: Role.Editor);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Human("editor@example.test"));

        var response = await Upload(client, _other, version.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(_artifacts.Saved);
    }

    [Fact]
    public async Task Human_viewer_upload_is_still_forbidden()
    {
        var version = _targets.AddVersion(_allowed);
        using var app = Factory(humanRole: Role.Viewer);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Human("viewer@example.test"));

        var response = await Upload(client, _allowed, version.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task Human_unknown_release_is_still_not_found()
    {
        using var app = Factory(humanRole: Role.Editor);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Human("editor@example.test"));

        var response = await Upload(client, _allowed, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task An_email_always_selects_the_human_path_even_with_a_mapped_authorized_party()
    {
        // A token that carries an email AND the mapped CI client as azp is a human: the admission list decides,
        // so an unlisted human gains nothing from the machine mapping.
        var version = _targets.AddVersion(_allowed);
        using var app = Factory(humansAllowlisted: false);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Human("stranger@example.test", azp: CiClient));

        var response = await Upload(client, _allowed, version.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task Upload_without_a_token_is_unauthenticated()
    {
        using var app = Factory();
        using var client = app.CreateClient();

        var response = await Upload(client, _allowed, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(CiClient)]
    [InlineData(OtherClient)]
    public async Task Machine_is_forbidden_on_every_other_api_endpoint(string clientId)
    {
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(clientId));

        var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api/", StringComparison.Ordinal) == true)
            .Where(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName != "UploadSourceMap")
            .ToList();
        Assert.True(endpoints.Count > 20, $"expected the whole /api surface, found {endpoints.Count} endpoints");

        var leaks = new List<string>();
        foreach (var endpoint in endpoints)
        {
            // Route the request into the client's own allowed project wherever a project id is taken, so the
            // only thing standing between the machine and the endpoint is the endpoint itself.
            var path = RouteParameter().Replace(endpoint.RoutePattern.RawText!, m =>
                m.Groups["name"].Value == "projectId" ? _allowed.ToString()
                : m.Groups["constraint"].Value.Contains("guid", StringComparison.Ordinal) ? Guid.NewGuid().ToString()
                // Numeric constraints need a number, or routing answers 404 before the endpoint is ever reached.
                : m.Groups["constraint"].Value.Contains("long", StringComparison.Ordinal)
                  || m.Groups["constraint"].Value.Contains("int", StringComparison.Ordinal) ? "1"
                : "x");
            foreach (var method in endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (method is "POST" or "PUT" or "PATCH")
                    request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                var response = await client.SendAsync(request);
                if (response.StatusCode != HttpStatusCode.Forbidden)
                    leaks.Add($"{method} {path} -> {(int)response.StatusCode}");
            }
        }

        Assert.Empty(leaks);
    }

    [Fact]
    public async Task Human_editor_still_reaches_the_rest_of_the_api()
    {
        // The admission change must not disturb humans: an admitted human still gets past admission.
        using var app = Factory(humanRole: Role.Editor);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Human("editor@example.test"));

        var response = await client.GetAsync($"/api/projects/{_allowed}/latency?start=0&end=1000");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [GeneratedRegex(@"\{(?<name>[^}:=?]+)(?<constraint>:[^}]*)?\}")]
    private static partial Regex RouteParameter();
}
