using Tamp.Observer.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Alerting;
using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The health watcher on the real Postgres log and advisory lock (TOBS-33): two replicas tick against one database
/// and only the lock holder writes; a restarted watcher continues the open event and closes it without a
/// duplicate; each event's alert is written to the outbox with it (TOBS-128); and the events endpoint's reads see what
/// the watcher wrote.
/// </summary>
[Trait("Category", "Integration")]
public sealed class HealthWatcherIntegrationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    private string _conn = null!;

    // How long a poll waits for something the test set going in the background. Generous, because it only bounds a
    // failure: a passing run moves on as soon as the condition holds (TOBS-152).
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    // A database of its own per test: the tests read the whole event log and contend for its advisory lock. The schema
    // is applied up front, as the API does before its watcher starts (TOBS-152), so no tick runs DDL.
    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        using var docs = ObserverStore.For(_conn);
        await ObserverSchema.ApplyAsync(docs, _conn);
    }

    public Task DisposeAsync() => pg.DropDatabaseAsync(_conn);

    private sealed class Replica : IAsyncDisposable
    {
        public HealthWatcherTests.FakeTimeProvider Time { get; } = new(T0);
        public string ValkeyStatus { get; set; } = "crit";
        public int Observations { get; private set; }
        public PostgresSingleWriterLock Lock { get; }
        public HealthWatcher Watcher { get; }

        public Replica(string conn)
        {
            Lock = new PostgresSingleWriterLock(conn);
            Watcher = new HealthWatcher(
                HealthWatchSettings.From(null, null, null, null, HealthThresholds.Default),
                new PostgresHealthEventStore(conn), Lock,
                _ =>
                {
                    Observations++;
                    return Task.FromResult(new HealthObservation(View(ValkeyStatus), null));
                },
                NullLogger<HealthWatcher>.Instance, Time);
        }

        public async Task<bool> Tick()
        {
            var r = await Watcher.TickAsync(CancellationToken.None);
            Time.Advance(TimeSpan.FromSeconds(30));
            return r;
        }

        public ValueTask DisposeAsync() => Lock.DisposeAsync();
    }

    /// <summary>The Health alerts written to the outbox, oldest first.</summary>
    private Task<IReadOnlyList<AlertOutboxRow>> Outbox() => AlertOutbox.ListAsync(_conn, AlertSources.Api);

    private static HealthView View(string valkeyStatus) => new(
        "healthy", null, new HealthKpis(null, null, 0, null, 0, 0), [], null, null, HealthLogic.Tiers(false, "postgres", false),
        [new ComponentHealth("Valkey", "streams", valkeyStatus, null, null, null, null, null)], null,
        new RetentionView("ok", null, null, null, null, null, [], "note"));

    [Fact]
    public async Task Only_the_lock_holder_evaluates_and_writes()
    {
        await using var a = new Replica(_conn);
        await using var b = new Replica(_conn);
        for (var i = 0; i < 4; i++)
        {
            Assert.True(await a.Tick());
            Assert.False(await b.Tick());
        }

        Assert.Equal(0, b.Observations);
        Assert.Single(await HealthEventLog.OpenEventsAsync(_conn));
        Assert.False(Assert.Single(await Outbox()).Alert.Health!.Resolved);
    }

    [Fact]
    public async Task A_replica_that_takes_over_continues_the_open_event()
    {
        await using var a = new Replica(_conn);
        for (var i = 0; i < 3; i++) await a.Tick();
        var open = Assert.Single(await HealthEventLog.OpenEventsAsync(_conn));
        await a.DisposeAsync(); // the holder goes away

        await using var b = new Replica(_conn) { ValkeyStatus = "crit" };
        b.Time.SetUtcNow(a.Time.GetUtcNow());
        Assert.True(await b.Tick());
        Assert.True(await b.Tick());
        Assert.Equal(open, Assert.Single(await HealthEventLog.OpenEventsAsync(_conn)));
        Assert.Single(await Outbox()); // not opened again

        b.ValkeyStatus = "ok";
        for (var i = 0; i < 3; i++) await b.Tick();
        Assert.Empty(await HealthEventLog.OpenEventsAsync(_conn));
        var closed = await HealthEventLog.GetAsync(_conn, open.Id);
        Assert.NotNull(closed!.EndedAt);
        var alerts = await Outbox();
        Assert.Equal([false, true], alerts.Select(r => r.Alert.Health!.Resolved));
        Assert.All(alerts, r => Assert.Equal(open.Id, r.Alert.Health!.EventId));
        Assert.Single(await HealthEventLog.RecentAsync(_conn, T0.AddDays(-1), 10));
    }

    [Fact]
    public async Task A_restart_of_the_only_replica_does_not_duplicate()
    {
        await using (var first = new Replica(_conn))
            for (var i = 0; i < 3; i++) await first.Tick();

        await using var restarted = new Replica(_conn);
        restarted.Time.SetUtcNow(T0.AddMinutes(5));
        for (var i = 0; i < 3; i++) await restarted.Tick();

        Assert.Single(await HealthEventLog.RecentAsync(_conn, T0.AddDays(-1), 10));
        Assert.Single(await Outbox());
    }

    /// <summary>TOBS-99, TOBS-128: the API's delivery worker records each health alert in the alert history the
    /// evaluator records issue alerts in, with no deliveries when no channel is enabled (the alert is logged, not
    /// sent), and leaves nothing pending.</summary>
    [Fact]
    public async Task Health_alerts_are_recorded_in_the_alert_history()
    {
        using var docs = ObserverStore.For(_conn);
        using var http = new HttpClient();
        await using var a = new Replica(_conn);
        for (var i = 0; i < 3; i++) await a.Tick();
        a.ValkeyStatus = "ok";
        for (var i = 0; i < 3; i++) await a.Tick();

        var delivery = new AlertDelivery(
            new PostgresAlertOutbox(_conn, AlertSources.Api), AlertChannels.Resolver(docs, http, []),
            new AlertDeliveryOptions(), NullLogger.Instance);
        Assert.Equal(2, await delivery.DeliverDueAsync());
        Assert.All(await Outbox(), r => Assert.NotNull(r.CompletedAt));

        var rows = await AlertHistory.HealthAsync(_conn, 10);
        Assert.Equal([true, false], rows.Select(r => r.HealthResolved!.Value)); // newest first: resolved, then opened
        Assert.All(rows, r => Assert.Equal(("Health", "Valkey", (Guid?)null), (r.Kind, r.HealthComponent, r.ProjectId)));
        Assert.All(rows, r => Assert.Empty(r.Deliveries));
    }

    [Fact]
    public async Task A_graceful_stop_releases_the_advisory_lock_at_once()
    {
        await using var a = new Replica(_conn) { ValkeyStatus = "ok" };
        await a.Watcher.StartAsync(CancellationToken.None);
        var deadline = DateTime.UtcNow + Deadline;
        while (a.Observations == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        Assert.True(a.Observations >= 1); // the loop ticked, so it holds the lock

        await using var other = new HealthWatcherLock(_conn);
        Assert.Equal((false, false), await other.TryHoldAsync());

        await a.Watcher.StopAsync(CancellationToken.None);
        Assert.Equal((true, true), await other.TryHoldAsync()); // released on stop, not at process exit
    }
}
