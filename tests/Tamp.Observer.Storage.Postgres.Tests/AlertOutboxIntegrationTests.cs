using Tamp.Observer.Tests.Shared;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// The alert outbox against a real Postgres (TOBS-128): the admit write puts an Issue's alert in the outbox in its own
/// transaction, numbered like the Issue; writing the same alert id again keeps one; concurrent workers never claim the
/// same alert; a lapsed claim is taken over and the old holder cannot record it; a failing channel is retried with
/// backoff and then recorded as failed, once, in the alert history; the health-event log writes an event's alert with
/// it; and delivered alerts are pruned on the history's window.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AlertOutboxIntegrationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private sealed class Channel(string name) : INotificationChannel
    {
        private int _calls;
        public string Name => name;
        public bool IsReachback => false;
        public int Calls => Volatile.Read(ref _calls);
        public bool Fails { get; set; }

        public Task SendAsync(AlertEvent alert, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _calls);
            return Fails ? Task.FromException(new HttpRequestException("502 (Bad Gateway)")) : Task.CompletedTask;
        }
    }

    private AlertDelivery Delivery(string source, IReadOnlyList<INotificationChannel> channels, AlertDeliveryOptions? options = null) =>
        new(new PostgresAlertOutbox(_conn, source),
            _ => Task.FromResult(new AlertChannelSet(channels, null, new EnforcementGate(EnforcementMode.Advisory))),
            options ?? new AlertDeliveryOptions(), NullLogger.Instance);

    private static Issue NewIssue(Guid project) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = project,
        ServiceId = Guid.NewGuid(),
        Fingerprint = "fp-" + Guid.NewGuid().ToString("N"),
        Title = "Boom",
        ErrorType = "BoomException",
        Status = IssueStatus.Unresolved,
        Count = 1,
        FirstSeenAtUtc = DateTimeOffset.UtcNow,
        LastSeenAtUtc = DateTimeOffset.UtcNow,
        FirstSeenVersionSequence = 1,
        LastSeenVersionSequence = 1,
    };

    private static AdmittedBatch Batch(Issue issue, Guid alertId) =>
        new([], [], [], [], [], [issue], Alerts: [new IssueAlertIntent(alertId, nameof(AlertKind.NewIssue), issue.Id, 1, 1)]);

    [Fact]
    public async Task The_admit_write_puts_the_alert_in_the_outbox_with_the_issue_and_its_short_number()
    {
        var project = Guid.NewGuid();
        var issue = NewIssue(project);
        var id = Guid.NewGuid();

        await new MartenEventSink(_store).WriteAsync(Batch(issue, id));

        var row = Assert.Single(await AlertOutbox.ListAsync(_conn));
        Assert.Equal((id, AlertSources.Evaluator, 0, (DateTimeOffset?)null), (row.Id, row.Source, row.Attempts, row.CompletedAt));
        Assert.Equal(
            new AlertEvent(AlertKind.NewIssue, project, issue.ServiceId, issue.Id, issue.Fingerprint, "Boom", "BoomException", 1, 1, ShortId: 1),
            row.Alert);
    }

    [Fact]
    public async Task An_admit_write_that_fails_leaves_no_alert()
    {
        var project = Guid.NewGuid();
        var issue = NewIssue(project);
        await new MartenEventSink(_store).WriteAsync(Batch(issue, Guid.NewGuid()));

        // The same Issue again with no version: refused as a conflict, so nothing in the batch lands, its alert included.
        var again = NewIssue(project);
        again.Id = issue.Id;
        again.Fingerprint = issue.Fingerprint;
        again.ServiceId = issue.ServiceId;
        await Assert.ThrowsAsync<IssueWriteConflictException>(() => new MartenEventSink(_store).WriteAsync(Batch(again, Guid.NewGuid())));

        Assert.Single(await AlertOutbox.ListAsync(_conn));
    }

    [Fact]
    public async Task The_same_alert_written_twice_is_kept_and_delivered_once_even_after_it_completed()
    {
        var id = Guid.NewGuid();
        var sink = new MartenEventSink(_store);
        await sink.WriteAsync(Batch(NewIssue(Guid.NewGuid()), id));
        await sink.WriteAsync(Batch(NewIssue(Guid.NewGuid()), id));
        Assert.Single(await AlertOutbox.ListAsync(_conn));

        var smtp = new Channel("smtp");
        Assert.Equal(1, await Delivery(AlertSources.Evaluator, [smtp]).DeliverDueAsync());

        // Written again after delivery (a retried admit): the completed alert keeps the id, so it is not sent again.
        await sink.WriteAsync(Batch(NewIssue(Guid.NewGuid()), id));
        Assert.Equal(0, await Delivery(AlertSources.Evaluator, [smtp]).DeliverDueAsync());
        Assert.Equal(1, smtp.Calls);
        Assert.NotNull(Assert.Single(await AlertOutbox.ListAsync(_conn)).CompletedAt);
    }

    [Fact]
    public async Task Concurrent_workers_never_claim_the_same_alert()
    {
        var sink = new MartenEventSink(_store);
        for (var i = 0; i < 12; i++)
            await sink.WriteAsync(Batch(NewIssue(Guid.NewGuid()), Guid.NewGuid()));

        var outboxes = Enumerable.Range(0, 4).Select(_ => new PostgresAlertOutbox(_conn, AlertSources.Evaluator)).ToList();
        var claimed = await Task.WhenAll(outboxes.Select(async o =>
        {
            var mine = new List<Guid>();
            while (await o.ClaimAsync(TimeSpan.FromMinutes(5)) is { } c)
                mine.Add(c.Id);
            return mine;
        }));

        var all = claimed.SelectMany(x => x).ToList();
        Assert.Equal(12, all.Count);
        Assert.Equal(12, all.Distinct().Count());
        // Another host's worker sees none of them.
        Assert.Null(await new PostgresAlertOutbox(_conn, AlertSources.Api).ClaimAsync(TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public async Task A_lapsed_claim_is_taken_over_and_the_old_holder_cannot_record_it()
    {
        await new MartenEventSink(_store).WriteAsync(Batch(NewIssue(Guid.NewGuid()), Guid.NewGuid()));
        var outbox = new PostgresAlertOutbox(_conn, AlertSources.Evaluator);

        var first = await outbox.ClaimAsync(TimeSpan.FromMilliseconds(300));
        Assert.NotNull(first);
        Assert.Null(await outbox.ClaimAsync(TimeSpan.FromMinutes(5))); // held
        await Task.Delay(800);
        var second = await outbox.ClaimAsync(TimeSpan.FromMinutes(5));
        Assert.NotNull(second);
        Assert.Equal(first.Id, second.Id);

        var record = new DispatchedAlert(first.Alert, first.RaisedAt, [new ChannelDelivery("smtp", DeliveryOutcome.Sent)]);
        Assert.False(await outbox.SaveProgressAsync(first, record.Deliveries));
        Assert.False(await outbox.RetryLaterAsync(first, 1, record.Deliveries, TimeSpan.Zero));
        Assert.False(await outbox.CompleteAsync(first, 1, record));
        Assert.True(await outbox.CompleteAsync(second, 1, record));
        Assert.False(await outbox.CompleteAsync(second, 1, record)); // once

        Assert.Single((await AlertHistory.ProjectPageAsync(_conn, first.Alert.ProjectId, 10)).Rows);
    }

    [Fact]
    public async Task A_failing_channel_is_retried_then_recorded_as_failed_once()
    {
        var issue = NewIssue(Guid.NewGuid());
        await new MartenEventSink(_store).WriteAsync(Batch(issue, Guid.NewGuid()));
        var smtp = new Channel("smtp");
        var webhook = new Channel("webhook") { Fails = true };
        var delivery = Delivery(AlertSources.Evaluator, [smtp, webhook], new AlertDeliveryOptions
        {
            MaxAttempts = 3,
            RetryBase = TimeSpan.FromMilliseconds(200),
            RetryMax = TimeSpan.FromMilliseconds(300),
        });

        Assert.Equal(1, await delivery.DeliverDueAsync());
        var pending = Assert.Single(await AlertOutbox.ListAsync(_conn));
        Assert.Equal(1, pending.Attempts);
        Assert.Null(pending.CompletedAt);
        Assert.Equal(DeliveryOutcome.Failed, pending.Deliveries.Single(d => d.Channel == "webhook").Outcome);
        Assert.Equal(0, await delivery.DeliverDueAsync()); // backing off
        Assert.Empty((await AlertHistory.ProjectPageAsync(_conn, issue.ProjectId, 10)).Rows);

        for (var i = 0; i < 40 && (await AlertOutbox.ListAsync(_conn)).Single().CompletedAt is null; i++)
        {
            await Task.Delay(100);
            await delivery.DeliverDueAsync();
        }

        var done = Assert.Single(await AlertOutbox.ListAsync(_conn));
        Assert.Equal(3, done.Attempts);
        Assert.NotNull(done.CompletedAt);
        Assert.Equal((1, 3), (smtp.Calls, webhook.Calls)); // smtp took it on the first attempt and was left alone
        var row = Assert.Single((await AlertHistory.ProjectPageAsync(_conn, issue.ProjectId, 10)).Rows);
        Assert.Equal(
            [
                new AlertDeliveryRow("smtp", "sent", null),
                new AlertDeliveryRow("webhook", "failed", "502 (Bad Gateway) (gave up after 3 attempts)"),
            ],
            row.Deliveries);
        Assert.Equal((issue.Id, (long?)1), (row.IssueId, row.IssueShortId));
    }

    [Fact]
    public async Task A_health_event_is_written_with_its_alert_and_closing_it_twice_keeps_one_resolve()
    {
        await HealthEventSchema.EnsureAsync(_conn);
        await AlertOutboxSchema.EnsureAsync(_conn);
        var started = DateTimeOffset.UtcNow.AddMinutes(-5);

        var (opened, created) = await HealthEventLog.OpenAsync(_conn, "Valkey", "status", "crit", "down", started, AlertSources.Api);
        Assert.True(created);
        var (_, again) = await HealthEventLog.OpenAsync(_conn, "Valkey", "status", "crit", "down", started, AlertSources.Api);
        Assert.False(again);
        Assert.NotNull(await HealthEventLog.CloseAsync(_conn, opened.Id, started.AddMinutes(2), AlertSources.Api));
        Assert.Null(await HealthEventLog.CloseAsync(_conn, opened.Id, started.AddMinutes(3), AlertSources.Api));
        // Without a source (the endpoint tests, the retention pass) nothing is written to the outbox.
        var (quiet, _) = await HealthEventLog.OpenAsync(_conn, "API", "restarts", "warn", "blip", started);

        var rows = await AlertOutbox.ListAsync(_conn, AlertSources.Api);
        Assert.Equal(
            [
                (AlertIntentIds.ForHealth(opened.Id, resolved: false), false),
                (AlertIntentIds.ForHealth(opened.Id, resolved: true), true),
            ],
            rows.Select(r => (r.Id, r.Alert.Health!.Resolved)));
        Assert.All(rows, r => Assert.Equal((AlertKind.Health, (long?)opened.Id), (r.Alert.Kind, r.Alert.Health!.EventId)));
        Assert.DoesNotContain(rows, r => r.Alert.Health!.EventId == quiet.Id);

        Assert.Equal(2, await Delivery(AlertSources.Api, []).DeliverDueAsync());
        var history = await AlertHistory.ForHealthEventsAsync(_conn, [opened.Id]);
        Assert.Equal([false, true], history.Select(h => h.HealthResolved!.Value));
    }

    [Fact]
    public async Task Delivered_alerts_are_pruned_on_the_window_and_pending_ones_never()
    {
        Assert.Equal(0, await AlertOutboxSchema.PruneAsync(_conn, DateTimeOffset.UtcNow)); // no table yet
        var sink = new MartenEventSink(_store);
        await sink.WriteAsync(Batch(NewIssue(Guid.NewGuid()), Guid.NewGuid()));
        Assert.Equal(1, await Delivery(AlertSources.Evaluator, []).DeliverDueAsync());
        await sink.WriteAsync(Batch(NewIssue(Guid.NewGuid()), Guid.NewGuid()));

        Assert.Equal(0, await AlertOutboxSchema.PruneAsync(_conn, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(1, await AlertOutboxSchema.PruneAsync(_conn, DateTimeOffset.UtcNow.AddMinutes(1)));
        Assert.Null(Assert.Single(await AlertOutbox.ListAsync(_conn)).CompletedAt);
    }

    [Fact]
    public void An_alert_round_trips_through_its_stored_form()
    {
        var issue = new AlertEvent(AlertKind.RegressedIssue, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fp", "Boom", null, 4, 2, ShortId: 9);
        Assert.Equal(issue, AlertOutbox.Deserialize(AlertOutbox.Serialize(issue)));
        var health = AlertEvent.ForHealth(new HealthAlert("Valkey", "status", "crit", "down",
            new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 9, 10, 5, 0, TimeSpan.Zero), 42));
        Assert.Equal(health, AlertOutbox.Deserialize(AlertOutbox.Serialize(health)));
    }
}
