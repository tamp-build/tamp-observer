using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The endpoints that read and write Postgres directly (Marten documents), against a real database: the project
/// reference data the UI resolves ids against, issue counts and triage, the enforcement posture, the channels
/// admin surface, the admission list, and the replay front door through to the player.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class PostgresEndpointTests(PostgresApiFixture fx)
{
    [Fact]
    public async Task An_identity_off_the_admission_list_is_refused()
    {
        using var client = fx.As("stranger@int.test");

        var response = await client.GetAsync("/api/projects");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Projects_are_listed_by_name()
    {
        var prefix = Guid.NewGuid().ToString("N")[..6];
        var b = await fx.NewProjectAsync($"{prefix}-b");
        var a = await fx.NewProjectAsync($"{prefix}-a");
        using var client = fx.As(PostgresApiFixture.ViewerEmail);

        var projects = await client.GetFromJsonAsync<List<ProjectSummary>>("/api/projects");

        var mine = projects!.Where(p => p.Name.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        Assert.Equal([new ProjectSummary(a.Id, a.Key, a.Name), new ProjectSummary(b.Id, b.Key, b.Name)], mine);
    }

    [Fact]
    public async Task Reference_data_is_scoped_to_the_project()
    {
        var project = await fx.NewProjectAsync();
        var other = await fx.NewProjectAsync();
        var api = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "api", Namespace = "backend" };
        var web = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "web" };
        await fx.StoreAsync(
            web, api,
            new Service { Id = Guid.NewGuid(), ProjectId = other.Id, ServiceName = "elsewhere" },
            new DeploymentEnvironment { Id = Guid.NewGuid(), ProjectId = project.Id, Name = "staging" },
            new DeploymentEnvironment { Id = Guid.NewGuid(), ProjectId = project.Id, Name = "prod" },
            new DeploymentEnvironment { Id = Guid.NewGuid(), ProjectId = other.Id, Name = "elsewhere" },
            new ServiceVersion { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = api.Id, VersionString = "1.0.0", Sequence = 1 },
            new ServiceVersion { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = api.Id, VersionString = "1.1.0", Sequence = 2 },
            new ServiceVersion { Id = Guid.NewGuid(), ProjectId = other.Id, ServiceId = Guid.NewGuid(), VersionString = "9", Sequence = 9 });
        using var client = fx.As(PostgresApiFixture.ViewerEmail);

        var services = await client.GetFromJsonAsync<List<ServiceSummary>>($"/api/projects/{project.Id}/services");
        var envs = await client.GetFromJsonAsync<List<EnvironmentSummary>>($"/api/projects/{project.Id}/environments");
        var versions = await client.GetFromJsonAsync<List<VersionSummary>>($"/api/projects/{project.Id}/versions");

        Assert.Equal([new ServiceSummary(api.Id, "api", "backend"), new ServiceSummary(web.Id, "web", null)], services);
        Assert.Equal(["prod", "staging"], envs!.Select(e => e.Name));
        Assert.Equal(["1.1.0", "1.0.0"], versions!.Select(v => v.VersionString));
        Assert.All(versions!, v => Assert.Equal(api.Id, v.ServiceId));
    }

    [Fact]
    public async Task The_releases_rail_reads_only_what_it_shows_and_matches_the_whole_catalog()
    {
        // TOBS-176: the rail picks its versions in the database and reads only their Services and the Issues they
        // count. The answer must be the one the whole catalog gives, so it is compared with the rail built from every
        // version, Service and Issue of the project, as the endpoint used to read them.
        var project = await fx.NewProjectAsync();
        var other = await fx.NewProjectAsync();
        var api = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "api" };
        var web = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "web" };
        var idle = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "idle" };
        var t0 = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        ServiceVersion Version(Service svc, long seq, int day, bool synthetic = false) => new()
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = svc.Id, VersionString = $"{svc.ServiceName}-{seq}",
            Sequence = seq, IsSynthetic = synthetic, FirstSeenAtUtc = t0.AddDays(day).AddTicks(seq),
        };
        Issue On(Service svc, IssueStatus status, long firstSeen, long? resolvedIn = null, params long[] affected) => new()
        {
            Id = Guid.NewGuid(), ProjectId = svc.ProjectId, ServiceId = svc.Id, Fingerprint = Guid.NewGuid().ToString("N"),
            Title = "Boom", Status = status, FirstSeenAtUtc = t0, LastSeenAtUtc = t0, FirstSeenVersionSequence = firstSeen,
            ResolvedInVersionSequence = resolvedIn, AffectedVersionSequences = [.. affected],
        };
        await fx.StoreAsync(
            api, web, idle,
            Version(idle, 1, 0),
            Version(api, 1, 1), Version(api, 2, 2), Version(web, 1, 3), Version(api, 3, 4), Version(web, 2, 5),
            Version(api, 4, 6), Version(web, 3, 7), Version(api, 5, 8),
            Version(api, 6, 9, synthetic: true), // newest, but never on the rail
            On(api, IssueStatus.Unresolved, firstSeen: 5),
            On(api, IssueStatus.Unresolved, firstSeen: 5),
            On(api, IssueStatus.Unresolved, firstSeen: 1),
            On(web, IssueStatus.Unresolved, firstSeen: 3),             // web's 3, not api's
            On(api, IssueStatus.Resolved, firstSeen: 1, resolvedIn: 4),
            On(api, IssueStatus.Ignored, firstSeen: 1, resolvedIn: 4),   // not resolved: counts nowhere but first seen
            On(api, IssueStatus.Regressed, firstSeen: 1, resolvedIn: 2, 1, 2, 4, 5), // regressed in api 4
            On(web, IssueStatus.Regressed, firstSeen: 1, resolvedIn: 1, 1, 3),       // regressed in web 3
            On(idle, IssueStatus.Unresolved, firstSeen: 1),
            new Issue
            {
                Id = Guid.NewGuid(), ProjectId = other.Id, ServiceId = api.Id, Fingerprint = "elsewhere", Title = "Boom",
                FirstSeenVersionSequence = 5, FirstSeenAtUtc = t0, LastSeenAtUtc = t0,
            });

        await using var q = fx.Docs.QuerySession();
        var versions = await q.Query<ServiceVersion>().Where(v => v.ProjectId == project.Id).ToListAsync();
        var services = await q.Query<Service>().Where(s => s.ProjectId == project.Id).ToListAsync();
        var issues = await q.Query<Issue>().Where(i => i.ProjectId == project.Id).ToListAsync();
        var store = fx.Services.GetRequiredService<IObservabilityStore>();
        using var client = fx.As(PostgresApiFixture.ViewerEmail);

        foreach (var (query, limit) in new[] { ("", 5), ("?limit=1", 1), ("?limit=3", 3), ("?limit=50", 50), ("?limit=500", 500) })
        {
            var expected = await OverviewReads.ReleasesAsync(
                project.Id, versions, services, issues, store, DateTimeOffset.UtcNow, TimeSpan.FromHours(6), limit);
            var rail = await client.GetFromJsonAsync<List<ReleaseView>>($"/api/projects/{project.Id}/releases{query}");
            Assert.Equal(expected, rail);
        }

        // Not vacuous: the full rail shows every real version, newest first, with each kind of count.
        var full = (await client.GetFromJsonAsync<List<ReleaseView>>($"/api/projects/{project.Id}/releases?limit=50"))!;
        Assert.Equal(
            ["api-5", "web-3", "api-4", "web-2", "api-3", "web-1", "api-2", "api-1", "idle-1"],
            full.Select(r => r.Version));
        var byVersion = full.ToDictionary(r => r.Version);
        Assert.Equal((2, 0, 0), (byVersion["api-5"].NewIssues, byVersion["api-5"].RegressedIssues, byVersion["api-5"].ResolvedIssues));
        Assert.Equal((0, 1, 1), (byVersion["api-4"].NewIssues, byVersion["api-4"].RegressedIssues, byVersion["api-4"].ResolvedIssues));
        Assert.Equal((1, 1, 0), (byVersion["web-3"].NewIssues, byVersion["web-3"].RegressedIssues, byVersion["web-3"].ResolvedIssues));
        Assert.Equal(4, byVersion["api-1"].NewIssues);
        Assert.Equal("api", byVersion["api-5"].ServiceName);
    }

    [Fact]
    public async Task Issue_counts_tally_each_status_for_the_project_only()
    {
        var project = await fx.NewProjectAsync();
        var other = await fx.NewProjectAsync();
        await fx.StoreAsync(
            NewIssue(project.Id, IssueStatus.Unresolved), NewIssue(project.Id, IssueStatus.Unresolved),
            NewIssue(project.Id, IssueStatus.Regressed), NewIssue(project.Id, IssueStatus.Resolved),
            NewIssue(project.Id, IssueStatus.Ignored), NewIssue(other.Id, IssueStatus.Unresolved));
        using var client = fx.As(PostgresApiFixture.ViewerEmail);

        var counts = await client.GetFromJsonAsync<IssueCounts>($"/api/projects/{project.Id}/issues/counts");

        Assert.Equal(new IssueCounts(2, 1, 1, 1, 5), counts);
    }

    [Fact]
    public async Task Issue_list_carries_the_version_strings_not_just_the_sequences()
    {
        // TOBS-147: the list showed "1 -> 2" and "since v1" where the release is 1.2.0 and 1.3.0.
        var project = await fx.NewProjectAsync();
        var issue = NewIssue(project.Id, IssueStatus.Unresolved);
        issue.FirstSeenVersionSequence = 1;
        issue.LastSeenVersionSequence = 2;
        ServiceVersion Version(long seq, string text) => new()
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = issue.ServiceId, Sequence = seq, VersionString = text,
            FirstSeenAtUtc = DateTimeOffset.UtcNow,
        };
        await fx.StoreAsync(issue, Version(1, "1.2.0"), Version(2, "1.3.0"));
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        var listed = await viewer.GetFromJsonAsync<List<IssueListItem>>($"/api/projects/{project.Id}/issues");

        var item = Assert.Single(listed!);
        Assert.Equal((1L, 2L, "1.2.0", "1.3.0"), (item.FirstSeenVersionSequence, item.LastSeenVersionSequence, item.FirstSeenVersion, item.LastSeenVersion));
        Assert.Null(item.ResolvedInVersion);
    }

    [Fact]
    public async Task Triage_persists_the_status_and_defaults_the_resolved_version()
    {
        var project = await fx.NewProjectAsync();
        var issue = NewIssue(project.Id, IssueStatus.Unresolved);
        issue.LastSeenVersionSequence = 4;
        await fx.StoreAsync(issue);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        using var editor = fx.As(PostgresApiFixture.EditorEmail);
        var url = $"/api/projects/{project.Id}/issues/{issue.Id}/status";

        var refused = await viewer.PostAsJsonAsync(url, new IssueStatusRequest("resolved", null));
        var resolved = await editor.PostAsJsonAsync(url, new IssueStatusRequest("resolved", null));
        var afterResolve = await editor.GetFromJsonAsync<Issue>($"/api/projects/{project.Id}/issues/{issue.Id}");
        var listed = await editor.GetFromJsonAsync<List<Issue>>($"/api/projects/{project.Id}/issues?status=resolved");
        var reopened = await editor.PostAsJsonAsync(url, new IssueStatusRequest("unresolved", null));
        var afterReopen = await editor.GetFromJsonAsync<Issue>($"/api/projects/{project.Id}/issues/{issue.Id}");
        var wrongProject = await editor.PostAsJsonAsync(
            $"/api/projects/{Guid.NewGuid()}/issues/{issue.Id}/status", new IssueStatusRequest("ignored", null));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, resolved.StatusCode);
        Assert.Equal(IssueStatus.Resolved, afterResolve!.Status);
        Assert.Equal(4, afterResolve.ResolvedInVersionSequence);
        Assert.Equal(issue.Id, Assert.Single(listed!).Id);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
        Assert.Equal(IssueStatus.Unresolved, afterReopen!.Status);
        Assert.Null(afterReopen.ResolvedInVersionSequence);
        Assert.Equal(HttpStatusCode.NotFound, wrongProject.StatusCode);
    }

    [Fact]
    public async Task Area_query_matches_triage_tags_and_falls_back_to_the_service_namespace()
    {
        var project = await fx.NewProjectAsync();
        var billingSvc = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "ledger", Namespace = "billing" };
        var otherSvc = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "gateway", Namespace = "edge" };
        var taggedElsewhere = OnService(NewIssue(project.Id, IssueStatus.Unresolved), otherSvc.Id);
        var untaggedInNamespace = OnService(NewIssue(project.Id, IssueStatus.Unresolved), billingSvc.Id);
        var retaggedOutOfNamespace = OnService(NewIssue(project.Id, IssueStatus.Unresolved), billingSvc.Id);
        var unrelated = OnService(NewIssue(project.Id, IssueStatus.Unresolved), otherSvc.Id);
        await fx.StoreAsync(billingSvc, otherSvc, taggedElsewhere, untaggedInNamespace, retaggedOutOfNamespace, unrelated);
        using var editor = fx.As(PostgresApiFixture.EditorEmail);
        var areas = $"/api/projects/{project.Id}/areas";
        var billing = await (await editor.PostAsJsonAsync(areas, new CreateAreaRequest("billing"))).Content.ReadFromJsonAsync<AreaView>();
        var payments = await (await editor.PostAsJsonAsync(areas, new CreateAreaRequest("payments"))).Content.ReadFromJsonAsync<AreaView>();
        Assert.Equal(HttpStatusCode.OK, (await editor.PutAsync(
            $"/api/projects/{project.Id}/issues/{taggedElsewhere.Id}/areas/{billing!.Id}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await editor.PutAsync(
            $"/api/projects/{project.Id}/issues/{retaggedOutOfNamespace.Id}/areas/{payments!.Id}", null)).StatusCode);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        async Task<List<Guid>> Ids(string q) =>
            (await viewer.GetFromJsonAsync<List<Issue>>($"/api/projects/{project.Id}/issues?q={Uri.EscapeDataString(q)}"))!
                .Select(i => i.Id).Order().ToList();
        static List<Guid> Expect(params Issue[] issues) => issues.Select(i => i.Id).Order().ToList();

        // Tagged billing on a service in another namespace: in. Untagged on a billing-namespace service: in through the
        // fallback. Tagged payments on a billing-namespace service: out, its tag speaks for it.
        Assert.Equal(Expect(taggedElsewhere, untaggedInNamespace), await Ids("area:billing"));
        Assert.Equal(Expect(retaggedOutOfNamespace), await Ids("area:payments"));
        // Values OR together: the edge namespace contributes only its untagged issue.
        Assert.Equal(Expect(retaggedOutOfNamespace, unrelated), await Ids("area:edge,payments"));
        // Other constraints still AND with it, and names are case-insensitive.
        Assert.Equal(Expect(untaggedInNamespace), await Ids("area:BILLING service:ledger"));
        Assert.Empty(await Ids("area:nowhere"));
    }

    [Fact]
    public async Task Issue_short_ids_resolve_in_urls_and_the_query_within_the_project()
    {
        var project = await fx.NewProjectAsync();
        var other = await fx.NewProjectAsync();
        var mine = Numbered(NewIssue(project.Id, IssueStatus.Resolved), 1042);
        var sibling = Numbered(NewIssue(project.Id, IssueStatus.Unresolved), 7);
        var foreign = Numbered(NewIssue(other.Id, IssueStatus.Unresolved), 1042);
        await fx.StoreAsync(mine, sibling, foreign);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        // The URL form: ISS-1042 is the Issue numbered 1042 in the project in the path, not the other project's.
        var byKey = await viewer.GetFromJsonAsync<Issue>($"/api/projects/{project.Id}/issues/ISS-1042");
        Assert.Equal(mine.Id, byKey!.Id);
        Assert.Equal(1042, byKey.ShortId);
        Assert.Equal(foreign.Id, (await viewer.GetFromJsonAsync<Issue>($"/api/projects/{other.Id}/issues/iss-1042"))!.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"/api/projects/{project.Id}/issues/ISS-8")).StatusCode);
        // The id form still works, and the literal sub-routes are not taken for short ids.
        Assert.Equal(sibling.Id, (await viewer.GetFromJsonAsync<Issue>($"/api/projects/{project.Id}/issues/{sibling.Id}"))!.Id);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/projects/{project.Id}/issues/counts")).StatusCode);

        // The query form: ISS-n and id:n, OR together, regardless of the tab's status.
        async Task<List<Guid>> Ids(string q) =>
            (await viewer.GetFromJsonAsync<List<Issue>>($"/api/projects/{project.Id}/issues?status=unresolved&q={Uri.EscapeDataString(q)}"))!
                .Select(i => i.Id).Order().ToList();
        Assert.Equal([mine.Id], await Ids("ISS-1042"));
        Assert.Equal(new[] { mine.Id, sibling.Id }.Order().ToList(), await Ids("id:1042,7"));
        Assert.Empty(await Ids("ISS-9"));
    }

    private static Issue Numbered(Issue issue, long shortId)
    {
        issue.ShortId = shortId;
        return issue;
    }

    private static Issue OnService(Issue issue, Guid serviceId)
    {
        issue.ServiceId = serviceId;
        return issue;
    }

    [Fact]
    public async Task Enforcement_reflects_the_stored_posture()
    {
        using var client = fx.As(PostgresApiFixture.ViewerEmail);
        try
        {
            await fx.StoreAsync(new InstanceSettings { EnforcementMode = EnforcementMode.Enforcing, Locked = true });
            var enforcing = await client.GetFromJsonAsync<EnforcementView>("/api/enforcement");

            Assert.Equal(new EnforcementView("Enforcing", true), enforcing);
        }
        finally
        {
            await fx.StoreAsync(new InstanceSettings());
        }

        Assert.Equal(new EnforcementView("Advisory", false), await client.GetFromJsonAsync<EnforcementView>("/api/enforcement"));
    }

    [Fact]
    public async Task Channel_config_round_trips_and_never_returns_a_secret()
    {
        await ResetChannelsAsync();
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        var initial = await admin.GetFromJsonAsync<ChannelsView>("/api/channels");
        var saved = await (await admin.PutAsJsonAsync("/api/channels/config", new ChannelConfigUpdate(
                new SmtpUpdate(true, " relay.test:25 ", "obs@test", "oncall@test"),
                new SlackUpdate(true, "https://hooks.example.test/T000/secret"),
                null)))
            .Content.ReadFromJsonAsync<ChannelsView>();
        // A blank secret on a later save keeps the stored one.
        await admin.PutAsJsonAsync("/api/channels/config", new ChannelConfigUpdate(null, new SlackUpdate(false, ""), null));
        var reread = await admin.GetFromJsonAsync<ChannelsView>("/api/channels");
        var raw = await admin.GetStringAsync("/api/channels");

        Assert.Equal("Advisory", initial!.Mode);
        Assert.True(initial.ReachbackAllowed);
        Assert.Equal(["smtp", "slack", "telegram"], initial.Channels.Select(c => c.Type));
        Assert.All(initial.Channels, c => Assert.False(c.Configured));

        var smtp = saved!.Channels.Single(c => c.Type == "smtp");
        Assert.True(smtp.Enabled);
        Assert.True(smtp.Configured);
        Assert.Equal("relay.test:25", smtp.Fields.Single(f => f.Key == "host").Value);

        var slack = reread!.Channels.Single(c => c.Type == "slack");
        Assert.False(slack.Enabled);
        Assert.True(slack.Configured);
        var hook = slack.Fields.Single(f => f.Key == "webhookUrl");
        Assert.True(hook.Secret);
        Assert.True(hook.Set);
        Assert.Null(hook.Value);
        Assert.DoesNotContain("T000/secret", raw);
    }

    // ---- TOBS-148: validation on save ----

    private static ChannelSettings Stored() => new()
    {
        Smtp = { Enabled = true, Host = "relay.int.test:25", From = "obs@int.test", To = "oncall@int.test" },
        Slack = { Enabled = true, WebhookUrl = "https://hooks.int.test/T000/stored" },
        Telegram = { Enabled = false, BotToken = "111:stored", ChatId = "-100111" },
    };

    private static ChannelConfigUpdate Valid() => new(
        new SmtpUpdate(true, "relay.int.test:25", "obs@int.test", "oncall@int.test"),
        new SlackUpdate(true, null),
        new TelegramUpdate(false, null, "-100111"));

    private async Task<string> StoredJsonAsync()
    {
        await using var session = fx.Docs.QuerySession();
        return JsonSerializer.Serialize(await session.LoadAsync<ChannelSettings>(ChannelSettings.SingletonId));
    }

    public static TheoryData<string, string> InvalidChannelWrites => new()
    {
        { "smtp-host-not-a-host", "smtp.host" },
        { "smtp-host-bad-port", "smtp.host" },
        { "smtp-from", "smtp.from" },
        { "smtp-from-display-name", "smtp.from" },
        { "smtp-to", "smtp.to" },
        { "smtp-enabled-unconfigured", "smtp.enabled" },
        { "slack-webhook", "slack.webhookUrl" },
        { "slack-webhook-scheme", "slack.webhookUrl" },
        { "slack-enabled-unconfigured", "slack.enabled" },
        { "telegram-token", "telegram.botToken" },
        { "telegram-chat", "telegram.chatId" },
        { "telegram-enabled-unconfigured", "telegram.enabled" },
    };

    private static ChannelConfigUpdate Invalid(string name)
    {
        var v = Valid();
        return name switch
        {
            "smtp-host-not-a-host" => v with { Smtp = v.Smtp! with { Host = "not a url" } },
            "smtp-host-bad-port" => v with { Smtp = v.Smtp! with { Host = "relay.int.test:70000" } },
            "smtp-from" => v with { Smtp = v.Smtp! with { From = "not-an-email" } },
            "smtp-from-display-name" => v with { Smtp = v.Smtp! with { From = "Observer <obs@int.test>" } },
            "smtp-to" => v with { Smtp = v.Smtp! with { To = "oncall@int.test, not-an-email" } },
            "smtp-enabled-unconfigured" => v with { Smtp = v.Smtp! with { Host = "" } },
            "slack-webhook" => v with { Slack = new SlackUpdate(true, "not a url") },
            "slack-webhook-scheme" => v with { Slack = new SlackUpdate(true, "ftp://hooks.int.test/x") },
            "slack-enabled-unconfigured" => v,  // run against settings with no stored webhook
            "telegram-token" => v with { Telegram = new TelegramUpdate(false, "not-a-token", "-100111") },
            "telegram-chat" => v with { Telegram = new TelegramUpdate(false, null, "chat") },
            "telegram-enabled-unconfigured" => v with { Telegram = new TelegramUpdate(true, null, "") },
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
    }

    [Theory]
    [MemberData(nameof(InvalidChannelWrites))]
    public async Task An_invalid_channel_write_is_a_400_keyed_by_field_and_saves_nothing(string name, string key)
    {
        var stored = Stored();
        if (name == "slack-enabled-unconfigured")
            stored.Slack.WebhookUrl = null;
        await ResetChannelsAsync(stored);
        var before = await StoredJsonAsync();
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        var response = await admin.PutAsJsonAsync("/api/channels/config", Invalid(name));
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal([key], problem!.Errors.Keys);
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(problem.Errors[key])));
        Assert.Equal(before, await StoredJsonAsync());
    }

    [Fact]
    public async Task The_reported_bug_values_are_refused_together_and_nothing_is_saved()
    {
        // The live bug hunt's write: it used to return 200 with configured:true and fail only on Send test.
        await ResetChannelsAsync(Stored());
        var before = await StoredJsonAsync();
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        var response = await admin.PutAsJsonAsync("/api/channels/config", new ChannelConfigUpdate(
            new SmtpUpdate(true, "relay.int.test:", "obs@int.test", "not-an-email"),
            new SlackUpdate(true, "not a url"),
            null));
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["slack.webhookUrl", "smtp.host", "smtp.to"], problem!.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(before, await StoredJsonAsync());
    }

    [Theory]
    [InlineData("relay.int.test:587", "relay.int.test:587")]
    [InlineData("[::1]:2525", "[::1]:2525")]
    [InlineData(" 10.0.0.5 ", "10.0.0.5")]
    public async Task A_valid_channel_write_saves(string host, string savedHost)
    {
        await ResetChannelsAsync(Stored());
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        var response = await admin.PutAsJsonAsync("/api/channels/config", new ChannelConfigUpdate(
            new SmtpUpdate(true, host, "obs@int.test", "a@int.test, b@int.test"),
            new SlackUpdate(true, "https://hooks.int.test/T000/new"),
            new TelegramUpdate(true, "222:new-Token_x", "@alerts_channel")));
        var view = await response.Content.ReadFromJsonAsync<ChannelsView>();
        await using var session = fx.Docs.QuerySession();
        var saved = await session.LoadAsync<ChannelSettings>(ChannelSettings.SingletonId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.All(view!.Channels, c => Assert.True(c.Enabled && c.Configured));
        Assert.Equal(savedHost, saved!.Smtp.Host);
        Assert.Equal("https://hooks.int.test/T000/new", saved.Slack.WebhookUrl);
        Assert.Equal("222:new-Token_x", saved.Telegram.BotToken);
        Assert.Equal("@alerts_channel", saved.Telegram.ChatId);
    }

    [Fact]
    public async Task Channel_routing_saves_known_kinds_and_channels_and_refuses_unknown_ones()
    {
        await ResetChannelsAsync();
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        var view = await (await admin.PutAsJsonAsync("/api/channels/routing", new RoutingUpdate(
            [new RoutingRow("newissue", ["smtp", "Slack", "smtp"])])))
            .Content.ReadFromJsonAsync<ChannelsView>();
        // TOBS-153: an unknown kind or channel is named in a 400 and nothing is saved, rather than dropped.
        var refused = await admin.PutAsJsonAsync("/api/channels/routing", new RoutingUpdate(
            [
                new RoutingRow("NewIssue", ["smtp", "fax"]),
                new RoutingRow("NotAKind", ["smtp"]),
            ]));
        var reread = await admin.GetFromJsonAsync<ChannelsView>("/api/channels");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        Assert.Equal(["rows[0].channels", "rows[1].kind"], problem!.Errors.Keys.Order());
        foreach (var v in new[] { view!, reread! })
        {
            Assert.Equal(["smtp", "slack"], v.Routing.Single(r => r.Kind == "NewIssue").Channels);
            Assert.Empty(v.Routing.Single(r => r.Kind == "RegressedIssue").Channels);
            Assert.DoesNotContain(v.Routing, r => r.Kind == "NotAKind");
        }
    }

    [Fact]
    public async Task Channel_test_reports_an_unconfigured_channel_inline()
    {
        await ResetChannelsAsync();
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        var result = await (await admin.PostAsync("/api/channels/telegram/test", null)).Content.ReadFromJsonAsync<ChannelTestView>();

        Assert.False(result!.Ok);
        Assert.Equal("Channel is not configured.", result.Error);
    }

    [Fact]
    public async Task Channel_test_refuses_a_reachback_channel_outside_advisory_mode()
    {
        await ResetChannelsAsync(new ChannelSettings { Slack = { Enabled = true, WebhookUrl = "http://127.0.0.1:1/never" } });
        using var admin = fx.As(PostgresApiFixture.AdminEmail);
        try
        {
            await fx.StoreAsync(new InstanceSettings { EnforcementMode = EnforcementMode.Enforcing });

            var result = await (await admin.PostAsync("/api/channels/slack/test", null)).Content.ReadFromJsonAsync<ChannelTestView>();
            var view = await admin.GetFromJsonAsync<ChannelsView>("/api/channels");

            Assert.False(result!.Ok);
            Assert.Contains("Refused under Enforcing", result.Error);
            Assert.False(view!.ReachbackAllowed);
            Assert.False(view.Channels.Single(c => c.Type == "slack").AllowedUnderMode);
            Assert.True(view.Channels.Single(c => c.Type == "smtp").AllowedUnderMode);
        }
        finally
        {
            await fx.StoreAsync(new InstanceSettings());
        }
    }

    [Fact]
    public async Task Channel_test_reports_a_channel_timeout_as_a_failed_test()
    {
        // TOBS-103: the send-test client times out after 10 s; a slower receiver is a failed test with a reason,
        // recorded as the channel's last test, not a cancelled request.
        await using var hook = await StubHttpEndpoint.StartAsync(200, TimeSpan.FromSeconds(30));
        await ResetChannelsAsync(new ChannelSettings { Slack = { Enabled = true, WebhookUrl = hook.Url } });
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        var response = await admin.PostAsync("/api/channels/slack/test", null);
        var result = await response.Content.ReadFromJsonAsync<ChannelTestView>();
        var view = await admin.GetFromJsonAsync<ChannelsView>("/api/channels");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(result!.Ok);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        var last = view!.Channels.Single(c => c.Type == "slack").LastTest;
        Assert.NotNull(last);
        Assert.False(last!.Ok);
    }

    [Theory]
    [InlineData(200, true)]
    [InlineData(500, false)]
    public async Task Channel_test_sends_and_records_the_outcome(int status, bool ok)
    {
        await using var hook = await StubHttpEndpoint.StartAsync(status);
        await ResetChannelsAsync(new ChannelSettings { Slack = { Enabled = true, WebhookUrl = hook.Url } });
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        var result = await (await admin.PostAsync("/api/channels/slack/test", null)).Content.ReadFromJsonAsync<ChannelTestView>();
        var view = await admin.GetFromJsonAsync<ChannelsView>("/api/channels");

        Assert.Equal(ok, result!.Ok);
        Assert.Equal(ok, result.Error is null);
        Assert.Equal(1, hook.Requests);
        var last = view!.Channels.Single(c => c.Type == "slack").LastTest;
        Assert.NotNull(last);
        Assert.Equal(ok, last!.Ok);
    }

    [Fact]
    public async Task An_admitted_identity_gets_the_role_it_was_given()
    {
        var email = $"new-{Guid.NewGuid():N}@int.test";
        using var admin = fx.As(PostgresApiFixture.AdminEmail);
        using var newcomer = fx.As(email);

        var before = await newcomer.GetAsync("/api/me");
        var allowed = await admin.PostAsJsonAsync("/api/users/allow", new AllowUserRequest(email.ToUpperInvariant(), "Editor"));
        var me = await newcomer.GetFromJsonAsync<MeResponse>("/api/me");
        var users = await admin.GetFromJsonAsync<List<UserView>>("/api/users");

        Assert.Equal(HttpStatusCode.Forbidden, before.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal("Editor", me!.Role);
        Assert.Contains("EditCapturePolicy", me.Capabilities);
        Assert.DoesNotContain("ManageUsers", me.Capabilities);
        Assert.Contains(users!, u => u.Email == email && u.Role == "Editor");
    }

    [Fact]
    public async Task Replay_chunks_land_as_one_session_and_replay_in_order()
    {
        var project = await fx.NewProjectAsync();
        var sessionId = Guid.NewGuid().ToString();
        // Triggered and consented (ADR 0011): only such a session is stored.
        await fx.TriggerReplayAsync(project.Id, sessionId);
        var consent = new Dictionary<string, string> { [PostgresApiFixture.ReplayConsent.Key] = PostgresApiFixture.ReplayConsent.Value };
        using var browser = fx.Anonymous();
        browser.DefaultRequestHeaders.Add("X-Tamp-Project-Key", project.Key);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        var first = await browser.PostAsJsonAsync("/ingest/replay", new
        {
            sessionId, startUrl = "/start", userAgent = "test-agent", events = new object[] { new { n = 1 }, new { n = 2 } },
            attributes = consent,
        });
        var second = await browser.PostAsJsonAsync("/ingest/replay", new
        {
            sessionId, startUrl = "/ignored", events = new object[] { new { n = 3 } }, attributes = consent,
        });
        var sessions = await viewer.GetFromJsonAsync<List<ReplaySessionSummary>>($"/api/projects/{project.Id}/sessions");
        var events = await viewer.GetStringAsync($"/api/projects/{project.Id}/sessions/{sessionId}/events");
        var correlation = await viewer.GetFromJsonAsync<CorrelationView>($"/api/projects/{project.Id}/sessions/{sessionId}/correlation");

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        var row = Assert.Single(sessions!);
        Assert.Equal(sessionId, row.SessionId);
        Assert.Equal(3, row.EventCount);
        Assert.Equal("/start", row.StartUrl);
        Assert.Equal("test-agent", row.UserAgent);
        Assert.True(row.PayloadBytes > 0);
        using var doc = JsonDocument.Parse(events);
        Assert.Equal([1, 2, 3], doc.RootElement.EnumerateArray().Select(e => e.GetProperty("n").GetInt32()));
        Assert.Equal(new ReplayLink(sessionId, true, 3), correlation!.Replay);
    }

    [Fact]
    public async Task Replay_ingest_with_an_unknown_project_key_is_unauthorized()
    {
        using var browser = fx.Anonymous();
        browser.DefaultRequestHeaders.Add("X-Tamp-Project-Key", "no-such-key");

        var response = await browser.PostAsJsonAsync("/ingest/replay",
            new { sessionId = Guid.NewGuid().ToString(), events = new object[] { new { n = 1 } } });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(200, HttpStatusCode.Accepted)]
    [InlineData(500, HttpStatusCode.BadGateway)]
    public async Task Client_telemetry_is_relayed_to_the_collector_under_the_project_key(int collectorStatus, HttpStatusCode expected)
    {
        var project = await fx.NewProjectAsync();
        await using var collector = await StubHttpEndpoint.StartAsync(collectorStatus);
        await using var relay = fx.Boot(("OBSERVER_SELF_OTLP_HTTP", collector.BaseUrl + "/"));
        using var browser = relay.CreateClient();
        browser.DefaultRequestHeaders.Add("X-Tamp-Project-Key", project.Key);

        var response = await browser.PostAsJsonAsync("/ingest/client",
            new ClientTelemetryRequest("sess-1", "test-agent", [new ClientEvent("error", "error", "boom", "/x", null, null, 1)]));

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(1, collector.Requests);
        Assert.Equal("/v1/logs", collector.LastPath);
    }

    // TOBS-104: the browser key is public, so a batch may attribute its errors only to a service, environment and
    // version the project already has (registered from server-side telemetry); anything else falls back.

    private async Task<(Project Project, Service Service)> ProjectWithKnownIdentityAsync()
    {
        var project = await fx.NewProjectAsync();
        var service = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "shop-web" };
        await fx.StoreAsync(
            service,
            new DeploymentEnvironment { Id = Guid.NewGuid(), ProjectId = project.Id, Name = "production" },
            new ServiceVersion { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = service.Id, VersionString = "1.4.2", Sequence = 1 },
            // The same version string on another service, and the same names in another project, must not count.
            new ServiceVersion { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = Guid.NewGuid(), VersionString = "2.0.0", Sequence = 1 });
        var other = await fx.NewProjectAsync();
        await fx.StoreAsync(
            new Service { Id = Guid.NewGuid(), ProjectId = other.Id, ServiceName = "other-web" },
            new DeploymentEnvironment { Id = Guid.NewGuid(), ProjectId = other.Id, Name = "other-env" });
        return (project, service);
    }

    private async Task<JsonElement> RelayAsync(string projectKey, ClientTelemetryRequest request)
    {
        await using var collector = await StubHttpEndpoint.StartAsync(200);
        await using var relay = fx.Boot(("OBSERVER_SELF_OTLP_HTTP", collector.BaseUrl));
        using var browser = relay.CreateClient();
        browser.DefaultRequestHeaders.Add("X-Tamp-Project-Key", projectKey);

        var response = await browser.PostAsJsonAsync("/ingest/client", request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var sent = JsonDocument.Parse(Assert.Single(collector.Received).Body);
        return sent.RootElement.GetProperty("resourceLogs")[0].Clone();
    }

    [Fact]
    public async Task Client_telemetry_cuts_over_long_strings_before_relaying_them()
    {
        // TOBS-125: a field over OBSERVER_CLIENT_MAX_FIELD_CHARS (default 16384) is cut, and the batch still lands.
        var project = await fx.NewProjectAsync();
        var stack = new string('s', IngestLimits.DefaultClientMaxFieldChars + 500);

        var logs = await RelayAsync(project.Key, new ClientTelemetryRequest("sess-1", "agent",
            [new ClientEvent("error", "error", "boom", "/x", null, stack, 1)]));

        var attrs = logs.GetProperty("scopeLogs")[0].GetProperty("logRecords")[0].GetProperty("attributes").EnumerateArray()
            .ToDictionary(a => a.GetProperty("key").GetString()!, a => a.GetProperty("value").GetProperty("stringValue").GetString()!);
        Assert.Equal(IngestLimits.DefaultClientMaxFieldChars, attrs["exception.stacktrace"].Length);
        Assert.EndsWith("\u2026", attrs["exception.stacktrace"], StringComparison.Ordinal);
        Assert.Equal("boom", attrs["exception.message"]);
    }

    [Fact]
    public async Task Client_telemetry_is_relayed_under_a_service_environment_and_version_the_project_has()
    {
        var (project, _) = await ProjectWithKnownIdentityAsync();

        var resourceLogs = await RelayAsync(project.Key, new ClientTelemetryRequest(
            "sess-1", "test-agent",
            [new ClientEvent("dotnet", "error", "System.InvalidOperationException: bad", "/x", null, "trace", 1, "System.InvalidOperationException")],
            ServiceName: "shop-web", ServiceVersion: "1.4.2", DeploymentEnvironment: "production"));

        var resource = Strings(resourceLogs.GetProperty("resource"));
        Assert.Equal(project.Key, resource["tamp.project.key"]);
        Assert.Equal("shop-web", resource["service.name"]);
        Assert.Equal("1.4.2", resource["service.version"]);
        Assert.Equal("production", resource["deployment.environment"]);
        var record = Strings(resourceLogs.GetProperty("scopeLogs")[0].GetProperty("logRecords")[0]);
        Assert.Equal("System.InvalidOperationException", record["exception.type"]);
        Assert.Equal("System.InvalidOperationException: bad", record["exception.message"]);
    }

    [Fact]
    public async Task Client_telemetry_naming_a_service_and_environment_the_project_lacks_falls_back_to_the_defaults()
    {
        var (project, _) = await ProjectWithKnownIdentityAsync();

        // Unknown names, and names that exist only in another project.
        foreach (var (service, environment) in new[] { ("made-up-web", "made-up-env"), ("other-web", "other-env") })
        {
            var resource = Strings((await RelayAsync(project.Key, new ClientTelemetryRequest(
                null, null, [new ClientEvent("script", "error", "boom", null, null, null, 1)],
                ServiceName: service, ServiceVersion: "1.4.2", DeploymentEnvironment: environment))).GetProperty("resource"));

            Assert.Equal(ClientTelemetry.DefaultService, resource["service.name"]);
            Assert.False(resource.ContainsKey("service.version"));
            Assert.NotEqual(environment, resource["deployment.environment"]);
            Assert.False(string.IsNullOrEmpty(resource["deployment.environment"]));
        }
    }

    [Fact]
    public async Task Client_telemetry_with_a_version_the_known_service_lacks_omits_the_version()
    {
        var (project, _) = await ProjectWithKnownIdentityAsync();

        // 9.9.9 exists nowhere; 2.0.0 exists, but on another service.
        foreach (var version in new[] { "9.9.9", "2.0.0" })
        {
            var resource = Strings((await RelayAsync(project.Key, new ClientTelemetryRequest(
                null, null, [new ClientEvent("script", "error", "boom", null, null, null, 1)],
                ServiceName: "shop-web", ServiceVersion: version, DeploymentEnvironment: "production"))).GetProperty("resource"));

            Assert.Equal("shop-web", resource["service.name"]);
            Assert.Equal("production", resource["deployment.environment"]);
            Assert.False(resource.ContainsKey("service.version"));
        }
    }

    [Fact]
    public async Task Client_telemetry_with_a_malformed_identity_is_relayed_under_the_defaults()
    {
        // A bad label costs the label, never the errors: the batch is accepted and filed as the observer's own UI.
        var (project, _) = await ProjectWithKnownIdentityAsync();

        var resourceLogs = await RelayAsync(project.Key, new ClientTelemetryRequest(
            null, null, [new ClientEvent(null, "error", "boom", null, null, null, 1, "not a type")],
            ServiceName: "<script>", ServiceVersion: new string('9', 500), DeploymentEnvironment: "bad;env"));

        var resource = Strings(resourceLogs.GetProperty("resource"));
        Assert.Equal(ClientTelemetry.DefaultService, resource["service.name"]);
        Assert.False(resource.ContainsKey("service.version"));
        Assert.NotEqual("bad;env", resource["deployment.environment"]);
        Assert.False(Strings(resourceLogs.GetProperty("scopeLogs")[0].GetProperty("logRecords")[0]).ContainsKey("exception.type"));
    }

    private static Dictionary<string, string> Strings(JsonElement withAttributes) =>
        withAttributes.GetProperty("attributes").EnumerateArray().ToDictionary(
            a => a.GetProperty("key").GetString()!,
            a => a.GetProperty("value").GetProperty("stringValue").GetString()!);

    /// <summary>TOBS-192: whitespace around the front-door key is not part of it. Added without validation so the
    /// padding reaches the API as sent.</summary>
    [Fact]
    public async Task Front_doors_take_a_padded_project_key_as_the_bare_key()
    {
        var project = await fx.NewProjectAsync();
        var padded = $"  {project.Key}\t";
        var sessionId = Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(project.Id, sessionId);

        using var browser = fx.Anonymous();
        Assert.True(browser.DefaultRequestHeaders.TryAddWithoutValidation("X-Tamp-Project-Key", padded));
        var policy = await browser.GetAsync("/ingest/replay/policy");
        var replay = await browser.PostAsJsonAsync("/ingest/replay", new
        {
            sessionId,
            events = new object[] { new { n = 1 } },
            attributes = new Dictionary<string, string> { [PostgresApiFixture.ReplayConsent.Key] = PostgresApiFixture.ReplayConsent.Value },
        });

        await using var collector = await StubHttpEndpoint.StartAsync(200);
        await using var relay = fx.Boot(("OBSERVER_SELF_OTLP_HTTP", collector.BaseUrl));
        using var relayed = relay.CreateClient();
        Assert.True(relayed.DefaultRequestHeaders.TryAddWithoutValidation("X-Tamp-Project-Key", padded));
        var client = await relayed.PostAsJsonAsync("/ingest/client",
            new ClientTelemetryRequest(null, null, [new ClientEvent("script", "error", "boom", null, null, null, 1)]));

        Assert.Equal(
            (HttpStatusCode.OK, HttpStatusCode.Accepted, HttpStatusCode.Accepted),
            (policy.StatusCode, replay.StatusCode, client.StatusCode));
        using var sent = JsonDocument.Parse(Assert.Single(collector.Received).Body);
        // Relayed under the key the project has, so the evaluator finds it too.
        Assert.Equal(project.Key, Strings(sent.RootElement.GetProperty("resourceLogs")[0].GetProperty("resource"))["tamp.project.key"]);
    }

    [Fact]
    public async Task Client_telemetry_with_an_unknown_project_key_is_not_relayed()
    {
        await using var collector = await StubHttpEndpoint.StartAsync(200);
        await using var relay = fx.Boot(("OBSERVER_SELF_OTLP_HTTP", collector.BaseUrl));
        using var browser = relay.CreateClient();
        browser.DefaultRequestHeaders.Add("X-Tamp-Project-Key", "no-such-key");

        var response = await browser.PostAsJsonAsync("/ingest/client",
            new ClientTelemetryRequest(null, null, [new ClientEvent(null, null, "boom", null, null, null, null)]));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, collector.Requests);
    }

    [Fact]
    public async Task Client_telemetry_to_an_unreachable_collector_is_a_bad_gateway()
    {
        var project = await fx.NewProjectAsync();
        await using var relay = fx.Boot(("OBSERVER_SELF_OTLP_HTTP", "http://127.0.0.1:1"));
        using var browser = relay.CreateClient();
        browser.DefaultRequestHeaders.Add("X-Tamp-Project-Key", project.Key);

        var response = await browser.PostAsJsonAsync("/ingest/client",
            new ClientTelemetryRequest(null, null, [new ClientEvent(null, null, "boom", null, null, null, null)]));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Health_overview_reports_a_reachable_postgres()
    {
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        var response = await admin.GetAsync("/api/health/overview");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
    }

    [Fact]
    public async Task An_unknown_project_is_not_found_and_a_new_one_is_found_at_once()
    {
        // TOBS-146: against the real project directory. A miss is never remembered, so a project stored after one is
        // found on the very next request.
        var unknown = Guid.NewGuid();
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        var issues = await viewer.GetAsync($"/api/projects/{unknown}/issues");
        var counts = await viewer.GetAsync($"/api/projects/{unknown}/issues/counts");
        await fx.StoreAsync(new Project
        {
            Id = unknown, Key = "key-" + Guid.NewGuid().ToString("N"), Name = "late", CreatedAtUtc = DateTimeOffset.UtcNow,
        });
        var after = await viewer.GetAsync($"/api/projects/{unknown}/issues");

        Assert.Equal(HttpStatusCode.NotFound, issues.StatusCode);
        Assert.Equal("application/problem+json", issues.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, counts.StatusCode);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Equal("[]", await after.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Missing_traces_and_unaddressable_sessions_are_not_found()
    {
        // TOBS-146: the real file blob store throws on a session id that is not a UUID; the API answers 404 first.
        var project = await fx.NewProjectAsync();
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        var trace = await viewer.GetAsync($"/api/projects/{project.Id}/traces/{Guid.NewGuid():N}");
        var badSession = await viewer.GetAsync($"/api/projects/{project.Id}/sessions/not-a-uuid/events");
        var emptySession = await viewer.GetAsync($"/api/projects/{project.Id}/sessions/{Guid.NewGuid()}/events");

        Assert.Equal(HttpStatusCode.NotFound, trace.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, badSession.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, emptySession.StatusCode);
    }

    [Fact]
    public async Task Health_overview_banner_is_not_healthy_while_a_health_event_is_open()
    {
        // TOBS-147: the banner read "All systems healthy" above an open freshness warning in the event log.
        await HealthEventSchema.EnsureAsync(fx.ConnectionString);
        var (row, _) = await HealthEventLog.OpenAsync(
            fx.ConnectionString, "Ingest", HealthRuleKeys.Freshness, "warn", "Freshness p95 is 40 s, over the 10 s target.",
            DateTimeOffset.UtcNow.AddMinutes(-5));
        try
        {
            using var admin = fx.As(PostgresApiFixture.AdminEmail);

            var view = await admin.GetFromJsonAsync<HealthView>("/api/health/overview");

            Assert.Equal("degraded", view!.OverallStatus);
            Assert.Equal(
                "Open health event: Ingest, freshness p95 over target. Freshness p95 is 40 s, over the 10 s target.",
                view.OverallMessage);
        }
        finally
        {
            await HealthEventLog.CloseAsync(fx.ConnectionString, row.Id, DateTimeOffset.UtcNow);
        }
    }

    [Fact]
    public async Task The_issue_list_and_counts_follow_the_environment_and_version_scope()
    {
        // TOBS-141: an Issue is in an Environment when one of its occurrences is, and affected by a version it lists.
        var project = await fx.NewProjectAsync();
        var other = await fx.NewProjectAsync();
        var svc = Guid.NewGuid();
        var staging = new DeploymentEnvironment { Id = Guid.NewGuid(), ProjectId = project.Id, Name = "staging" };
        var prod = new DeploymentEnvironment { Id = Guid.NewGuid(), ProjectId = project.Id, Name = "prod" };
        var elsewhere = new DeploymentEnvironment { Id = Guid.NewGuid(), ProjectId = other.Id, Name = "staging" };
        var v2 = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = svc, VersionString = "2.0.0", Sequence = 2 };
        Issue Issue(string fp, IssueStatus status, params long[] versions)
        {
            var i = NewIssue(project.Id, status);
            i.ServiceId = svc;
            i.Fingerprint = fp;
            i.AffectedVersionSequences = [.. versions];
            return i;
        }
        IngestedSpan Occurrence(string fp, Guid env) => new()
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = svc, EnvironmentId = env, VersionId = v2.Id,
            TraceId = "t", SpanId = Guid.NewGuid().ToString("N")[..16], Name = "op", StartUnixNano = 1, EndUnixNano = 2,
            StatusCode = 2, Fingerprint = fp, ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
        };
        var fpStaging = "st-" + Guid.NewGuid().ToString("N");
        var fpProd = "pr-" + Guid.NewGuid().ToString("N");
        var fpBoth = "bo-" + Guid.NewGuid().ToString("N");
        await fx.StoreAsync(
            staging, prod, elsewhere, v2,
            Issue(fpStaging, IssueStatus.Unresolved, 1, 2), Issue(fpProd, IssueStatus.Unresolved, 2), Issue(fpBoth, IssueStatus.Regressed, 1),
            Occurrence(fpStaging, staging.Id), Occurrence(fpProd, prod.Id), Occurrence(fpBoth, staging.Id), Occurrence(fpBoth, prod.Id));
        using var client = fx.As(PostgresApiFixture.ViewerEmail);
        async Task<string> List(string query) => string.Join(",", (await client.GetFromJsonAsync<List<IssueListItem>>(
            $"/api/projects/{project.Id}/issues?{query}"))!.Select(i => i.Fingerprint[..2]).Order());

        Assert.Equal("bo,pr,st", await List(""));
        Assert.Equal("bo,st", await List($"environment={staging.Id}"));
        Assert.Equal("bo,st", await List("q=env:Staging"));                          // the query syntax agrees
        Assert.Equal("bo,pr,st", await List("q=env:staging,prod"));
        Assert.Equal("bo", await List($"environment={staging.Id}&q=env:prod"));      // the bar ANDs with the terms
        Assert.Equal("", await List("q=env:nowhere"));
        Assert.Equal("pr,st", await List($"version={v2.Id}"));
        Assert.Equal("st", await List($"environment={staging.Id}&version={v2.Id}"));

        var counts = await client.GetFromJsonAsync<IssueCounts>($"/api/projects/{project.Id}/issues/counts?environment={staging.Id}");
        Assert.Equal(new IssueCounts(1, 1, 0, 0, 2), counts);

        // Another project's environment means nothing here: a 400 naming the parameter.
        var refused = await client.GetAsync($"/api/projects/{project.Id}/issues?environment={elsewhere.Id}");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("environment", out _));
    }

    private static Issue NewIssue(Guid projectId, IssueStatus status) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = projectId,
        ServiceId = Guid.NewGuid(),
        Fingerprint = Guid.NewGuid().ToString("N"),
        Title = "Boom",
        Status = status,
        FirstSeenAtUtc = DateTimeOffset.UtcNow,
        LastSeenAtUtc = DateTimeOffset.UtcNow,
    };

    private Task ResetChannelsAsync(ChannelSettings? settings = null) => fx.StoreAsync(settings ?? new ChannelSettings());
}
