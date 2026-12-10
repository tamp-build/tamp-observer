using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The operator's manual capture trigger (TOBS-230), in the fast lane: the request endpoint's authorization (Editor+
/// asks, every role reads), an unknown project, a malformed session id, the idempotent re-request and the renewal of an
/// expired one, all against an in-memory flag store and a fixed clock; plus the lifetime setting, the decision rule and
/// the front door's reading of a flag's lifetime.
/// </summary>
public sealed class ReplayCaptureRequestTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static string Recording(string sessionId, Guid? project = null) =>
        $"/api/projects/{project ?? Project}/sessions/{sessionId}/recording";

    private static async Task<RecordingRequestView> ViewAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RecordingRequestView>())!;
    }

    // ----- the endpoint -----

    [Fact]
    public async Task An_editor_requests_recording_and_the_request_records_who_and_when()
    {
        using var app = new ApiFactory(role: Role.Editor);
        using var client = app.CreateAuthedClient("lead");
        var session = Guid.NewGuid().ToString();

        var response = await client.PostAsync(Recording(session), null);

        var view = await ViewAsync(response, HttpStatusCode.Created);
        Assert.Equal(new Uri($"/api/projects/{Project}/sessions/{session}/recording", UriKind.Relative), response.Headers.Location);
        var now = app.Clock.GetUtcNow();
        Assert.Equal(new RecordingRequestView(session, "requested", now, "lead@test.local",
            now.AddMinutes(ReplayCaptureTriggerSettings.DefaultMinutes), null, ReplayCaptureRequests.ManualReason), view);
        var stored = Assert.Single(app.Triggers.Saved);
        Assert.Equal((Project, session, "lead@test.local"), (stored.ProjectId, stored.SessionId, stored.RequestedBy));
        Assert.Equal(ReplayCaptureTrigger.IdFor(Project, session), stored.Id);
    }

    [Fact]
    public async Task An_admin_may_request_and_a_viewer_may_only_read()
    {
        var session = Guid.NewGuid().ToString();
        using (var admin = new ApiFactory(role: Role.Admin))
        using (var client = admin.CreateAuthedClient())
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(Recording(session), null)).StatusCode);

        using var app = new ApiFactory(role: Role.Viewer);
        using var viewer = app.CreateAuthedClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(Recording(session), null)).StatusCode);
        Assert.Empty(app.Triggers.Saved);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync(Recording(session))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/projects/{Project}/recording-requests")).StatusCode);
    }

    [Fact]
    public async Task An_anonymous_or_unadmitted_caller_is_refused()
    {
        var session = Guid.NewGuid().ToString();
        using (var app = new ApiFactory())
        using (var anonymous = app.CreateClient())
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(Recording(session), null)).StatusCode);

        using var unadmitted = new ApiFactory(allowlisted: false);
        using var client = unadmitted.CreateAuthedClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(Recording(session), null)).StatusCode);
        Assert.Empty(unadmitted.Triggers.Saved);
    }

    [Fact]
    public async Task A_request_for_an_unknown_project_is_not_found_and_writes_nothing()
    {
        using var app = new ApiFactory(role: Role.Editor);
        app.Projects.Missing.Add(Project);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsync(Recording(Guid.NewGuid().ToString()), null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(ProjectScope.NotFoundTitle, problem.RootElement.GetProperty("title").GetString());
        Assert.Empty(app.Triggers.Saved);
    }

    [Theory]
    [InlineData("not-a-uuid")]
    [InlineData("12345")]
    public async Task A_session_id_that_is_not_a_uuid_is_a_validation_problem_naming_it(string session)
    {
        using var app = new ApiFactory(role: Role.Editor);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsync(Recording(session), null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty(ReplayCaptureRequests.SessionIdField, out _));
        Assert.Empty(app.Triggers.Saved);
    }

    [Fact]
    public async Task A_pasted_session_id_in_another_form_is_requested_as_the_browser_sends_it()
    {
        using var app = new ApiFactory(role: Role.Editor);
        using var client = app.CreateAuthedClient();
        var session = Guid.NewGuid();

        var view = await ViewAsync(await client.PostAsync(Recording(session.ToString("D").ToUpperInvariant()), null), HttpStatusCode.Created);

        Assert.Equal(session.ToString("D"), view.SessionId);
        Assert.Equal(session.ToString("D"), Assert.Single(app.Triggers.Saved).SessionId);
    }

    [Fact]
    public async Task Requesting_again_while_open_or_recording_returns_the_standing_request_unchanged()
    {
        using var app = new ApiFactory(role: Role.Editor);
        using var first = app.CreateAuthedClient("first");
        using var second = app.CreateAuthedClient("second");
        var session = Guid.NewGuid().ToString();
        var made = await ViewAsync(await first.PostAsync(Recording(session), null), HttpStatusCode.Created);

        app.Clock.Advance(TimeSpan.FromMinutes(10));
        var again = await ViewAsync(await second.PostAsync(Recording(session), null), HttpStatusCode.OK);

        Assert.Equal(made, again);
        Assert.Single(app.Triggers.Saved);

        // Once recording, still unchanged, even past the request's expiry.
        Assert.Single(app.Triggers.Saved)!.RecordingStartedAtUtc = app.Clock.GetUtcNow();
        app.Clock.Advance(TimeSpan.FromHours(2));
        var recording = await ViewAsync(await second.PostAsync(Recording(session), null), HttpStatusCode.OK);
        Assert.Equal("recording", recording.State);
        Assert.Equal("first@test.local", recording.RequestedBy);
        Assert.Single(app.Triggers.Saved);
    }

    [Fact]
    public async Task An_expired_request_reads_expired_and_requesting_again_renews_it_for_the_new_caller()
    {
        using var app = new ApiFactory(role: Role.Editor);
        using var first = app.CreateAuthedClient("first");
        using var second = app.CreateAuthedClient("second");
        var session = Guid.NewGuid().ToString();
        await first.PostAsync(Recording(session), null);

        app.Clock.Advance(TimeSpan.FromMinutes(ReplayCaptureTriggerSettings.DefaultMinutes));
        Assert.Equal("expired", (await first.GetFromJsonAsync<RecordingRequestView>(Recording(session)))!.State);
        var renewed = await ViewAsync(await second.PostAsync(Recording(session), null), HttpStatusCode.Created);

        var now = app.Clock.GetUtcNow();
        Assert.Equal(("requested", "second@test.local", now, now.AddMinutes(ReplayCaptureTriggerSettings.DefaultMinutes)),
            (renewed.State, renewed.RequestedBy, renewed.RequestedAtUtc, renewed.ExpiresAtUtc));
        Assert.Equal(2, app.Triggers.Saved.Count);
        Assert.Equal(app.Triggers.Saved[0].Id, app.Triggers.Saved[1].Id);
    }

    [Fact]
    public async Task The_lifetime_setting_decides_when_a_request_expires()
    {
        using var app = new ApiFactory(role: Role.Editor,
            settings: new Dictionary<string, string> { [ReplayCaptureTriggerSettings.LifetimeKey] = "5" });
        using var client = app.CreateAuthedClient();

        var view = await ViewAsync(await client.PostAsync(Recording(Guid.NewGuid().ToString()), null), HttpStatusCode.Created);

        Assert.Equal(app.Clock.GetUtcNow().AddMinutes(5), view.ExpiresAtUtc);
    }

    [Fact]
    public async Task The_project_list_shows_each_request_with_its_state_newest_first()
    {
        using var app = new ApiFactory(role: Role.Editor);
        using var client = app.CreateAuthedClient();
        var old = Guid.NewGuid().ToString();
        var fresh = Guid.NewGuid().ToString();
        await client.PostAsync(Recording(old), null);
        app.Clock.Advance(TimeSpan.FromMinutes(ReplayCaptureTriggerSettings.DefaultMinutes - 1));
        await client.PostAsync(Recording(fresh), null);
        await client.PostAsync(Recording(Guid.NewGuid().ToString(), Guid.NewGuid()), null); // another project
        app.Clock.Advance(TimeSpan.FromMinutes(2));

        var list = await client.GetFromJsonAsync<List<RecordingRequestView>>($"/api/projects/{Project}/recording-requests");

        Assert.Equal([(fresh, "requested"), (old, "expired")], list!.Select(v => (v.SessionId, v.State)).ToList());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/projects/{Project}/recording-requests?limit=0")).StatusCode);
    }

    // ----- the setting, the rule, the front door -----

    [Theory]
    [InlineData(null, ReplayCaptureTriggerSettings.DefaultMinutes)]
    [InlineData("", ReplayCaptureTriggerSettings.DefaultMinutes)]
    [InlineData("15", 15)]
    [InlineData(" 90 ", 90)]
    [InlineData("10080", 10080)]
    [InlineData("0", ReplayCaptureTriggerSettings.DefaultMinutes)]
    [InlineData("10081", ReplayCaptureTriggerSettings.DefaultMinutes)]
    [InlineData("-5", ReplayCaptureTriggerSettings.DefaultMinutes)]
    [InlineData("1.5", ReplayCaptureTriggerSettings.DefaultMinutes)]
    [InlineData("soon", ReplayCaptureTriggerSettings.DefaultMinutes)]
    public void The_lifetime_reads_whole_minutes_in_range_and_falls_back_to_the_default(string? raw, int minutes)
    {
        var settings = ReplayCaptureTriggerSettings.From(key => key == ReplayCaptureTriggerSettings.LifetimeKey ? raw : null);

        Assert.Equal(TimeSpan.FromMinutes(minutes), settings.Lifetime);
    }

    [Fact]
    public void Deciding_a_request_makes_a_new_flag_only_when_there_is_none_or_it_expired()
    {
        var session = Guid.NewGuid().ToString();
        var life = TimeSpan.FromMinutes(30);

        var made = ReplayCaptureRequests.Decide(null, Project, session, "a@x", life, Now)!;
        Assert.Equal((ReplayCaptureTrigger.IdFor(Project, session), Now, Now + life, "a@x", (DateTimeOffset?)null),
            (made.Id, made.TriggeredAtUtc, made.ExpiresAtUtc, made.RequestedBy, made.RecordingStartedAtUtc));

        Assert.Null(ReplayCaptureRequests.Decide(made, Project, session, "b@x", life, Now.AddMinutes(29)));
        made.RecordingStartedAtUtc = Now.AddMinutes(1);
        Assert.Null(ReplayCaptureRequests.Decide(made, Project, session, "b@x", life, Now.AddDays(3)));

        // An expired flag keeps its document (an older one may carry any id) and becomes the new caller's request.
        var expired = new ReplayCaptureTrigger
        {
            Id = Guid.NewGuid(), ProjectId = Project, SessionId = session, ExpiresAtUtc = Now.AddMinutes(-1), RequestedBy = "a@x",
        };
        var renewed = ReplayCaptureRequests.Decide(expired, Project, session, "b@x", life, Now)!;
        Assert.Equal((expired.Id, "b@x", Now + life), (renewed.Id, renewed.RequestedBy, renewed.ExpiresAtUtc));
    }

    [Fact]
    public void Session_ids_normalize_to_the_lowercase_hyphenated_form_the_browser_mints()
    {
        var id = Guid.NewGuid();

        Assert.Equal(id.ToString("D"), ReplayCaptureRequests.NormalizeSessionId(id.ToString("D").ToUpperInvariant()));
        Assert.Equal(id.ToString("D"), ReplayCaptureRequests.NormalizeSessionId(id.ToString("B")));
        Assert.Equal(id.ToString("D"), ReplayCaptureRequests.NormalizeSessionId($" {id} "));
        Assert.Null(ReplayCaptureRequests.NormalizeSessionId("nope"));
        Assert.Null(ReplayCaptureRequests.NormalizeSessionId(null));
    }

    [Fact]
    public void The_directive_honours_the_lifetime_and_the_front_door_keeps_a_recording_that_began_in_it()
    {
        var project = new Project { Id = Project, Key = "k", Name = "p" };
        var gate = new EnforcementGate(EnforcementMode.Advisory);
        ReplayFrontDoor Door(ReplayCaptureTrigger? t) => new(project, gate, t);
        var open = new ReplayCaptureTrigger { ProjectId = Project, SessionId = "s", ExpiresAtUtc = Now.AddMinutes(1) };
        var closed = new ReplayCaptureTrigger { ProjectId = Project, SessionId = "s", ExpiresAtUtc = Now };
        var begun = new ReplayCaptureTrigger { ProjectId = Project, SessionId = "s", ExpiresAtUtc = Now, RecordingStartedAtUtc = Now.AddMinutes(-5) };

        Assert.Equal((false, false), (Door(null).Directs(Now), Door(null).Admits(Now)));
        Assert.Equal((true, true), (Door(open).Directs(Now), Door(open).Admits(Now)));
        Assert.Equal((false, false), (Door(closed).Directs(Now), Door(closed).Admits(Now)));
        // A closed flag asks no browser to start, but a recording already streaming under it is not cut off.
        Assert.Equal((false, true), (Door(begun).Directs(Now), Door(begun).Admits(Now)));
    }
}
