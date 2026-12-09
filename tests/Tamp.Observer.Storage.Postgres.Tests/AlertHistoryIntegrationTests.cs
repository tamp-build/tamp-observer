using Tamp.Observer.Tests.Shared;
using Marten;
using Npgsql;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// The alert history against a real Postgres (TOBS-99): the table is created idempotently, reads before it exists are
/// empty, each alert keeps its per-channel outcomes, a project's history pages newest first without skipping or
/// repeating, an Issue's latest alert reads back, and the retention pass prunes alerts past their own keep window and
/// reports them in the retention inventory.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AlertHistoryIntegrationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly Guid Service = Guid.NewGuid();
    private string _conn = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync(); // several tests start before the table exists
    }

    public Task DisposeAsync() => pg.DropDatabaseAsync(_conn);

    private static AlertEvent Issue(Guid issueId, AlertKind kind = AlertKind.NewIssue, long? shortId = 7, Guid? project = null) =>
        new(kind, project ?? Project, Service, issueId, "fp", "Boom", "TimeoutException", 3, 2, ShortId: shortId);

    private static DispatchedAlert Fired(AlertEvent alert, DateTimeOffset at, params ChannelDelivery[] deliveries) =>
        new(alert, at, deliveries);

    [Fact]
    public async Task Ensure_is_idempotent_and_safe_to_race()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => AlertHistorySchema.EnsureAsync(_conn)));
        await AlertHistorySchema.EnsureAsync(_conn);

        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM pg_indexes WHERE schemaname = 'observer' AND tablename = 'observer_alert'", conn);
        Assert.Equal(5L, await cmd.ExecuteScalarAsync()); // pkey, project, issue (partial), fired, health event (partial)
    }

    [Fact]
    public async Task Reads_before_the_table_exists_are_empty_not_errors()
    {
        var page = await AlertHistory.ProjectPageAsync(_conn, Project, 10);
        Assert.Empty(page.Rows);
        Assert.Null(page.NextCursor);
        Assert.Null(await AlertHistory.LatestForIssueAsync(_conn, Project, Guid.NewGuid()));
        Assert.Empty(await AlertHistory.HealthAsync(_conn, 10));
        Assert.Empty(await AlertHistory.ForHealthEventsAsync(_conn, [1L, 2L]));
        Assert.Equal(0, await AlertHistorySchema.PruneAsync(_conn, T0));
    }

    [Fact]
    public async Task An_alert_keeps_its_fields_and_every_channel_outcome()
    {
        var issue = Guid.NewGuid();
        var recorder = new PostgresAlertRecorder(_conn); // ensures the table itself on the first write
        await recorder.RecordAsync([Fired(Issue(issue), T0,
            new ChannelDelivery("smtp", DeliveryOutcome.Sent),
            new ChannelDelivery("slack", DeliveryOutcome.Failed, "Response status code does not indicate success: 500."),
            new ChannelDelivery("telegram", DeliveryOutcome.Skipped, "Reachback channel refused under Enforcing mode."))]);

        var row = Assert.Single((await AlertHistory.ProjectPageAsync(_conn, Project, 10)).Rows);
        Assert.Equal(
            (T0, "NewIssue", (Guid?)Project, (Guid?)Service, (Guid?)issue, (long?)7, (long?)2, "Boom", "TimeoutException", 3L),
            (row.FiredAt, row.Kind, row.ProjectId, row.ServiceId, row.IssueId, row.IssueShortId, row.VersionSequence, row.Title, row.ErrorType, row.Count));
        Assert.Null(row.HealthComponent);
        Assert.Equal(
            [
                new AlertDeliveryRow("smtp", "sent", null),
                new AlertDeliveryRow("slack", "failed", "Response status code does not indicate success: 500."),
                new AlertDeliveryRow("telegram", "skipped", "Reachback channel refused under Enforcing mode."),
            ],
            row.Deliveries);
    }

    [Fact]
    public async Task A_health_alert_is_instance_wide_and_not_in_any_project_history()
    {
        var health = new HealthAlert("Valkey", "status", "crit", "Valkey is down.", T0, T0.AddMinutes(4));
        await new PostgresAlertRecorder(_conn).RecordAsync([Fired(AlertEvent.ForHealth(health), T0.AddMinutes(4))]);

        Assert.Empty((await AlertHistory.ProjectPageAsync(_conn, Guid.Empty, 10)).Rows);
        var row = Assert.Single(await AlertHistory.HealthAsync(_conn, 10));
        Assert.Equal(("Health", (Guid?)null, (Guid?)null, "Valkey", "status", "crit", (bool?)true),
            (row.Kind, row.ProjectId, row.IssueId, row.HealthComponent, row.HealthRule, row.HealthSeverity, row.HealthResolved));
        Assert.Empty(row.Deliveries); // no channel was enabled
    }

    private static DispatchedAlert HealthFired(long? eventId, DateTimeOffset at, bool resolved = false, string component = "Valkey",
        params ChannelDelivery[] deliveries) =>
        Fired(AlertEvent.ForHealth(new HealthAlert(component, "status", "crit", "Valkey is down.", T0,
            resolved ? at : null, eventId)), at, deliveries);

    [Fact]
    public async Task Health_alerts_read_back_by_the_event_that_raised_them()
    {
        var recorder = new PostgresAlertRecorder(_conn);
        await recorder.RecordAsync([
            HealthFired(1, T0.AddMinutes(1), deliveries:
            [
                new ChannelDelivery("smtp", DeliveryOutcome.Sent),
                new ChannelDelivery("slack", DeliveryOutcome.Failed, "Connection refused"),
            ]),
            HealthFired(1, T0.AddMinutes(5), resolved: true),
            HealthFired(2, T0.AddMinutes(2), component: "Postgres"),
            HealthFired(3, T0.AddMinutes(3)),          // an event not asked about
            HealthFired(null, T0.AddMinutes(4)),       // an alert sent from no logged event
            Fired(Issue(Guid.NewGuid()), T0.AddMinutes(1)),
        ]);

        var rows = await AlertHistory.ForHealthEventsAsync(_conn, [1L, 2L, 2L, 99L]);

        Assert.Equal([(1L, false), (2L, false), (1L, true)], rows.Select(r => (r.HealthEventId!.Value, r.HealthResolved!.Value)));
        Assert.Equal(["Valkey", "Postgres", "Valkey"], rows.Select(r => r.HealthComponent!));
        Assert.Equal(
            [new AlertDeliveryRow("smtp", "sent", null), new AlertDeliveryRow("slack", "failed", "Connection refused")],
            rows[0].Deliveries);
        Assert.Empty(await AlertHistory.ForHealthEventsAsync(_conn, []));
        Assert.Null(Assert.Single(await AlertHistory.HealthAsync(_conn, 1)).HealthEventId); // other reads leave it unset
    }

    [Fact]
    public async Task Each_event_reads_back_at_most_its_newest_few_alerts()
    {
        var count = AlertHistory.MaxAlertsPerHealthEvent + 2;
        await new PostgresAlertRecorder(_conn).RecordAsync(
            [.. Enumerable.Range(0, count).Select(i => HealthFired(7, T0.AddMinutes(i)))]);

        var rows = await AlertHistory.ForHealthEventsAsync(_conn, [7L]);

        Assert.Equal(
            [.. Enumerable.Range(2, AlertHistory.MaxAlertsPerHealthEvent).Select(i => T0.AddMinutes(i))],
            rows.Select(r => r.FiredAt));
    }

    [Fact]
    public async Task A_table_made_before_the_event_id_reads_nothing_until_a_writer_adds_it()
    {
        await AlertHistorySchema.EnsureAsync(_conn);
        await using (var conn = new NpgsqlConnection(_conn))
        {
            await conn.OpenAsync();
            await using var drop = new NpgsqlCommand(
                "DROP INDEX observer.observer_alert_health_event; ALTER TABLE observer.observer_alert DROP COLUMN health_event_id", conn);
            await drop.ExecuteNonQueryAsync();
        }

        Assert.Empty(await AlertHistory.ForHealthEventsAsync(_conn, [1L]));

        await new PostgresAlertRecorder(_conn).RecordAsync([HealthFired(1, T0.AddMinutes(1))]); // ensures, adding the column
        Assert.Equal(1L, Assert.Single(await AlertHistory.ForHealthEventsAsync(_conn, [1L])).HealthEventId);
    }

    private static DispatchedAlert ManualFired(long eventId, DateTimeOffset at, string? sentBy = "admin@int.test") =>
        HealthFired(eventId, at, deliveries: [new ChannelDelivery("slack", DeliveryOutcome.Sent)]) with { Manual = true, SentBy = sentBy };

    [Fact]
    public async Task Manual_sends_read_back_marked_and_capped_apart_from_the_watchers_alerts()
    {
        var manual = AlertHistory.MaxManualSendsPerHealthEvent + 2;
        await new PostgresAlertRecorder(_conn).RecordAsync([
            HealthFired(5, T0.AddMinutes(1)) with { SentBy = "not-kept@int.test" }, // only a manual send keeps a sender
            .. Enumerable.Range(0, manual).Select(i => ManualFired(5, T0.AddMinutes(2 + i))),
            HealthFired(5, T0.AddMinutes(30), resolved: true),
        ]);

        var rows = await AlertHistory.ForHealthEventsAsync(_conn, [5L]);

        // Both of the watcher's alerts survive however many manual sends there were; the manual ones keep the newest.
        Assert.Equal(
            [
                (T0.AddMinutes(1), false, (string?)null),
                .. Enumerable.Range(2 + manual - AlertHistory.MaxManualSendsPerHealthEvent, AlertHistory.MaxManualSendsPerHealthEvent)
                    .Select(m => (T0.AddMinutes(m), true, (string?)"admin@int.test")),
                (T0.AddMinutes(30), false, (string?)null),
            ],
            rows.Select(r => (r.FiredAt, r.Manual, r.SentBy)));
        Assert.All(rows, r => Assert.Equal(5L, r.HealthEventId));
        Assert.Equal(new AlertDeliveryRow("slack", "sent", null), Assert.Single(rows[1].Deliveries));
    }

    [Fact]
    public async Task A_table_made_before_the_manual_columns_reads_as_automatic_until_a_writer_adds_them()
    {
        await new PostgresAlertRecorder(_conn).RecordAsync([HealthFired(1, T0.AddMinutes(1))]);
        await using (var conn = new NpgsqlConnection(_conn))
        {
            await conn.OpenAsync();
            await using var drop = new NpgsqlCommand(
                "ALTER TABLE observer.observer_alert DROP COLUMN manual, DROP COLUMN sent_by", conn);
            await drop.ExecuteNonQueryAsync();
        }

        var old = Assert.Single(await AlertHistory.ForHealthEventsAsync(_conn, [1L]));
        Assert.Equal((1L, false, (string?)null), (old.HealthEventId!.Value, old.Manual, old.SentBy));

        await new PostgresAlertRecorder(_conn).RecordAsync([ManualFired(1, T0.AddMinutes(2))]); // ensures, adding them
        Assert.Equal(
            [(T0.AddMinutes(1), false, (string?)null), (T0.AddMinutes(2), true, "admin@int.test")],
            (await AlertHistory.ForHealthEventsAsync(_conn, [1L])).Select(r => (r.FiredAt, r.Manual, r.SentBy)));
    }

    [Fact]
    public async Task History_pages_newest_first_without_skipping_or_repeating()
    {
        var recorder = new PostgresAlertRecorder(_conn);
        // Five alerts, two fired at the same instant (the id breaks the tie), plus one of another project.
        var at = new[] { T0, T0.AddMinutes(1), T0.AddMinutes(2), T0.AddMinutes(2), T0.AddMinutes(3) };
        await recorder.RecordAsync([.. at.Select(t => Fired(Issue(Guid.NewGuid()), t))]);
        await recorder.RecordAsync([Fired(Issue(Guid.NewGuid(), project: Guid.NewGuid()), T0.AddMinutes(9))]);

        var seen = new List<AlertHistoryRow>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await AlertHistory.ProjectPageAsync(_conn, Project, 2, cursor);
            seen.AddRange(page.Rows);
            cursor = page.NextCursor;
            pages++;
        } while (cursor is not null);

        Assert.Equal(3, pages);
        Assert.Equal(5, seen.Select(r => r.Id).Distinct().Count());
        Assert.Equal(seen.OrderByDescending(r => r.FiredAt).ThenByDescending(r => r.Id).Select(r => r.Id), seen.Select(r => r.Id));
        Assert.All(seen, r => Assert.Equal(Project, r.ProjectId));

        // before: only what fired strictly earlier.
        var before = await AlertHistory.ProjectPageAsync(_conn, Project, 10, before: T0.AddMinutes(2));
        Assert.Equal([T0.AddMinutes(1), T0], before.Rows.Select(r => r.FiredAt));
    }

    [Fact]
    public async Task An_issues_latest_alert_reads_back_within_its_project()
    {
        var issue = Guid.NewGuid();
        var recorder = new PostgresAlertRecorder(_conn);
        await recorder.RecordAsync([Fired(Issue(issue), T0), Fired(Issue(Guid.NewGuid()), T0.AddHours(2))]);
        await recorder.RecordAsync([Fired(Issue(issue, AlertKind.RegressedIssue), T0.AddHours(1), new ChannelDelivery("smtp", DeliveryOutcome.Sent))]);

        var latest = await AlertHistory.LatestForIssueAsync(_conn, Project, issue);
        Assert.Equal(("RegressedIssue", T0.AddHours(1)), (latest!.Kind, latest.FiredAt));
        Assert.Null(await AlertHistory.LatestForIssueAsync(_conn, Guid.NewGuid(), issue)); // another project's id
    }

    [Fact]
    public async Task Retention_prunes_alerts_past_their_own_window_and_reports_them()
    {
        await RollupSchema.EnsureAsync(_conn);
        await HealthEventSchema.EnsureAsync(_conn);
        using var docs = ObserverStore.For(_conn);
        var now = DateTimeOffset.UtcNow;
        var recorder = new PostgresAlertRecorder(_conn);
        var old = Guid.NewGuid();
        var recent = Guid.NewGuid();
        await recorder.RecordAsync([Fired(Issue(old), now.AddDays(-31)), Fired(Issue(recent), now.AddDays(-29))]);

        var status = await RetentionRunner.RunOnceAsync(_conn, docs,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1), TimeSpan.FromDays(30), TimeSpan.FromDays(30)), now);

        Assert.Null(status.LastError);
        Assert.Equal((30, 1L), (status.AlertRetentionDays, status.LastAlertsRemoved));
        Assert.Null(await AlertHistory.LatestForIssueAsync(_conn, Project, old));
        Assert.NotNull(await AlertHistory.LatestForIssueAsync(_conn, Project, recent));
        var purge = Assert.Single(await HealthEventLog.RecentAsync(_conn, now.AddMinutes(-1), 10), r => r.Rule == "purge");
        Assert.Contains("removed 1 alerts in 1 pass.", purge.Message);

        // Without a keep window the history is left alone.
        var none = await RetentionRunner.RunOnceAsync(_conn, docs,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1)), now.AddDays(5));
        Assert.Equal((0, 0L), (none.AlertRetentionDays, none.LastAlertsRemoved));
        Assert.NotNull(await AlertHistory.LatestForIssueAsync(_conn, Project, recent));
    }

    [Fact]
    public async Task Inventory_reports_the_alert_history_as_its_own_type()
    {
        var missing = (await RetentionInventory.ReadAsync(_conn)).Single(r => r.Type == "alerts");
        Assert.Equal((null, null), (missing.SizeBytes, missing.OldestUnixNano));

        await new PostgresAlertRecorder(_conn).RecordAsync([Fired(Issue(Guid.NewGuid()), T0), Fired(Issue(Guid.NewGuid()), T0.AddDays(1))]);
        var row = (await RetentionInventory.ReadAsync(_conn)).Single(r => r.Type == "alerts");
        Assert.True(row.SizeBytes > 0);
        Assert.Equal(T0.ToUnixTimeMilliseconds(), row.OldestUnixNano!.Value / 1_000_000L);
    }
}

/// <summary>The alert history's paging cursor (TOBS-99). Fast lane: no database.</summary>
public sealed class AlertHistoryCursorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Cursors_round_trip_and_malformed_ones_are_refused()
    {
        var row = new AlertHistoryRow(42, T0.AddTicks(1230), "NewIssue", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, 1, "t", null, 1,
            null, null, null, null, []);
        var parsed = AlertHistory.ParseCursor(AlertHistory.Cursor(row));
        Assert.Equal((T0.AddTicks(1230), 42L), parsed!.Value); // whole microseconds survive exactly
        Assert.Null(AlertHistory.ParseCursor(null));
        Assert.Null(AlertHistory.ParseCursor("nope"));
        Assert.Null(AlertHistory.ParseCursor("1.2.3"));
        Assert.Null(AlertHistory.ParseCursor($"{long.MaxValue}.1"));
    }
}
