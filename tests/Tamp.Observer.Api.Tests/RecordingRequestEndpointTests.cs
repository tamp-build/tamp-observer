using System.Net;
using System.Net.Http.Json;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The operator's manual capture trigger end to end (TOBS-230), against a real database, the real admission list and
/// the real blob store: an Editor asks for a session, the recorder's directive turns to record, a consented chunk is
/// stored and the request reads as recording. Authorization and the unknown-project 404 go through the real project
/// directory, a repeated request writes no second flag, and a flag past its lifetime starts nothing (the directive and
/// the front door both honour it) while a recording that began inside it keeps being stored.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class RecordingRequestEndpointTests(PostgresApiFixture fx)
{
    private const string KeyHeader = "X-Tamp-Project-Key";

    private static string Recording(Guid project, string session) => $"/api/projects/{project}/sessions/{session}/recording";

    private HttpClient Browser(Project project)
    {
        var browser = fx.Anonymous();
        browser.DefaultRequestHeaders.Add(KeyHeader, project.Key);
        return browser;
    }

    private static object Chunk(string sessionId) => new
    {
        sessionId,
        startUrl = "/start",
        events = new object[] { new { type = 3, timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() } },
        attributes = new Dictionary<string, string> { [PostgresApiFixture.ReplayConsent.Key] = PostgresApiFixture.ReplayConsent.Value },
    };

    private static async Task<bool> DirectiveAsync(HttpClient browser, string session) =>
        (await browser.GetFromJsonAsync<ReplayPolicyResponse>($"/ingest/replay/policy?session={session}"))!.Record;

    private async Task<IReadOnlyList<ReplayCaptureTrigger>> FlagsAsync(Guid project)
    {
        await using var q = fx.Docs.QuerySession();
        return await q.Query<ReplayCaptureTrigger>().Where(t => t.ProjectId == project).ToListAsync();
    }

    [Fact]
    public async Task An_editors_request_turns_the_directive_to_record_and_the_consented_session_is_stored_and_reads_recording()
    {
        var project = await fx.NewProjectAsync();
        using var editor = fx.As(PostgresApiFixture.EditorEmail);
        using var browser = Browser(project);
        var session = Guid.NewGuid().ToString();
        Assert.False(await DirectiveAsync(browser, session));

        var requested = await editor.PostAsync(Recording(project.Id, session), null);

        Assert.Equal(HttpStatusCode.Created, requested.StatusCode);
        var view = (await requested.Content.ReadFromJsonAsync<RecordingRequestView>())!;
        Assert.Equal(("requested", PostgresApiFixture.EditorEmail, (DateTimeOffset?)null), (view.State, view.RequestedBy, view.RecordingStartedAtUtc));
        Assert.Equal(TimeSpan.FromMinutes(ReplayCaptureTriggerSettings.DefaultMinutes), view.ExpiresAtUtc - view.RequestedAtUtc);
        Assert.True(await DirectiveAsync(browser, session));

        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsJsonAsync("/ingest/replay", Chunk(session))).StatusCode);

        var after = await editor.GetFromJsonAsync<RecordingRequestView>(Recording(project.Id, session));
        Assert.Equal("recording", after!.State);
        Assert.NotNull(after.RecordingStartedAtUtc);
        var listed = Assert.Single((await editor.GetFromJsonAsync<List<RecordingRequestView>>($"/api/projects/{project.Id}/recording-requests"))!);
        Assert.Equal((session, "recording"), (listed.SessionId, listed.State));
        Assert.Single(await fx.Services.GetRequiredService<IReplayBlobStore>().ReadChunksAsync(project.Id, session));
    }

    [Fact]
    public async Task A_viewer_cannot_request_recording_and_nothing_is_flagged()
    {
        var project = await fx.NewProjectAsync();
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        var session = Guid.NewGuid().ToString();

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(Recording(project.Id, session), null)).StatusCode);

        Assert.Empty(await FlagsAsync(project.Id));
        using var browser = Browser(project);
        Assert.False(await DirectiveAsync(browser, session));
    }

    [Fact]
    public async Task A_request_for_a_project_that_does_not_exist_is_not_found()
    {
        using var admin = fx.As(PostgresApiFixture.AdminEmail);
        var missing = Guid.NewGuid();

        var response = await admin.PostAsync(Recording(missing, Guid.NewGuid().ToString()), null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await FlagsAsync(missing));
    }

    [Fact]
    public async Task Requesting_again_returns_the_standing_request_and_keeps_one_flag()
    {
        var project = await fx.NewProjectAsync();
        using var editor = fx.As(PostgresApiFixture.EditorEmail);
        using var admin = fx.As(PostgresApiFixture.AdminEmail);
        var session = Guid.NewGuid().ToString();

        var first = await editor.PostAsync(Recording(project.Id, session), null);
        var second = await admin.PostAsync(Recording(project.Id, session), null);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (first.StatusCode, second.StatusCode));
        var made = await first.Content.ReadFromJsonAsync<RecordingRequestView>();
        var again = await second.Content.ReadFromJsonAsync<RecordingRequestView>();
        Assert.Equal(made!.ExpiresAtUtc.ToUnixTimeMilliseconds(), again!.ExpiresAtUtc.ToUnixTimeMilliseconds());
        Assert.Equal(PostgresApiFixture.EditorEmail, again.RequestedBy);
        var flag = Assert.Single(await FlagsAsync(project.Id));
        Assert.Equal(ReplayCaptureTrigger.IdFor(project.Id, session), flag.Id);
    }

    [Fact]
    public async Task A_flag_past_its_lifetime_starts_nothing_until_it_is_requested_again()
    {
        var project = await fx.NewProjectAsync();
        using var browser = Browser(project);
        using var editor = fx.As(PostgresApiFixture.EditorEmail);
        var session = Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(project.Id, session, expiresAtUtc: DateTimeOffset.UtcNow.AddMinutes(-1));

        Assert.False(await DirectiveAsync(browser, session));
        var refused = await browser.PostAsJsonAsync("/ingest/replay", Chunk(session));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Empty(await fx.Services.GetRequiredService<IReplayBlobStore>().ReadChunksAsync(project.Id, session));
        Assert.Equal("expired", (await editor.GetFromJsonAsync<RecordingRequestView>(Recording(project.Id, session)))!.State);

        Assert.Equal(HttpStatusCode.Created, (await editor.PostAsync(Recording(project.Id, session), null)).StatusCode);

        Assert.True(await DirectiveAsync(browser, session));
        Assert.Single(await FlagsAsync(project.Id));
    }

    [Fact]
    public async Task A_recording_that_began_inside_the_lifetime_keeps_being_stored_after_it()
    {
        var project = await fx.NewProjectAsync();
        using var browser = Browser(project);
        var session = Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(project.Id, session);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsJsonAsync("/ingest/replay", Chunk(session))).StatusCode);

        // The flag closes while the recording streams.
        var flag = Assert.Single(await FlagsAsync(project.Id));
        Assert.NotNull(flag.RecordingStartedAtUtc);
        flag.ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
        await fx.StoreAsync(flag);

        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsJsonAsync("/ingest/replay", Chunk(session))).StatusCode);
        // No browser is told to start under it any more.
        Assert.False(await DirectiveAsync(browser, session));
        Assert.Equal(2, (await fx.Services.GetRequiredService<IReplayBlobStore>().ReadChunksAsync(project.Id, session)).Count);
    }
}
