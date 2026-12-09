using System.Net;
using System.Net.Http.Json;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The delivery outcomes of health alerts on the health-event log (TOBS-101): an alert belongs to the event whose id it
/// recorded, only when it also names that event's component and rule and fired no earlier than the event started;
/// each event lists its alerts oldest first with every channel's outcome; and the endpoint serves them to
/// administrators only, asking the alert history about exactly the warnings it serves.
/// </summary>
public sealed class HealthEventAlertsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(int seconds) => T0.AddSeconds(seconds);

    private static HealthEventRow Event(long id, string component = "Valkey", string rule = "status", string severity = "crit",
        int start = 0, int? end = null) =>
        new(id, component, rule, severity, "Valkey is down.", At(start), end is { } e ? At(e) : null);

    private static AlertHistoryRow Alert(long id, long? eventId, int firedAt, bool resolved = false,
        string component = "Valkey", string rule = "status", string kind = "Health", string severity = "crit",
        params AlertDeliveryRow[] deliveries) =>
        new(id, At(firedAt), kind, null, null, null, null, null, "Valkey is down.", null, 0,
            component, rule, severity, resolved, deliveries, eventId);

    private static readonly AlertDeliveryRow[] Mixed =
    [
        new("smtp", "sent", null),
        new("slack", "failed", "Response status code does not indicate success: 502."),
        new("telegram", "skipped", "Reachback channel refused under Enforcing mode."),
        new("webhook", "not-routed", "Not routed to this channel for this alert kind."),
    ];

    // ----- matching -----

    [Fact]
    public void Alerts_attach_to_the_event_they_recorded_oldest_first()
    {
        var events = new[] { Event(1, end: 300), Event(2, component: "Postgres", start: 500) };
        var alerts = new[]
        {
            Alert(11, 1, 330, resolved: true, severity: "crit"),
            Alert(10, 1, 60, deliveries: Mixed),
            Alert(12, 2, 560, component: "Postgres"),
        };

        var by = HealthEventViews.AlertsByEvent(events, alerts);

        Assert.Equal([10L, 11L], by[1].Select(a => a.Id));
        Assert.Equal([false, true], by[1].Select(a => a.Resolved));
        Assert.Equal(At(60), by[1][0].AtUtc);
        Assert.Equal("crit", by[1][0].Severity);
        Assert.Equal(
            [
                new AlertDeliveryView("smtp", "sent", null),
                new AlertDeliveryView("slack", "failed", "Response status code does not indicate success: 502."),
                new AlertDeliveryView("telegram", "skipped", "Reachback channel refused under Enforcing mode."),
                new AlertDeliveryView("webhook", "not-routed", "Not routed to this channel for this alert kind."),
            ],
            by[1][0].Deliveries);
        Assert.Equal([12L], by[2].Select(a => a.Id));
    }

    [Fact]
    public void Same_time_alerts_order_by_id()
    {
        var by = HealthEventViews.AlertsByEvent([Event(1)], [Alert(21, 1, 60, resolved: true), Alert(20, 1, 60)]);
        Assert.Equal([20L, 21L], by[1].Select(a => a.Id));
    }

    [Theory]
    [InlineData(null, 60, "Valkey", "status", "Health")]       // recorded before the event id was kept
    [InlineData(9L, 60, "Valkey", "status", "Health")]         // an event not on the page
    [InlineData(1L, 60, "Postgres", "status", "Health")]       // another component: the id was reused
    [InlineData(1L, 60, "Valkey", "freshness", "Health")]      // another rule: the id was reused
    [InlineData(1L, -1, "Valkey", "status", "Health")]         // fired before the event began: the id was reused
    [InlineData(1L, 60, "Valkey", "status", "NewIssue")]       // not a health alert at all
    public void An_alert_that_does_not_match_its_event_is_left_out(long? eventId, int firedAt, string component, string rule, string kind)
    {
        var by = HealthEventViews.AlertsByEvent([Event(1)], [Alert(10, eventId, firedAt, component: component, rule: rule, kind: kind)]);
        Assert.Empty(by);
    }

    [Fact]
    public void A_missing_resolved_flag_reads_as_the_opening_alert()
    {
        var row = Alert(10, 1, 60) with { HealthResolved = null, HealthSeverity = null };
        var alert = Assert.Single(HealthEventViews.AlertsByEvent([Event(1)], [row])[1]);
        Assert.False(alert.Resolved);
        Assert.Null(alert.Severity);
    }

    [Fact]
    public void The_view_puts_each_events_alerts_beside_it_and_none_elsewhere()
    {
        var settings = HealthWatchSettings.From(null, "45", "60", "90", new HealthThresholds(10, 30));
        var rows = new[] { Event(1, end: 300), Event(2, component: "Retention", rule: "purge", severity: "info", start: 400, end: 400) };

        var v = HealthEventViews.Build(rows, settings, 24, At(1000), [Alert(10, 1, 60), Alert(11, 1, 330, resolved: true)]);

        Assert.Equal([2L, 1L], v.Events.Select(e => e.Id));
        Assert.Empty(v.Events[0].Alerts);
        Assert.Equal([10L, 11L], v.Events[1].Alerts.Select(a => a.Id));
        Assert.Empty(HealthEventViews.Build(rows, settings, 24, At(1000)).Events[1].Alerts); // no alerts read: none shown
    }

    // ----- endpoint -----

    [Fact]
    public async Task Each_event_carries_its_alerts_with_every_channel_outcome()
    {
        using var app = new ApiFactory();
        app.HealthEvents.Events.AddRange(
        [
            Event(1, start: 0, end: 300),
            Event(2, component: "Retention", rule: "purge", severity: "info", start: 400, end: 400),
            Event(3, component: "Ingest", rule: "freshness", severity: "warn", start: 500),
        ]);
        app.HealthEvents.Alerts.AddRange(
        [
            Alert(10, 1, 60, deliveries: Mixed),
            Alert(11, 1, 330, resolved: true, deliveries: [new AlertDeliveryRow("smtp", "sent", null)]),
            Alert(12, 3, 560, component: "Ingest", rule: "freshness", severity: "warn"),
        ]);
        using var client = app.CreateAuthedClient("admin-1");

        var view = await client.GetFromJsonAsync<HealthEventsView>("/api/health/events");

        Assert.Equal([3L, 2L, 1L], view!.Events.Select(e => e.Id));
        var ongoing = view.Events[0];
        var alert = Assert.Single(ongoing.Alerts);
        Assert.Equal((12L, false, "warn"), (alert.Id, alert.Resolved, alert.Severity));
        Assert.Empty(alert.Deliveries); // no channel was enabled
        Assert.Empty(view.Events[1].Alerts); // a purge never alerts
        var closed = view.Events[2];
        Assert.Equal([false, true], closed.Alerts.Select(a => a.Resolved));
        Assert.Equal(["sent", "failed", "skipped", "not-routed"], closed.Alerts[0].Deliveries.Select(d => d.Outcome));
        Assert.Equal("Response status code does not indicate success: 502.", closed.Alerts[0].Deliveries[1].Reason);
        Assert.Equal([new AlertDeliveryView("smtp", "sent", null)], closed.Alerts[1].Deliveries);
        // Only the warnings served are looked up; an informational event cannot have raised an alert.
        Assert.Equal([1L, 3L], app.HealthEvents.AskedFor!.Order());
    }

    [Fact]
    public async Task An_empty_log_serves_no_events()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient("admin-1");

        var view = await client.GetFromJsonAsync<HealthEventsView>("/api/health/events?hours=6");

        Assert.Empty(view!.Events);
        Assert.Equal(6, view.Hours);
        Assert.False(view.WatcherEnabled); // the fast-lane host turns the watcher off
        Assert.Empty(app.HealthEvents.AskedFor!);
    }

    [Fact]
    public async Task Delivery_outcomes_are_refused_without_AdministerInstance()
    {
        using var app = new ApiFactory(role: Domain.Role.Editor);
        app.HealthEvents.Events.Add(Event(1));
        app.HealthEvents.Alerts.Add(Alert(10, 1, 60, deliveries: Mixed));
        using var client = app.CreateAuthedClient("editor-1");

        var response = await client.GetAsync("/api/health/events");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(app.HealthEvents.AskedFor); // refused before anything was read
    }
}
