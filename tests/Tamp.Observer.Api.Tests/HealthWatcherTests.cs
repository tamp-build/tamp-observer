using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Alerting;
using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The health watcher's orchestration (TOBS-33) over in-memory doubles of the log, the lock and the channels:
/// skip without the lock, open then resolve with an alert each, resume across a restart without a duplicate,
/// resync after a failed write, and best-effort delivery. The Postgres versions of the log and the lock are
/// covered by the integration tests.
/// </summary>
public sealed class HealthWatcherTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    /// <summary>A settable clock (timers stay real; the loop test only needs the first tick).</summary>
    internal sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
        public void SetUtcNow(DateTimeOffset to) => _now = to;
    }

    internal sealed class MemoryEventStore : IHealthEventStore
    {
        public List<HealthEventRow> Rows { get; } = [];
        public int Ensured { get; private set; }
        public bool FailWrites { get; set; }
        private long _next = 1;

        public Task EnsureAsync(CancellationToken ct)
        {
            Ensured++;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<HealthEventRow>> OpenEventsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<HealthEventRow>>(Rows.Where(r => r.EndedAt is null && r.Severity != "info").ToList());

        public Task<(HealthEventRow Row, bool Created)> OpenAsync(OpenHealthEvent open, CancellationToken ct)
        {
            if (FailWrites) throw new InvalidOperationException("db down");
            var existing = Rows.FirstOrDefault(r => r.Component == open.Key.Component && r.Rule == open.Key.Rule && r.EndedAt is null);
            if (existing is not null)
                return Task.FromResult((existing, false));
            var row = new HealthEventRow(_next++, open.Key.Component, open.Key.Rule, open.Severity, open.Message, open.StartedAt, null);
            Rows.Add(row);
            return Task.FromResult((row, true));
        }

        public Task UpdateAsync(UpdateHealthEvent update, CancellationToken ct)
        {
            if (FailWrites) throw new InvalidOperationException("db down");
            var i = Rows.FindIndex(r => r.Id == update.EventId);
            Rows[i] = Rows[i] with { Severity = update.Severity, Message = update.Message };
            return Task.CompletedTask;
        }

        public Task<HealthEventRow?> CloseAsync(CloseHealthEvent close, CancellationToken ct)
        {
            if (FailWrites) throw new InvalidOperationException("db down");
            var i = Rows.FindIndex(r => r.Id == close.EventId && r.EndedAt is null);
            if (i < 0)
                return Task.FromResult<HealthEventRow?>(null);
            Rows[i] = Rows[i] with { EndedAt = close.EndedAt };
            return Task.FromResult<HealthEventRow?>(Rows[i]);
        }
    }

    private sealed class FlagLock : ISingleWriterLock
    {
        public bool Held { get; set; } = true;
        public bool AcquiredNext { get; set; } = true;
        public int Disposed { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposed++;
            Held = false;
            return ValueTask.CompletedTask;
        }

        public Task<(bool Held, bool AcquiredNow)> TryHoldAsync(CancellationToken ct)
        {
            var acquired = Held && AcquiredNext;
            AcquiredNext = false;
            return Task.FromResult((Held, acquired));
        }
    }

    private sealed class RecordingDispatcher : IAlertDispatcher
    {
        public List<AlertEvent> Sent { get; } = [];
        public bool Throw { get; set; }

        public Task DispatchAsync(IReadOnlyList<AlertEvent> alerts, IEnforcementGate gate, CancellationToken ct = default)
        {
            if (Throw) throw new InvalidOperationException("channel down");
            Sent.AddRange(alerts);
            return Task.CompletedTask;
        }
    }

    private static HealthView View(string valkeyStatus, int? restarts = null) => new(
        "healthy", null, new HealthKpis(null, null, 0, null, 0, 0, 0), [], null, null, new DuckTier(false, "postgres"), false,
        [new ComponentHealth("Valkey", "streams", valkeyStatus, null, null, null, restarts, null)], null,
        new RetentionView("ok", null, null, null, null, null, [], "note"));

    private sealed class Rig
    {
        public MemoryEventStore Store { get; init; } = new();
        public FlagLock Lock { get; } = new();
        public RecordingDispatcher Alerts { get; } = new();
        public FakeTimeProvider Time { get; } = new(T0);
        public string ValkeyStatus { get; set; } = "ok";
        public int? Restarts { get; set; }
        public RawBucketStatus? RawBucket { get; set; }
        public int Observations { get; private set; }
        public HealthWatcher Watcher { get; }

        public Rig(MemoryEventStore? store = null)
        {
            if (store is not null) Store = store;
            Watcher = New();
        }

        public HealthWatcher New() => new(
            HealthWatchSettings.From(null, null, null, null, HealthThresholds.Default),
            Store, Lock,
            _ =>
            {
                Observations++;
                return Task.FromResult(new HealthObservation(View(ValkeyStatus, Restarts), null, RawBucket));
            },
            _ => Task.FromResult<IEnforcementGate>(new EnforcementGate(EnforcementMode.Advisory)),
            Alerts, NullLogger<HealthWatcher>.Instance, Time);

        public async Task<bool> Tick(HealthWatcher? w = null, int advanceSec = 30)
        {
            var r = await (w ?? Watcher).TickAsync(CancellationToken.None);
            Time.Advance(TimeSpan.FromSeconds(advanceSec));
            return r;
        }
    }

    [Fact]
    public async Task A_replica_without_the_lock_skips_the_tick()
    {
        var rig = new Rig();
        rig.Lock.Held = false;
        rig.ValkeyStatus = "crit";

        Assert.False(await rig.Tick());
        Assert.False(await rig.Tick());
        Assert.False(await rig.Tick());

        Assert.Equal(0, rig.Observations);
        Assert.Empty(rig.Store.Rows);
        Assert.Equal(1, rig.Store.Ensured); // the table is ensured once whatever the lock
    }

    [Fact]
    public async Task Opens_after_the_hold_and_resolves_after_the_clear_with_an_alert_each()
    {
        var rig = new Rig { ValkeyStatus = "crit" };
        Assert.True(await rig.Tick());   // t=0: pending
        await rig.Tick();                // t=30
        Assert.Empty(rig.Store.Rows);
        await rig.Tick();                // t=60: open

        var open = Assert.Single(rig.Store.Rows);
        Assert.Equal(("Valkey", "status", "crit", T0), (open.Component, open.Rule, open.Severity, open.StartedAt));
        var opened = Assert.Single(rig.Alerts.Sent);
        Assert.Equal(AlertKind.Health, opened.Kind);
        Assert.False(opened.Health!.Resolved);

        rig.ValkeyStatus = "ok";
        await rig.Tick();                // t=90: clear starts
        await rig.Tick();                // t=120
        Assert.Null(rig.Store.Rows[0].EndedAt);
        await rig.Tick();                // t=150: closed, ended at 90
        Assert.Equal(T0.AddSeconds(90), rig.Store.Rows[0].EndedAt);
        Assert.Equal(2, rig.Alerts.Sent.Count);
        Assert.True(rig.Alerts.Sent[1].Health!.Resolved);
        Assert.Empty(rig.Watcher.OpenKeys);
        // Both alerts name the logged event that raised them, so the event log can show their outcomes (TOBS-101).
        Assert.Equal([open.Id, open.Id], rig.Alerts.Sent.Select(a => a.Health!.EventId!.Value));
    }

    [Fact]
    public async Task A_raw_bucket_removal_fault_opens_an_event_and_resolves_when_it_clears()
    {
        // TOBS-116: the evaluator's report of consumed events it could not remove reaches the health-event log.
        var rig = new Rig
        {
            RawBucket = new RawBucketStatus { HeldItems = 2, FaultSince = T0, LastError = "denied", ReportedAt = T0 },
        };
        await rig.Tick();
        await rig.Tick();
        await rig.Tick();                // t=60: open

        var open = Assert.Single(rig.Store.Rows);
        Assert.Equal(("Raw bucket", HealthRuleKeys.RawBucketFault, "warn"), (open.Component, open.Rule, open.Severity));
        Assert.Contains("could not remove 2 consumed event(s)", open.Message, StringComparison.Ordinal);

        rig.RawBucket = new RawBucketStatus { HeldItems = 0, ReportedAt = T0 };
        await rig.Tick();
        await rig.Tick();
        await rig.Tick();
        Assert.NotNull(rig.Store.Rows[0].EndedAt);
    }

    [Fact]
    public async Task A_restarted_watcher_continues_the_open_event_without_a_duplicate()
    {
        var store = new MemoryEventStore();
        var first = new Rig(store) { ValkeyStatus = "crit" };
        await first.Tick();
        await first.Tick();
        await first.Tick();
        Assert.Single(store.Rows);

        // A new watcher (API restart) on the same log: it reloads the open event.
        var second = new Rig(store) { ValkeyStatus = "crit" };
        second.Time.SetUtcNow(first.Time.GetUtcNow());
        await second.Tick();
        await second.Tick();
        await second.Tick();
        Assert.Single(store.Rows);
        Assert.Empty(second.Alerts.Sent);
        Assert.Equal([new HealthKey("Valkey", "status")], second.Watcher.OpenKeys);

        second.ValkeyStatus = "ok";
        await second.Tick();
        await second.Tick();
        await second.Tick();
        Assert.NotNull(store.Rows[0].EndedAt);
        Assert.True(Assert.Single(second.Alerts.Sent).Health!.Resolved);
    }

    [Fact]
    public async Task A_failed_write_resyncs_from_the_log_on_the_next_tick()
    {
        var rig = new Rig { ValkeyStatus = "crit" };
        await rig.Tick();
        await rig.Tick();
        rig.Store.FailWrites = true;
        Assert.True(await rig.Tick());   // the open fails: logged, resync flagged
        Assert.Empty(rig.Store.Rows);
        Assert.Empty(rig.Alerts.Sent);

        rig.Store.FailWrites = false;
        await rig.Tick();                // resync: nothing open in the log, pending restarts
        await rig.Tick();
        Assert.Empty(rig.Store.Rows);
        await rig.Tick();
        Assert.Single(rig.Store.Rows);
        Assert.Single(rig.Alerts.Sent);
    }

    [Fact]
    public async Task Alert_delivery_failure_does_not_lose_the_event()
    {
        var rig = new Rig { ValkeyStatus = "crit" };
        rig.Alerts.Throw = true;
        await rig.Tick();
        await rig.Tick();
        Assert.True(await rig.Tick());
        Assert.Single(rig.Store.Rows);
    }

    [Fact]
    public async Task Lock_hand_over_reloads_the_log()
    {
        var store = new MemoryEventStore();
        store.Rows.Add(new HealthEventRow(41, "Valkey", "status", "crit", "Valkey is down.", T0.AddHours(-1), null));
        var rig = new Rig(store) { ValkeyStatus = "ok" };
        rig.Lock.Held = false;
        Assert.False(await rig.Tick());

        rig.Lock.Held = true;
        rig.Lock.AcquiredNext = true;    // this replica takes over
        await rig.Tick();
        await rig.Tick();
        await rig.Tick();
        Assert.NotNull(store.Rows[0].EndedAt);
        Assert.Equal(T0.AddHours(-1), Assert.Single(rig.Alerts.Sent).Health!.StartedAt);
    }

    [Fact]
    public async Task The_hosted_loop_ticks_and_stops_on_cancellation()
    {
        var rig = new Rig();
        using var cts = new CancellationTokenSource();
        await rig.Watcher.StartAsync(cts.Token);
        for (var i = 0; i < 50 && rig.Observations == 0; i++)
            await Task.Delay(20);
        Assert.True(rig.Observations >= 1);
        await rig.Watcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_graceful_stop_releases_the_writer_lock()
    {
        var rig = new Rig();
        await rig.Watcher.StartAsync(CancellationToken.None);
        for (var i = 0; i < 50 && rig.Observations == 0; i++)
            await Task.Delay(20);
        Assert.Equal(0, rig.Lock.Disposed);

        await rig.Watcher.StopAsync(CancellationToken.None);
        Assert.Equal(1, rig.Lock.Disposed);
    }

    // ----- restarts across a lock hand-over -----

    private const string RestartsRule = "restarts";

    private static bool RestartsOpen(Rig rig) =>
        rig.Store.Rows.Any(r => r.Rule == RestartsRule && r.EndedAt is null);

    [Fact]
    public async Task A_replica_that_takes_the_lock_back_does_not_report_restarts_from_while_it_was_away()
    {
        var rig = new Rig { Restarts = 2 };
        await rig.Tick();                      // holds the lock; baseline 2

        rig.Lock.Held = false;                 // another replica takes over for hours
        rig.Restarts = 9;                      // the component restarts 7 times meanwhile
        for (var i = 0; i < 3; i++) Assert.False(await rig.Tick());
        rig.Time.Advance(TimeSpan.FromHours(3));

        rig.Lock.Held = true;
        rig.Lock.AcquiredNext = true;          // this replica takes the lock back
        for (var i = 0; i < 4; i++) await rig.Tick();

        Assert.False(RestartsOpen(rig));
        Assert.Empty(rig.Alerts.Sent);
    }

    [Fact]
    public async Task Restarts_after_the_new_baseline_are_still_reported()
    {
        var rig = new Rig { Restarts = 2 };
        await rig.Tick();                      // first acquisition: baseline 2
        rig.Lock.AcquiredNext = true;          // the lock is re-taken (hand-over): a fresh baseline at 5
        rig.Restarts = 5;
        await rig.Tick();
        Assert.False(RestartsOpen(rig));

        rig.Restarts = 6;                      // a real restart while holding the lock
        for (var i = 0; i < 3; i++) await rig.Tick();
        var open = Assert.Single(rig.Store.Rows, r => r.Rule == RestartsRule);
        Assert.Equal("Valkey restarted 1 time in the last 10 min.", open.Message);
    }

    [Fact]
    public void Alert_payload_carries_the_logged_event()
    {
        var row = new HealthEventRow(3, "Ingest", "freshness", "warn", "slow", T0, T0.AddMinutes(4));
        Assert.Equal(new HealthAlert("Ingest", "freshness", "warn", "slow", T0, T0.AddMinutes(4), 3), HealthWatcher.Alert(row));
    }
}
