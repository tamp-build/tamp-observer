using Tamp.Observer.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Alerting;
using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The health watcher on the real Postgres log and advisory lock (TOBS-33): two replicas tick against one database
/// and only the lock holder writes; a restarted watcher continues the open event and closes it without a
/// duplicate; and the events endpoint's reads see what the watcher wrote.
/// </summary>
[Trait("Category", "Integration")]
public sealed class HealthWatcherIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();
    private string _conn = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _conn = _postgres.GetConnectionString();
    }

    public async Task DisposeAsync() => await _postgres.DisposeAsync();

    private sealed class Replica : IAsyncDisposable
    {
        public HealthWatcherTests.FakeTimeProvider Time { get; } = new(T0);
        public List<AlertEvent> Sent { get; } = [];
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
                _ => Task.FromResult<IEnforcementGate>(new EnforcementGate(EnforcementMode.Advisory)),
                new Recording(Sent), NullLogger<HealthWatcher>.Instance, Time);
        }

        public async Task<bool> Tick()
        {
            var r = await Watcher.TickAsync(CancellationToken.None);
            Time.Advance(TimeSpan.FromSeconds(30));
            return r;
        }

        public ValueTask DisposeAsync() => Lock.DisposeAsync();
    }

    private sealed class Recording(List<AlertEvent> sent) : IAlertDispatcher
    {
        public Task DispatchAsync(IReadOnlyList<AlertEvent> alerts, IEnforcementGate gate, CancellationToken ct = default)
        {
            sent.AddRange(alerts);
            return Task.CompletedTask;
        }
    }

    private static HealthView View(string valkeyStatus) => new(
        "healthy", null, new HealthKpis(null, null, 0, null, 0, 0, 0), [], null, null, new DuckTier(false, "postgres"), false,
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
        Assert.Single(a.Sent);
        Assert.Empty(b.Sent);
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
        Assert.Empty(b.Sent); // not opened again

        b.ValkeyStatus = "ok";
        for (var i = 0; i < 3; i++) await b.Tick();
        Assert.Empty(await HealthEventLog.OpenEventsAsync(_conn));
        var closed = await HealthEventLog.GetAsync(_conn, open.Id);
        Assert.NotNull(closed!.EndedAt);
        Assert.True(Assert.Single(b.Sent).Health!.Resolved);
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
        Assert.Empty(restarted.Sent);
    }

    [Fact]
    public async Task A_graceful_stop_releases_the_advisory_lock_at_once()
    {
        await using var a = new Replica(_conn) { ValkeyStatus = "ok" };
        await a.Watcher.StartAsync(CancellationToken.None);
        for (var i = 0; i < 100 && a.Observations == 0; i++)
            await Task.Delay(50);
        Assert.True(a.Observations >= 1); // the loop ticked, so it holds the lock

        await using var other = new HealthWatcherLock(_conn);
        Assert.Equal((false, false), await other.TryHoldAsync());

        await a.Watcher.StopAsync(CancellationToken.None);
        Assert.Equal((true, true), await other.TryHoldAsync()); // released on stop, not at process exit
    }
}
