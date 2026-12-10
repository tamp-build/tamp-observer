using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// Server-triggered, consented capture end to end (ADR 0011, TOBS-225), against a real database and the real blob
/// store: the recorder's pull directive (<c>GET /ingest/replay/policy?session=</c>), and the front door refusing a
/// chunk for a session the server did not flag, or one without the host's consent verdict, under every posture a
/// project can be in (advisory, its own enforcing override, a locked enforcing floor over a project that relaxes
/// itself). Every chunk here states strict masking, so masking is never the reason for a refusal. Tests that change
/// the instance settings restore the advisory default, because the collection shares one database.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class ReplayCaptureEndpointTests(PostgresApiFixture fx)
{
    private const string KeyHeader = "X-Tamp-Project-Key";

    public enum Posture { Advisory, ProjectEnforcing, LockedFloor }

    public static TheoryData<Posture> Postures => [Posture.Advisory, Posture.ProjectEnforcing, Posture.LockedFloor];

    private async Task<Project> ProjectAsync(Posture posture)
    {
        var project = await fx.NewProjectAsync();
        var mode = posture switch
        {
            Posture.ProjectEnforcing => EnforcementMode.Enforcing,
            // The locked floor overrides a project that relaxes itself.
            Posture.LockedFloor => EnforcementMode.Advisory,
            _ => (EnforcementMode?)null,
        };
        if (mode is not null)
        {
            project.EnforcementMode = mode;
            await fx.StoreAsync(project);
        }
        return project;
    }

    private async Task InPostureAsync(Posture posture, Func<Task> body)
    {
        if (posture != Posture.LockedFloor)
        {
            await body();
            return;
        }
        try
        {
            await fx.StoreAsync(new InstanceSettings { EnforcementMode = EnforcementMode.Enforcing, Locked = true });
            await body();
        }
        finally
        {
            await fx.StoreAsync(new InstanceSettings());
        }
    }

    private HttpClient Browser(Project project)
    {
        var browser = fx.Anonymous();
        browser.DefaultRequestHeaders.Add(KeyHeader, project.Key);
        return browser;
    }

    private static object Chunk(string sessionId, bool consent)
    {
        var attributes = new Dictionary<string, string> { ["tamp.masking.level"] = "strict" };
        if (consent)
            attributes[PostgresApiFixture.ReplayConsent.Key] = PostgresApiFixture.ReplayConsent.Value;
        return new { sessionId, startUrl = "/start", events = new object[] { new { n = 1 } }, attributes };
    }

    private async Task AssertNothingStoredAsync(Project project, string sessionId)
    {
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        Assert.Empty((await viewer.GetFromJsonAsync<List<ReplaySessionSummary>>($"/api/projects/{project.Id}/sessions"))!);
        Assert.Empty(await fx.Services.GetRequiredService<IReplayBlobStore>().ReadChunksAsync(project.Id, sessionId));
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string title)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(title, problem.RootElement.GetProperty("title").GetString());
    }

    [Theory]
    [MemberData(nameof(Postures))]
    public async Task A_chunk_for_a_session_the_server_did_not_trigger_is_refused_and_nothing_is_stored(Posture posture)
    {
        var project = await ProjectAsync(posture);
        using var browser = Browser(project);
        var sessionId = Guid.NewGuid().ToString();

        await InPostureAsync(posture, async () =>
            await AssertRefusedAsync(await browser.PostAsJsonAsync("/ingest/replay", Chunk(sessionId, consent: true)),
                "Replay session not triggered"));

        await AssertNothingStoredAsync(project, sessionId);
    }

    [Theory]
    [MemberData(nameof(Postures))]
    public async Task A_chunk_without_the_hosts_consent_is_refused_and_nothing_is_stored(Posture posture)
    {
        var project = await ProjectAsync(posture);
        using var browser = Browser(project);
        var sessionId = Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(project.Id, sessionId);

        await InPostureAsync(posture, async () =>
            await AssertRefusedAsync(await browser.PostAsJsonAsync("/ingest/replay", Chunk(sessionId, consent: false)),
                "Replay consent missing"));

        await AssertNothingStoredAsync(project, sessionId);
    }

    [Theory]
    [MemberData(nameof(Postures))]
    public async Task A_triggered_session_with_consent_is_stored_with_its_verdict(Posture posture)
    {
        var project = await ProjectAsync(posture);
        using var browser = Browser(project);
        var sessionId = Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(project.Id, sessionId);

        await InPostureAsync(posture, async () =>
            Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsJsonAsync("/ingest/replay", Chunk(sessionId, consent: true))).StatusCode));

        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        var row = Assert.Single((await viewer.GetFromJsonAsync<List<ReplaySessionSummary>>($"/api/projects/{project.Id}/sessions"))!);
        Assert.Equal(sessionId, row.SessionId);
        Assert.Equal("granted", row.Attributes!["tamp.replay.consent"]);
    }

    [Fact]
    public async Task A_trigger_under_another_project_does_not_open_this_ones_door()
    {
        var project = await ProjectAsync(Posture.Advisory);
        var other = await fx.NewProjectAsync();
        using var browser = Browser(project);
        var sessionId = Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(other.Id, sessionId);

        var directive = await browser.GetFromJsonAsync<ReplayPolicyResponse>($"/ingest/replay/policy?session={sessionId}");
        var response = await browser.PostAsJsonAsync("/ingest/replay", Chunk(sessionId, consent: true));

        Assert.False(directive!.Record);
        await AssertRefusedAsync(response, "Replay session not triggered");
        await AssertNothingStoredAsync(project, sessionId);
    }

    [Theory]
    [MemberData(nameof(Postures))]
    public async Task The_directive_says_record_only_once_the_session_is_triggered(Posture posture)
    {
        var project = await ProjectAsync(posture);
        using var browser = Browser(project);
        var sessionId = Guid.NewGuid().ToString();
        var enforced = posture != Posture.Advisory;
        var floor = enforced ? "strict" : "inputs";

        await InPostureAsync(posture, async () =>
        {
            var before = await browser.GetFromJsonAsync<ReplayPolicyResponse>($"/ingest/replay/policy?session={sessionId}");
            await fx.TriggerReplayAsync(project.Id, sessionId);
            var after = await browser.GetFromJsonAsync<ReplayPolicyResponse>($"/ingest/replay/policy?session={sessionId}");
            // Without a session the policy is only the floor: no directive.
            var floorOnly = await browser.GetFromJsonAsync<ReplayPolicyResponse>("/ingest/replay/policy");

            Assert.Equal(new ReplayPolicyResponse(floor, enforced, Record: false), before);
            Assert.Equal(new ReplayPolicyResponse(floor, enforced, Record: true), after);
            Assert.Equal(new ReplayPolicyResponse(floor, enforced, Record: false), floorOnly);
        });
    }

    [Fact]
    public async Task The_directive_wire_shape_is_camel_case()
    {
        var project = await ProjectAsync(Posture.Advisory);
        using var browser = Browser(project);
        var sessionId = Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(project.Id, sessionId);

        using var doc = JsonDocument.Parse(await browser.GetStringAsync($"/ingest/replay/policy?session={sessionId}"));

        Assert.True(doc.RootElement.GetProperty("record").GetBoolean());
    }
}
