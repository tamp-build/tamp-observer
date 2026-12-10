using System.Net;
using System.Net.Http.Json;
using Marten;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The ADR 0002 spike (TOBS-215): an instance stored as enforcing and locked refuses every loosening the code offers,
/// even for a project that sets itself advisory, through the real API host on a real database. Each test stores that
/// posture, tries one loosening, and checks it was refused and that nothing was stored, sent or changed:
/// <list type="bullet">
/// <item>a replay chunk below strict masking (<see cref="Loosening.SubStrictPiiMasking"/>), for the advisory project;</item>
/// <item>giving a reachback channel a destination or enabling it, sending it a test, sending it a health event, and
/// live dispatch to it from saved settings or the environment fallback (<see cref="Loosening.ComponentReachback"/>),
/// while clearing its secret, a tightening, still saves (TOBS-221);</item>
/// <item>the RBAC bootstrap at the advisory project's scope (<see cref="Loosening.SubRbacAuth"/>);</item>
/// <item>an identity not on the admission list;</item>
/// <item>writing the posture itself: no route accepts a write, so it cannot be unlocked through the API.</item>
/// </list>
/// The instance and channel settings are shared singletons in the collection's database, so every test restores the
/// advisory default and an empty channel configuration.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class LockedEnforcementFloorEndpointTests(PostgresApiFixture fx)
{
    private const string KeyHeader = "X-Tamp-Project-Key";
    private const string Refused = "Refused under Enforcing mode: reachback channel.";

    private static InstanceSettings LockedEnforcing() => new() { EnforcementMode = EnforcementMode.Enforcing, Locked = true };

    /// <summary>A project that relaxes itself to advisory, the case the locked floor must override.</summary>
    private async Task<Project> AdvisoryProjectAsync()
    {
        var project = await fx.NewProjectAsync();
        project.EnforcementMode = EnforcementMode.Advisory;
        await fx.StoreAsync(project);
        return project;
    }

    /// <summary>Run <paramref name="body"/> on a locked enforcing instance with <paramref name="channels"/> stored, then
    /// restore the advisory default and empty channel settings whatever happened.</summary>
    private async Task LockedAsync(ChannelSettings channels, Func<Task> body)
    {
        try
        {
            await fx.StoreAsync(channels, LockedEnforcing());
            await body();
        }
        finally
        {
            await fx.StoreAsync(new InstanceSettings(), new ChannelSettings());
        }
    }

    private async Task<ChannelSettings> StoredChannelsAsync()
    {
        await using var session = fx.Docs.QuerySession();
        return (await session.LoadAsync<ChannelSettings>(ChannelSettings.SingletonId))!;
    }

    private async Task<InstanceSettings?> StoredInstanceAsync()
    {
        await using var session = fx.Docs.QuerySession();
        return await session.LoadAsync<InstanceSettings>(InstanceSettings.SingletonId);
    }

    private static ChannelSettings SlackAt(string url, bool enabled) => new() { Slack = { Enabled = enabled, WebhookUrl = url } };

    // ---- SubStrictPiiMasking: the replay front door ----

    [Theory]
    [InlineData("default")]
    [InlineData("inputs")]
    [InlineData("none")]
    [InlineData(null)]
    public async Task A_sub_strict_replay_chunk_for_an_advisory_project_is_refused_and_nothing_is_stored(string? level)
    {
        var project = await AdvisoryProjectAsync();
        using var browser = fx.Anonymous();
        browser.DefaultRequestHeaders.Add(KeyHeader, project.Key);
        var sessionId = Guid.NewGuid().ToString();
        var chunk = new
        {
            sessionId,
            startUrl = "/start",
            events = new object[] { new { n = 1 } },
            attributes = level is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["tamp.masking.level"] = level },
        };

        await LockedAsync(new ChannelSettings(), async () =>
        {
            var policy = await browser.GetFromJsonAsync<ReplayPolicyResponse>("/ingest/replay/policy");
            var response = await browser.PostAsJsonAsync("/ingest/replay", chunk);

            Assert.Equal(new ReplayPolicyResponse("strict", true), policy);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        });

        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        Assert.Empty((await viewer.GetFromJsonAsync<List<ReplaySessionSummary>>($"/api/projects/{project.Id}/sessions"))!);
        var blobs = fx.Services.GetRequiredService<IReplayBlobStore>();
        Assert.Empty(await blobs.ReadChunksAsync(project.Id, sessionId));
    }

    // ---- ComponentReachback: channel configuration ----

    [Fact]
    public async Task Giving_a_reachback_channel_a_destination_or_enabling_it_is_refused_and_nothing_is_saved()
    {
        var stored = new ChannelSettings
        {
            Slack = { Enabled = false, WebhookUrl = "https://hooks.example.test/services/T/B/old" },
            Telegram = { Enabled = false, BotToken = "111:old", ChatId = "-100111" },
        };
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        await LockedAsync(stored, async () =>
        {
            // Enable the stored ones, then point them somewhere new: both are loosenings, each refused by field.
            var enable = await admin.PutAsJsonAsync("/api/channels/config", new ChannelConfigUpdate(
                null, new SlackUpdate(true, null), new TelegramUpdate(true, null, "-100111")));
            var redirect = await admin.PutAsJsonAsync("/api/channels/config", new ChannelConfigUpdate(
                null, new SlackUpdate(false, "https://hooks.example.test/services/T/B/new"), new TelegramUpdate(false, "222:new", "-100222")));

            Assert.Equal(HttpStatusCode.BadRequest, enable.StatusCode);
            Assert.Equal(["slack.enabled", "telegram.enabled"], await ErrorKeysAsync(enable));
            Assert.Equal(HttpStatusCode.BadRequest, redirect.StatusCode);
            Assert.Equal(["slack.webhookUrl", "telegram.botToken", "telegram.chatId"], await ErrorKeysAsync(redirect));
            var body = await redirect.Content.ReadAsStringAsync();
            Assert.DoesNotContain("222:new", body, StringComparison.Ordinal);
            Assert.DoesNotContain("/B/new", body, StringComparison.Ordinal);

            var after = await StoredChannelsAsync();
            Assert.False(after.Slack.Enabled);
            Assert.Equal("https://hooks.example.test/services/T/B/old", after.Slack.WebhookUrl);
            Assert.False(after.Telegram.Enabled);
            Assert.Equal(("111:old", "-100111"), (after.Telegram.BotToken, after.Telegram.ChatId));
        });
    }

    [Fact]
    public async Task The_admin_form_still_saves_email_and_may_disable_a_reachback_channel()
    {
        // A reachback channel enabled while the instance was advisory: the form posts it back as stored with blank
        // secrets, which is no loosening, so an SMTP change saves; turning the reachback channel off is a tightening.
        var stored = new ChannelSettings { Telegram = { Enabled = true, BotToken = "111:old", ChatId = "-100111" } };
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        await LockedAsync(stored, async () =>
        {
            var smtp = new SmtpUpdate(true, "relay.internal:25", "observer@x.internal", "ops@x.internal");
            var roundTrip = await admin.PutAsJsonAsync("/api/channels/config", new ChannelConfigUpdate(
                smtp, new SlackUpdate(false, null), new TelegramUpdate(true, null, "-100111")));
            var disable = await admin.PutAsJsonAsync("/api/channels/config", new ChannelConfigUpdate(
                smtp, new SlackUpdate(false, null), new TelegramUpdate(false, null, "-100111")));

            Assert.Equal(HttpStatusCode.OK, roundTrip.StatusCode);
            Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
            var view = await disable.Content.ReadFromJsonAsync<ChannelsView>();
            Assert.False(view!.ReachbackAllowed);
            var after = await StoredChannelsAsync();
            Assert.True(after.Smtp.Enabled);
            Assert.False(after.Telegram.Enabled);
        });
    }

    [Fact]
    public async Task Clearing_a_reachback_secret_and_turning_smtp_tls_off_are_not_loosenings_and_save()
    {
        // TOBS-221: clearing a webhook URL or bot token leaves the channel nowhere to send, a tightening, so the locked
        // floor allows it even for a channel enabled back when the instance was advisory, once that channel is turned
        // off in the same save. SMTP is not reachback, so its TLS choice is editable too.
        var stored = new ChannelSettings
        {
            Slack = { Enabled = true, WebhookUrl = "https://hooks.example.test/services/T/B/old" },
            Telegram = { Enabled = false, BotToken = "111:old", ChatId = "-100111" },
        };
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        await LockedAsync(stored, async () =>
        {
            var response = await admin.PutAsJsonAsync("/api/channels/config", new ChannelConfigUpdate(
                new SmtpUpdate(true, "relay.internal:25", "observer@x.internal", "ops@x.internal", UseSsl: false),
                new SlackUpdate(false, null, ClearWebhookUrl: true),
                new TelegramUpdate(false, null, "-100111", ClearBotToken: true)));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var view = await response.Content.ReadFromJsonAsync<ChannelsView>();
            Assert.False(view!.ReachbackAllowed);
            Assert.False(view.Channels.Single(c => c.Type == "slack").Fields.Single(f => f.Key == "webhookUrl").Set);
            Assert.False(view.Channels.Single(c => c.Type == "smtp").UseSsl);
            var after = await StoredChannelsAsync();
            Assert.False(after.Slack.Enabled);
            Assert.Null(after.Slack.WebhookUrl);
            Assert.Null(after.Telegram.BotToken);
            Assert.Equal("-100111", after.Telegram.ChatId);
            Assert.False(after.Smtp.UseSsl);
        });
    }

    // ---- ComponentReachback: every send path ----

    [Fact]
    public async Task A_send_test_to_a_reachback_channel_is_refused_and_nothing_leaves()
    {
        await using var hook = await StubHttpEndpoint.StartAsync(200);
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        await LockedAsync(SlackAt(hook.Url, enabled: true), async () =>
        {
            var result = await (await admin.PostAsync("/api/channels/slack/test", null)).Content.ReadFromJsonAsync<ChannelTestView>();

            Assert.False(result!.Ok);
            Assert.Equal(Refused, result.Error);
        });
        Assert.Equal(0, hook.Requests);
    }

    [Fact]
    public async Task A_health_event_sent_to_a_reachback_channel_is_refused_and_nothing_leaves()
    {
        await using var hook = await StubHttpEndpoint.StartAsync(200);
        await HealthEventSchema.EnsureAsync(fx.ConnectionString);
        var component = "it-" + Guid.NewGuid().ToString("N")[..8];
        var started = DateTimeOffset.UtcNow.AddMinutes(-10);
        var (opened, _) = await HealthEventLog.OpenAsync(fx.ConnectionString, component, "status", "crit", "down", started);
        await HealthEventLog.CloseAsync(fx.ConnectionString, opened.Id, started.AddMinutes(5));
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        await LockedAsync(SlackAt(hook.Url, enabled: true), async () =>
        {
            var response = await admin.PostAsync($"/api/health/events/{opened.Id}/send/slack", null);
            var result = await response.Content.ReadFromJsonAsync<ChannelTestView>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(result!.Ok);
            Assert.Equal(Refused, result.Error);
        });
        Assert.Equal(0, hook.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Live_dispatch_skips_a_reachback_channel_from_settings_or_the_environment_fallback(bool fromSettings)
    {
        // The evaluator's delivery path (TOBS-128): channels and gate resolved from the stored documents per attempt.
        // With nothing enabled in settings the environment's channels are the fallback; the gate covers both.
        await using var hook = await StubHttpEndpoint.StartAsync(200);
        using var http = new HttpClient();
        IReadOnlyList<INotificationChannel> fallback = fromSettings ? [] : [new SlackChannel(http, hook.Url)];
        var alert = new AlertEvent(AlertKind.NewIssue, Guid.NewGuid(), Guid.Empty, Guid.Empty, "fp", "title", "Err", 1, 0);

        await LockedAsync(fromSettings ? SlackAt(hook.Url, enabled: true) : new ChannelSettings(), async () =>
        {
            var set = await AlertChannels.Resolver(fx.Docs, http, fallback)(CancellationToken.None);
            var dispatched = await new AlertDispatcher(set.Channels, routing: set.Routing).SendAsync([alert], set.Gate);

            Assert.Equal(EnforcementMode.Enforcing, set.Gate.Mode);
            var delivery = Assert.Single(Assert.Single(dispatched).Deliveries);
            Assert.Equal(("slack", DeliveryOutcome.Skipped), (delivery.Channel, delivery.Outcome));
        });
        Assert.Equal(0, hook.Requests);
    }

    // ---- SubRbacAuth and admission ----

    [Fact]
    public async Task The_rbac_bootstrap_is_refused_at_an_advisory_projects_scope()
    {
        // No role assignment exists in this database, so the only way in at the chokepoint is the bootstrap loosening.
        var project = await AdvisoryProjectAsync();
        var auth = fx.Services.GetRequiredService<Tamp.Observer.Domain.IAuthorizationService>();
        var scope = ResourceScope.ForProject(project.Id);

        Assert.True(await auth.CheckAsync("nobody", Capability.ViewErrors, scope)); // advisory default: bootstrap
        await LockedAsync(new ChannelSettings(), async () =>
            Assert.False(await auth.CheckAsync("nobody", Capability.ViewErrors, scope)));
    }

    [Fact]
    public async Task An_identity_not_on_the_admission_list_is_refused()
    {
        var project = await AdvisoryProjectAsync();
        using var stranger = fx.As("stranger-" + Guid.NewGuid().ToString("N")[..8] + "@int.test");

        await LockedAsync(new ChannelSettings(), async () =>
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync("/api/projects")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync($"/api/projects/{project.Id}/sessions")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync("/api/enforcement")).StatusCode);
        });
    }

    // ---- the posture itself ----

    [Theory]
    [InlineData("PUT")]
    [InlineData("POST")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task The_posture_cannot_be_written_through_the_api(string method)
    {
        using var admin = fx.As(PostgresApiFixture.AdminEmail);

        await LockedAsync(new ChannelSettings(), async () =>
        {
            var response = await admin.SendAsync(new HttpRequestMessage(new HttpMethod(method), "/api/enforcement")
            {
                Content = JsonContent.Create(new { mode = "Advisory", locked = false }),
            });

            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
            Assert.Equal(new EnforcementView("Enforcing", true), await admin.GetFromJsonAsync<EnforcementView>("/api/enforcement"));
            var stored = await StoredInstanceAsync();
            Assert.Equal((EnforcementMode.Enforcing, true), (stored!.EnforcementMode, stored.Locked));
        });
    }

    [Fact]
    public void No_route_but_the_read_touches_the_posture()
    {
        // The only route about enforcement is the GET; no write route names the instance or its posture. A route that
        // could set InstanceSettings or a project's mode would have to be added here deliberately.
        var routes = fx.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(e => (Pattern: e.RoutePattern.RawText ?? string.Empty,
                Methods: e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? []))
            .ToList();

        var posture = routes.Where(r => r.Pattern.Contains("enforcement", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(["GET"], Assert.Single(posture).Methods);
        var writes = routes.Where(r => r.Methods.Any(m => m is not ("GET" or "HEAD"))).Select(r => r.Pattern).ToList();
        Assert.NotEmpty(writes);
        Assert.DoesNotContain(writes, p =>
            p.Contains("enforc", StringComparison.OrdinalIgnoreCase)
            || p.Contains("instance", StringComparison.OrdinalIgnoreCase)
            || p.Contains("posture", StringComparison.OrdinalIgnoreCase)
            || p.Contains("lock", StringComparison.OrdinalIgnoreCase)
            || p.Contains("mode", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<string[]> ErrorKeysAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>();
        return [.. problem!.Errors.Keys.Order(StringComparer.Ordinal)];
    }
}
