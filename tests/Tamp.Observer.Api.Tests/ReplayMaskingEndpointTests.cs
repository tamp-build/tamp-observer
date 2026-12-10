using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The replay masking floor end to end (TOBS-107), against a real database: the policy the recorder reads before it
/// records, and the front door refusing a sub-strict chunk under enforcement, for each way a project ends up enforcing
/// (its own override, the instance mode, a locked instance floor over a relaxing project). Tests that change the
/// instance settings restore the advisory default, because the collection shares one database.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class ReplayMaskingEndpointTests(PostgresApiFixture fx)
{
    private const string KeyHeader = "X-Tamp-Project-Key";

    private async Task<Project> ProjectAsync(EnforcementMode? mode)
    {
        var project = await fx.NewProjectAsync();
        if (mode is not null)
        {
            project.EnforcementMode = mode;
            await fx.StoreAsync(project);
        }
        return project;
    }

    private HttpClient Browser(Project project)
    {
        var browser = fx.Anonymous();
        browser.DefaultRequestHeaders.Add(KeyHeader, project.Key);
        return browser;
    }

    // Every chunk is for a triggered session and states the host's consent (ADR 0011), so masking is the only thing
    // that decides whether it is stored.
    private static object Chunk(string sessionId, string? level)
    {
        var attributes = new Dictionary<string, string> { [PostgresApiFixture.ReplayConsent.Key] = PostgresApiFixture.ReplayConsent.Value };
        if (level is not null)
            attributes["tamp.masking.level"] = level;
        return new { sessionId, startUrl = "/start", events = new object[] { new { n = 1 } }, attributes };
    }

    private async Task<HttpResponseMessage> PostAsync(HttpClient browser, Project project, string? level, string? sessionId = null)
    {
        sessionId ??= Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(project.Id, sessionId);
        return await browser.PostAsJsonAsync("/ingest/replay", Chunk(sessionId, level));
    }

    private async Task WithInstanceAsync(InstanceSettings instance, Func<Task> body)
    {
        try
        {
            await fx.StoreAsync(instance);
            await body();
        }
        finally
        {
            await fx.StoreAsync(new InstanceSettings());
        }
    }

    private async Task<List<ReplaySessionSummary>> SessionsAsync(Project project)
    {
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        return (await viewer.GetFromJsonAsync<List<ReplaySessionSummary>>($"/api/projects/{project.Id}/sessions"))!;
    }

    public static TheoryData<EnforcementMode, bool, EnforcementMode?, string, bool> Modes => new()
    {
        { EnforcementMode.Advisory, false, null, "inputs", false },
        { EnforcementMode.Advisory, false, EnforcementMode.Enforcing, "strict", true },
        { EnforcementMode.Enforcing, false, null, "strict", true },
        { EnforcementMode.Enforcing, false, EnforcementMode.Advisory, "inputs", false },
        { EnforcementMode.Enforcing, true, EnforcementMode.Advisory, "strict", true },
    };

    [Theory]
    [MemberData(nameof(Modes))]
    public async Task The_policy_states_the_projects_floor(
        EnforcementMode instanceMode, bool locked, EnforcementMode? projectMode, string floor, bool enforced)
    {
        var project = await ProjectAsync(projectMode);
        using var browser = Browser(project);

        await WithInstanceAsync(new InstanceSettings { EnforcementMode = instanceMode, Locked = locked }, async () =>
        {
            var response = await browser.GetAsync("/ingest/replay/policy");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new ReplayPolicyResponse(floor, enforced), await response.Content.ReadFromJsonAsync<ReplayPolicyResponse>());
        });
    }

    [Fact]
    public async Task The_policy_wire_shape_is_camel_case()
    {
        var project = await ProjectAsync(EnforcementMode.Enforcing);
        using var browser = Browser(project);

        var json = await browser.GetStringAsync("/ingest/replay/policy");

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("strict", doc.RootElement.GetProperty("minimumMaskingLevel").GetString());
        Assert.True(doc.RootElement.GetProperty("enforced").GetBoolean());
    }

    [Fact]
    public async Task The_policy_for_an_unknown_key_is_unauthorized()
    {
        using var browser = fx.Anonymous();
        browser.DefaultRequestHeaders.Add(KeyHeader, "no-such-key");

        var response = await browser.GetAsync("/ingest/replay/policy");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("inputs")]
    [InlineData("none")]
    [InlineData(null)]
    public async Task Advisory_accepts_any_masking_claim(string? level)
    {
        var project = await ProjectAsync(null);
        using var browser = Browser(project);

        var response = await PostAsync(browser, project, level);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Single(await SessionsAsync(project));
    }

    [Theory]
    [InlineData("default")]
    [InlineData("inputs")]
    [InlineData("none")]
    [InlineData(null)]
    public async Task An_enforcing_project_refuses_a_chunk_below_strict_and_stores_nothing(string? level)
    {
        var project = await ProjectAsync(EnforcementMode.Enforcing);
        using var browser = Browser(project);

        var response = await PostAsync(browser, project, level);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("strict", await response.Content.ReadAsStringAsync());
        Assert.Empty(await SessionsAsync(project));
    }

    [Fact]
    public async Task An_enforcing_project_accepts_a_strict_chunk()
    {
        var project = await ProjectAsync(EnforcementMode.Enforcing);
        using var browser = Browser(project);
        var sessionId = Guid.NewGuid().ToString();

        var response = await PostAsync(browser, project, "strict", sessionId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var row = Assert.Single(await SessionsAsync(project));
        Assert.Equal(sessionId, row.SessionId);
        Assert.Equal("strict", row.Attributes!["tamp.masking.level"]);
    }

    [Fact]
    public async Task A_locked_floor_refuses_sub_strict_even_for_a_project_that_relaxes_itself()
    {
        var project = await ProjectAsync(EnforcementMode.Advisory);
        using var browser = Browser(project);

        await WithInstanceAsync(new InstanceSettings { EnforcementMode = EnforcementMode.Enforcing, Locked = true }, async () =>
        {
            var refused = await PostAsync(browser, project, "default");
            var accepted = await PostAsync(browser, project, "strict");

            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        });

        // Unlocked again, the project's own advisory override applies and a sub-strict chunk is accepted.
        var relaxed = await PostAsync(browser, project, "default");
        Assert.Equal(HttpStatusCode.Accepted, relaxed.StatusCode);
        Assert.Equal(2, (await SessionsAsync(project)).Count);
    }
}
