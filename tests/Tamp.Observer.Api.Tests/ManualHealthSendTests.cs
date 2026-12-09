using System.Net;
using System.Net.Http.Json;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The health-event log's manual send (TOBS-102), fast lane: each outcome of sending one event to one channel (sent,
/// failed with its reason, refused under the mode, not configured), the manual alert history row it becomes, the way
/// the event log shows a manual row, and that a refused request (not an admin, an unknown channel or event) records
/// nothing. The outcomes through the real endpoint and database are in <see cref="ManualHealthSendEndpointTests"/>.
/// </summary>
public sealed class ManualHealthSendTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static readonly AlertEvent Alert = AlertEvent.ForHealth(
        new HealthAlert("Valkey", "status", "crit", "Valkey is down.", T0, null, 7));

    private sealed class Channel(string name, Exception? fails = null) : INotificationChannel
    {
        public List<AlertEvent> Sent { get; } = [];
        public string Name => name;
        public bool IsReachback => false;

        public Task SendAsync(AlertEvent alert, CancellationToken ct = default)
        {
            if (fails is not null)
                throw fails;
            Sent.Add(alert);
            return Task.CompletedTask;
        }
    }

    private static ChannelSettings Configured() => new()
    {
        Smtp = { Enabled = true, Host = "relay.test:25", From = "obs@test", To = "oncall@test" },
        Slack = { Enabled = true, WebhookUrl = "http://127.0.0.1:1/hook" },
    };

    // ----- the outcome -----

    [Theory]
    [InlineData("slack", EnforcementMode.Advisory)]
    [InlineData("smtp", EnforcementMode.Enforcing)] // not reachback, so the mode never refuses it
    public async Task A_configured_allowed_channel_is_sent(string type, EnforcementMode mode)
    {
        var channel = new Channel(type);

        var (delivery, ms) = await ManualHealthSend.DeliverAsync(type, mode, Configured(), Alert, () => channel, CancellationToken.None);

        Assert.Equal(new ChannelDelivery(type, DeliveryOutcome.Sent), delivery);
        Assert.True(ms >= 0);
        Assert.Same(Alert, Assert.Single(channel.Sent));
    }

    [Fact]
    public async Task A_channel_that_throws_is_failed_with_its_reason()
    {
        var (delivery, _) = await ManualHealthSend.DeliverAsync("slack", EnforcementMode.Advisory, Configured(), Alert,
            () => new Channel("slack", new HttpRequestException("  Response status code does not indicate success: 500.  ")),
            CancellationToken.None);

        Assert.Equal(new ChannelDelivery("slack", DeliveryOutcome.Failed, "Response status code does not indicate success: 500."), delivery);
    }

    [Fact]
    public async Task A_channel_timeout_is_a_failure_not_a_cancelled_request()
    {
        var (delivery, _) = await ManualHealthSend.DeliverAsync("slack", EnforcementMode.Advisory, Configured(), Alert,
            () => new Channel("slack", new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.")),
            CancellationToken.None);

        Assert.Equal(DeliveryOutcome.Failed, delivery.Outcome);
        Assert.Contains("Timeout", delivery.Reason);
    }

    [Fact]
    public async Task The_callers_own_cancellation_is_raised()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ManualHealthSend.DeliverAsync(
            "slack", EnforcementMode.Advisory, Configured(), Alert,
            () => new Channel("slack", new OperationCanceledException(cts.Token)), cts.Token));
    }

    [Fact]
    public async Task A_reachback_channel_outside_advisory_is_skipped_without_building_it()
    {
        var built = false;

        var (delivery, ms) = await ManualHealthSend.DeliverAsync("slack", EnforcementMode.Enforcing, Configured(), Alert,
            () => { built = true; return new Channel("slack"); }, CancellationToken.None);

        Assert.Equal(new ChannelDelivery("slack", DeliveryOutcome.Skipped, "Refused under Enforcing mode: reachback channel."), delivery);
        Assert.Equal(0, ms);
        Assert.False(built);
    }

    [Fact]
    public async Task An_unconfigured_channel_is_skipped_without_building_it()
    {
        var built = false;

        var (delivery, _) = await ManualHealthSend.DeliverAsync("telegram", EnforcementMode.Advisory, Configured(), Alert,
            () => { built = true; return new Channel("telegram"); }, CancellationToken.None);

        Assert.Equal(new ChannelDelivery("telegram", DeliveryOutcome.Skipped, ManualHealthSend.NotConfiguredReason), delivery);
        Assert.False(built);
    }

    // ----- what the caller sees and what is recorded -----

    [Fact]
    public void The_result_is_ok_only_when_sent_and_carries_the_reason_otherwise()
    {
        var at = new DateTime(2026, 12, 9, 10, 7, 0, DateTimeKind.Utc);

        Assert.Equal(new ChannelTestView(at, true, 42, null),
            ManualHealthSend.View(new ChannelDelivery("smtp", DeliveryOutcome.Sent), at, 42));
        Assert.Equal(new ChannelTestView(at, false, 9, "Connection refused"),
            ManualHealthSend.View(new ChannelDelivery("smtp", DeliveryOutcome.Failed, "Connection refused"), at, 9));
        Assert.Equal(new ChannelTestView(at, false, 0, ManualHealthSend.NotConfiguredReason),
            ManualHealthSend.View(new ChannelDelivery("telegram", DeliveryOutcome.Skipped, ManualHealthSend.NotConfiguredReason), at, 0));
    }

    [Theory]
    [InlineData(" admin@int.test ", "admin@int.test")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_send_is_recorded_as_one_manual_alert_with_its_one_outcome(string? caller, string? sentBy)
    {
        var delivery = new ChannelDelivery("slack", DeliveryOutcome.Failed, "Connection refused");

        var row = ManualHealthSend.Record(Alert, T0.AddMinutes(7), delivery, caller);

        Assert.Same(Alert, row.Alert);
        Assert.Equal(T0.AddMinutes(7), row.FiredAt);
        Assert.Equal([delivery], row.Deliveries);
        Assert.True(row.Manual);
        Assert.Equal(sentBy, row.SentBy);
        Assert.Equal(7L, row.Alert.Health!.EventId); // linked to its event, like the watcher's own alerts
    }

    // ----- the event log -----

    private static AlertHistoryRow History(long id, int minute, bool manual = false, string? sentBy = null) =>
        new(id, T0.AddMinutes(minute), "Health", null, null, null, null, null, "Valkey is down.", null, 0,
            "Valkey", "status", "crit", false, [new AlertDeliveryRow("slack", "sent", null)], 1, manual, sentBy);

    [Fact]
    public void A_manual_send_lists_beside_the_watchers_alerts_marked_manual_with_who_sent_it()
    {
        var by = HealthEventViews.AlertsByEvent(
            [new HealthEventRow(1, "Valkey", "status", "crit", "Valkey is down.", T0, null)],
            [History(11, 7, manual: true, sentBy: "admin@int.test"), History(10, 1, sentBy: "ignored@int.test")]);

        Assert.Equal([(10L, false, (string?)null), (11L, true, "admin@int.test")],
            by[1].Select(a => (a.Id, a.Manual, a.SentBy)));
    }

    [Fact]
    public async Task The_event_log_serves_a_manual_send_marked_manual()
    {
        using var app = new ApiFactory();
        app.HealthEvents.Events.Add(new HealthEventRow(1, "Valkey", "status", "crit", "Valkey is down.", T0, null));
        app.HealthEvents.Alerts.AddRange([History(10, 1), History(11, 7, manual: true, sentBy: "admin@int.test")]);
        using var client = app.CreateAuthedClient("admin-1");

        var view = await client.GetFromJsonAsync<HealthEventsView>("/api/health/events");

        var alerts = Assert.Single(view!.Events).Alerts;
        Assert.Equal([(false, (string?)null), (true, "admin@int.test")], alerts.Select(a => (a.Manual, a.SentBy)));
    }

    // ----- refused requests record nothing -----

    [Fact]
    public async Task An_unknown_event_is_not_found_and_records_nothing()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient("admin-1");

        var response = await client.PostAsync("/api/health/events/404/send/slack", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(app.Recorded.Alerts);
    }

    [Fact]
    public async Task An_unknown_channel_type_is_not_found_and_records_nothing()
    {
        using var app = new ApiFactory();
        app.HealthEvents.Events.Add(new HealthEventRow(1, "Valkey", "status", "crit", "Valkey is down.", T0, null));
        using var client = app.CreateAuthedClient("admin-1");

        var response = await client.PostAsync("/api/health/events/1/send/pager", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(app.Recorded.Alerts);
    }

    [Fact]
    public async Task A_non_admin_is_refused_and_records_nothing()
    {
        using var app = new ApiFactory(role: Role.Editor);
        app.HealthEvents.Events.Add(new HealthEventRow(1, "Valkey", "status", "crit", "Valkey is down.", T0, null));
        using var client = app.CreateAuthedClient("editor-1");

        var response = await client.PostAsync("/api/health/events/1/send/smtp", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(app.Recorded.Alerts);
    }
}
