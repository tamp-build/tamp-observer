using System.Net;
using System.Net.Http.Json;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The alert history endpoints against a real Postgres (TOBS-99): the project's alerts come back newest first with
/// each channel's outcome and the service and version resolved, page by cursor to the end, stay inside their project,
/// and an Issue's detail reads its latest alert. The health-event log shows the alerts each event raised (TOBS-101).
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class AlertHistoryEndpointTests(PostgresApiFixture fx)
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static DispatchedAlert Fired(Guid project, Guid service, Guid issue, DateTimeOffset at,
        AlertKind kind = AlertKind.NewIssue, long? shortId = 3, params ChannelDelivery[] deliveries) =>
        new(new AlertEvent(kind, project, service, issue, "fp", "Boom", "TimeoutException", 5, 2, ShortId: shortId), at, deliveries);

    [Fact]
    public async Task History_is_newest_first_with_outcomes_and_resolved_names()
    {
        var project = await fx.NewProjectAsync();
        var other = await fx.NewProjectAsync();
        var service = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "checkout-api" };
        await fx.StoreAsync(service,
            new ServiceVersion { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = service.Id, VersionString = "1.4.2", Sequence = 2 });
        var issue = Guid.NewGuid();
        var recorder = new PostgresAlertRecorder(fx.ConnectionString);
        await recorder.RecordAsync([
            Fired(project.Id, service.Id, issue, T0, deliveries: [new ChannelDelivery("smtp", DeliveryOutcome.Sent)]),
            Fired(project.Id, service.Id, issue, T0.AddMinutes(5), AlertKind.RegressedIssue, deliveries:
            [
                new ChannelDelivery("smtp", DeliveryOutcome.Failed, "Connection refused"),
                new ChannelDelivery("slack", DeliveryOutcome.Skipped, "Reachback channel refused under Enforcing mode."),
            ]),
            Fired(other.Id, Guid.NewGuid(), Guid.NewGuid(), T0.AddMinutes(9)),
        ]);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        var alerts = await viewer.GetFromJsonAsync<AlertsView>($"/api/projects/{project.Id}/alerts");

        Assert.Equal(["RegressedIssue", "NewIssue"], alerts!.History.Select(h => h.Kind));
        Assert.Null(alerts.NextCursor);
        var newest = alerts.History[0];
        Assert.Equal((issue, 3L, "Boom", T0.AddMinutes(5)), (newest.IssueId, newest.IssueShortId!.Value, newest.Title, newest.AtUtc));
        Assert.Equal((service.Id, "checkout-api", 2L, "1.4.2", 5L),
            (newest.ServiceId, newest.ServiceName, newest.VersionSequence, newest.Version, newest.Count));
        Assert.Equal(
            [
                new AlertDeliveryView("smtp", "failed", "Connection refused"),
                new AlertDeliveryView("slack", "skipped", "Reachback channel refused under Enforcing mode."),
            ],
            newest.Deliveries);
        Assert.Equal([new AlertDeliveryView("smtp", "sent", null)], alerts.History[1].Deliveries);
    }

    [Fact]
    public async Task History_pages_by_cursor_to_the_end()
    {
        var project = await fx.NewProjectAsync();
        var service = Guid.NewGuid();
        await new PostgresAlertRecorder(fx.ConnectionString).RecordAsync(
            [.. Enumerable.Range(0, 5).Select(i => Fired(project.Id, service, Guid.NewGuid(), T0.AddMinutes(i)))]);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        var ids = new List<long>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var url = $"/api/projects/{project.Id}/alerts?limit=2" + (cursor is null ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
            var page = await viewer.GetFromJsonAsync<AlertsView>(url);
            ids.AddRange(page!.History.Select(h => h.Id));
            Assert.All(page.History, h => Assert.Null(h.ServiceName)); // a service with no document reads as unknown
            cursor = page.NextCursor;
            pages++;
        } while (cursor is not null);

        Assert.Equal(3, pages);
        Assert.Equal(ids.OrderByDescending(i => i), ids);
        Assert.Equal(5, ids.Distinct().Count());

        var before = await viewer.GetFromJsonAsync<AlertsView>(
            $"/api/projects/{project.Id}/alerts?before={Uri.EscapeDataString(T0.AddMinutes(2).ToString("O"))}");
        Assert.Equal([T0.AddMinutes(1), T0], before!.History.Select(h => h.AtUtc));
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.GetAsync($"/api/projects/{project.Id}/alerts?cursor=x")).StatusCode);
    }

    [Fact]
    public async Task Issue_detail_reads_its_latest_alert()
    {
        var project = await fx.NewProjectAsync();
        var issue = Guid.NewGuid();
        var quiet = Guid.NewGuid();
        await new PostgresAlertRecorder(fx.ConnectionString).RecordAsync([
            Fired(project.Id, Guid.NewGuid(), issue, T0, deliveries: [new ChannelDelivery("smtp", DeliveryOutcome.Sent)]),
            Fired(project.Id, Guid.NewGuid(), issue, T0.AddHours(1), AlertKind.RegressedIssue,
                deliveries: [new ChannelDelivery("smtp", DeliveryOutcome.NotRouted, AlertDispatcher.NotRoutedReason)]),
        ]);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        var last = await viewer.GetFromJsonAsync<IssueLastAlertView>($"/api/projects/{project.Id}/issues/{issue}/last-alert");
        var none = await viewer.GetFromJsonAsync<IssueLastAlertView>($"/api/projects/{project.Id}/issues/{quiet}/last-alert");
        // Another project that exists (an unknown one is a 404, TOBS-146) does not see this project's alerts.
        var other = await fx.NewProjectAsync();
        var elsewhere = await viewer.GetFromJsonAsync<IssueLastAlertView>($"/api/projects/{other.Id}/issues/{issue}/last-alert");

        Assert.Equal(("RegressedIssue", T0.AddHours(1), "not-routed"),
            (last!.Latest!.Kind, last.Latest.AtUtc, Assert.Single(last.Latest.Deliveries).Outcome));
        Assert.Null(none!.Latest);
        Assert.Null(elsewhere!.Latest);
    }

    [Fact]
    public async Task Health_events_carry_the_alerts_they_raised_with_each_outcome()
    {
        // The log is instance-wide and the host's own watcher may write to it, so this event has a component of its own.
        var component = "it-" + Guid.NewGuid().ToString("N")[..8];
        var started = DateTimeOffset.UtcNow.AddMinutes(-10);
        await HealthEventSchema.EnsureAsync(fx.ConnectionString);
        var (opened, _) = await HealthEventLog.OpenAsync(fx.ConnectionString, component, "status", "crit", "down", started);
        var closed = await HealthEventLog.CloseAsync(fx.ConnectionString, opened.Id, started.AddMinutes(5));
        var (quiet, _) = await HealthEventLog.OpenAsync(fx.ConnectionString, component, "freshness", "warn", "slow", started);
        await HealthEventLog.CloseAsync(fx.ConnectionString, quiet.Id, started.AddMinutes(1));
        var recorder = new PostgresAlertRecorder(fx.ConnectionString);
        await recorder.RecordAsync([
            new DispatchedAlert(AlertEvent.ForHealth(HealthWatcher.Alert(opened)), started.AddMinutes(1),
            [
                new ChannelDelivery("smtp", DeliveryOutcome.Sent),
                new ChannelDelivery("slack", DeliveryOutcome.Failed, "Connection refused"),
            ]),
            new DispatchedAlert(AlertEvent.ForHealth(HealthWatcher.Alert(closed!)), started.AddMinutes(6),
                [new ChannelDelivery("smtp", DeliveryOutcome.NotRouted, AlertDispatcher.NotRoutedReason)]),
        ]);
        using var admin = fx.As(PostgresApiFixture.AdminEmail);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        var view = await admin.GetFromJsonAsync<HealthEventsView>("/api/health/events");

        var ev = Assert.Single(view!.Events, e => e.Id == opened.Id);
        Assert.Equal([false, true], ev.Alerts.Select(a => a.Resolved));
        Assert.Equal(
            [new AlertDeliveryView("smtp", "sent", null), new AlertDeliveryView("slack", "failed", "Connection refused")],
            ev.Alerts[0].Deliveries);
        Assert.Equal("not-routed", Assert.Single(ev.Alerts[1].Deliveries).Outcome);
        Assert.Empty(Assert.Single(view.Events, e => e.Id == quiet.Id).Alerts); // raised nothing that was recorded
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/health/events")).StatusCode);
    }
}
