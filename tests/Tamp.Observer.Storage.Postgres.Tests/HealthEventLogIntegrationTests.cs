using Tamp.Observer.Tests.Shared;
using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// The persisted health-event log against a real Postgres (TOBS-33): the table is created idempotently (and
/// safely when two hosts race at startup), at most one event per (component, rule) is open, open events read back
/// for a restarted watcher, the advisory lock admits one writer at a time and hands over when the holder goes, and
/// the retention pass prunes closed events past their keep window (never open ones) and logs its purges.
/// </summary>
[Trait("Category", "Integration")]
public sealed class HealthEventLogIntegrationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    private string _conn = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync(); // several tests start before the table exists
    }

    public Task DisposeAsync() => pg.DropDatabaseAsync(_conn);

    [Fact]
    public async Task Ensure_is_idempotent_and_safe_to_race()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => HealthEventSchema.EnsureAsync(_conn)));
        await HealthEventSchema.EnsureAsync(_conn);

        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM pg_indexes WHERE schemaname = 'observer' AND tablename = 'observer_health_event'", conn);
        Assert.Equal(3L, await cmd.ExecuteScalarAsync()); // pkey, open (partial unique), started
    }

    [Fact]
    public async Task Reads_before_the_table_exists_are_empty_not_errors()
    {
        Assert.Empty(await HealthEventLog.RecentAsync(_conn, T0.AddDays(-1), 10));
        Assert.Null(await HealthEventLog.GetAsync(_conn, 1));
        Assert.Equal(0, await HealthEventSchema.PruneAsync(_conn, T0));
    }

    [Fact]
    public async Task One_open_event_per_component_and_rule_that_closes_with_its_end()
    {
        await HealthEventSchema.EnsureAsync(_conn);
        var (first, created) = await HealthEventLog.OpenAsync(_conn, "Valkey", "status", "warn", "Valkey is degraded.", T0);
        Assert.True(created);
        var (again, createdAgain) = await HealthEventLog.OpenAsync(_conn, "Valkey", "status", "crit", "other", T0.AddMinutes(1));
        Assert.False(createdAgain);
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(T0, again.StartedAt);

        await HealthEventLog.UpdateAsync(_conn, first.Id, "crit", "Valkey is down.");
        var open = Assert.Single(await HealthEventLog.OpenEventsAsync(_conn));
        Assert.Equal(("crit", "Valkey is down.", (DateTimeOffset?)null), (open.Severity, open.Message, open.EndedAt));

        var closed = await HealthEventLog.CloseAsync(_conn, first.Id, T0.AddMinutes(5));
        Assert.Equal(T0.AddMinutes(5), closed!.EndedAt);
        Assert.Null(await HealthEventLog.CloseAsync(_conn, first.Id, T0.AddMinutes(6))); // already closed
        Assert.Empty(await HealthEventLog.OpenEventsAsync(_conn));

        // Closed, the pair can open a new event.
        var (next, createdNext) = await HealthEventLog.OpenAsync(_conn, "Valkey", "status", "warn", "again", T0.AddMinutes(10));
        Assert.True(createdNext);
        Assert.NotEqual(first.Id, next.Id);
    }

    [Fact]
    public async Task Open_events_survive_a_reconnect_for_the_restarted_watcher()
    {
        await HealthEventSchema.EnsureAsync(_conn);
        var (row, _) = await HealthEventLog.OpenAsync(_conn, "Ingest", "freshness", "warn", "slow", T0);
        NpgsqlConnection.ClearAllPools(); // a fresh process: nothing cached

        var reloaded = Assert.Single(await HealthEventLog.OpenEventsAsync(_conn));
        Assert.Equal(row, reloaded);
        Assert.Equal(row, await HealthEventLog.GetAsync(_conn, row.Id));
    }

    [Fact]
    public async Task Info_events_are_instant_and_idempotent()
    {
        await HealthEventSchema.EnsureAsync(_conn);
        Assert.True(await HealthEventLog.InfoAsync(_conn, "Retention", "purge", "removed 3", T0));
        Assert.False(await HealthEventLog.InfoAsync(_conn, "Retention", "purge", "removed 3", T0));
        Assert.True(await HealthEventLog.InfoAsync(_conn, "Retention", "purge", "removed 4", T0.AddHours(1)));

        Assert.Empty(await HealthEventLog.OpenEventsAsync(_conn));
        var recent = await HealthEventLog.RecentAsync(_conn, T0.AddDays(-1), 10);
        Assert.Equal(2, recent.Count);
        Assert.Equal(T0.AddHours(1), recent[0].StartedAt); // newest first
        Assert.All(recent, r => Assert.Equal((r.StartedAt, "info"), (r.EndedAt!.Value, r.Severity)));
    }

    [Fact]
    public async Task Recent_returns_the_window_and_every_open_event()
    {
        await HealthEventSchema.EnsureAsync(_conn);
        var (old, _) = await HealthEventLog.OpenAsync(_conn, "API", "restarts", "warn", "old", T0.AddDays(-3));
        await HealthEventLog.CloseAsync(_conn, old.Id, T0.AddDays(-3).AddMinutes(5));
        await HealthEventLog.OpenAsync(_conn, "Postgres", "status", "crit", "still open", T0.AddDays(-2));
        await HealthEventLog.InfoAsync(_conn, "Retention", "purge", "recent", T0.AddHours(-1));

        var recent = await HealthEventLog.RecentAsync(_conn, T0.AddDays(-1), 10);
        Assert.Equal(["recent", "still open"], recent.Select(r => r.Message));
        // The cap applies to closed and informational rows only: the open event always comes back.
        Assert.Equal(["recent", "still open"], (await HealthEventLog.RecentAsync(_conn, T0.AddDays(-1), 1)).Select(r => r.Message));
    }

    [Fact]
    public async Task The_cap_never_hides_a_long_running_open_event()
    {
        await HealthEventSchema.EnsureAsync(_conn);
        // Open for 29 days, then more than the cap of newer closed events in the 30-day window.
        var (open, _) = await HealthEventLog.OpenAsync(_conn, "Postgres", "status", "crit", "open for weeks", T0.AddDays(-29));
        for (var i = 0; i < 8; i++)
        {
            var (e, _) = await HealthEventLog.OpenAsync(_conn, "API", "restarts", "warn", $"blip {i}", T0.AddHours(-i - 1));
            await HealthEventLog.CloseAsync(_conn, e.Id, T0.AddHours(-i - 1).AddMinutes(2));
        }

        var recent = await HealthEventLog.RecentAsync(_conn, T0.AddDays(-30), 5);
        Assert.Equal(6, recent.Count);                       // 5 closed (the cap) + the open one
        Assert.Contains(recent, r => r.Id == open.Id);
        Assert.Equal(open.Id, recent[^1].Id);                // still newest first: the oldest start is last
        Assert.Equal("blip 0", recent[0].Message);
    }

    [Fact]
    public async Task Daily_info_keeps_one_row_per_utc_day()
    {
        await HealthEventSchema.EnsureAsync(_conn);
        await HealthEventLog.DailyInfoAsync(_conn, "Retention", "purge", "1 pass", T0);
        await HealthEventLog.DailyInfoAsync(_conn, "Retention", "purge", "2 passes", T0.AddHours(1));
        await HealthEventLog.DailyInfoAsync(_conn, "Retention", "purge", "3 passes", T0.AddHours(2));
        await HealthEventLog.DailyInfoAsync(_conn, "Retention", "purge", "next day", T0.AddDays(1));

        var rows = await HealthEventLog.RecentAsync(_conn, T0.AddDays(-1), 10);
        Assert.Equal(2, rows.Count);
        Assert.Equal(("next day", T0.AddDays(1), T0.AddDays(1)), (rows[0].Message, rows[0].StartedAt, rows[0].EndedAt!.Value));
        // The day's row starts at its first run and ends at its latest, with the latest message.
        Assert.Equal(("3 passes", "info", T0, T0.AddHours(2)), (rows[1].Message, rows[1].Severity, rows[1].StartedAt, rows[1].EndedAt!.Value));
        Assert.Empty(await HealthEventLog.OpenEventsAsync(_conn));
    }

    [Fact]
    public async Task The_advisory_lock_admits_one_writer_and_hands_over_when_it_goes()
    {
        await using var a = new HealthWatcherLock(_conn);
        await using var b = new HealthWatcherLock(_conn);

        Assert.Equal((true, true), await a.TryHoldAsync());
        Assert.Equal((false, false), await b.TryHoldAsync());
        Assert.Equal((true, false), await a.TryHoldAsync()); // still held, not re-acquired
        Assert.Equal((false, false), await b.TryHoldAsync());
        Assert.True(a.Held);
        Assert.False(b.Held);

        await a.DisposeAsync(); // the holder's session ends (replica gone)
        Assert.Equal((true, true), await b.TryHoldAsync());
        Assert.Equal((false, false), await a.TryHoldAsync());
    }

    [Fact]
    public async Task The_lock_is_lost_with_its_session_and_retaken()
    {
        // The holder's session carries a name of its own, so the test cuts only that backend (TOBS-164), never another
        // session holding an advisory lock on the shared server.
        var appName = "holder-" + Guid.NewGuid().ToString("N")[..12];
        await using var a = new HealthWatcherLock(new NpgsqlConnectionStringBuilder(_conn) { ApplicationName = appName }.ConnectionString);
        await using var b = new HealthWatcherLock(_conn);
        Assert.True((await a.TryHoldAsync()).Held);

        // Kill the backend holding the lock: the holder's session is gone, so is the lock. The timeout form waits for
        // the backend to exit (and release the lock); the plain form only signals it, so the retake below could race
        // the old session's exit. Exactly one backend, the holder's, is cut and has exited.
        await using (var admin = new NpgsqlConnection(_conn))
        {
            await admin.OpenAsync();
            await using var kill = new NpgsqlCommand(
                "SELECT count(*) FILTER (WHERE terminated) FROM ("
                + "SELECT pg_terminate_backend(a.pid, 10000) AS terminated FROM pg_stat_activity a "
                + "JOIN pg_locks l ON l.pid = a.pid AND l.locktype = 'advisory' AND l.granted "
                + "AND l.classid = (@key >> 32)::oid AND l.objid = (@key & 4294967295)::oid AND l.objsubid = 1 "
                + "WHERE a.application_name = @app) t", admin);
            kill.Parameters.AddWithValue("key", HealthWatcherLock.DefaultKey);
            kill.Parameters.AddWithValue("app", appName);
            Assert.Equal(1L, await kill.ExecuteScalarAsync());
        }

        Assert.Equal((false, false), await a.TryHoldAsync()); // notices its session died
        Assert.Equal((true, true), await b.TryHoldAsync());
    }

    [Fact]
    public async Task Retention_prunes_closed_events_past_the_keep_window_and_logs_the_purge()
    {
        await RollupSchema.EnsureAsync(_conn);
        await HealthEventSchema.EnsureAsync(_conn);
        using var docs = ObserverStore.For(_conn);
        var now = DateTimeOffset.UtcNow;

        var (oldClosed, _) = await HealthEventLog.OpenAsync(_conn, "API", "status", "warn", "old", now.AddDays(-40));
        await HealthEventLog.CloseAsync(_conn, oldClosed.Id, now.AddDays(-39));
        var (oldOpen, _) = await HealthEventLog.OpenAsync(_conn, "Postgres", "status", "crit", "open for weeks", now.AddDays(-40));
        var (recent, _) = await HealthEventLog.OpenAsync(_conn, "Dex", "status", "warn", "recent", now.AddDays(-2));
        await HealthEventLog.CloseAsync(_conn, recent.Id, now.AddDays(-2).AddMinutes(3));

        var status = await RetentionRunner.RunOnceAsync(_conn, docs,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1), TimeSpan.FromDays(30)), now);

        Assert.Null(status.LastError);
        Assert.Equal(1, status.LastHealthEventsRemoved);
        Assert.Equal(30, status.HealthEventRetentionDays);
        Assert.Null(await HealthEventLog.GetAsync(_conn, oldClosed.Id));
        Assert.NotNull(await HealthEventLog.GetAsync(_conn, oldOpen.Id)); // open events are never pruned
        Assert.NotNull(await HealthEventLog.GetAsync(_conn, recent.Id));

        var purge = Assert.Single(await HealthEventLog.RecentAsync(_conn, now.AddMinutes(-1), 10), r => r.Rule == "purge");
        Assert.Equal(("Retention", "info"), (purge.Component, purge.Severity));
        Assert.Contains("removed 1 health events in 1 pass.", purge.Message);

        await using (var s = docs.QuerySession())
            Assert.Equal(30, (await s.LoadAsync<RetentionStatus>(RetentionStatus.SingletonId))!.HealthEventRetentionDays);

        // Without a keep window the log is left alone and nothing is logged for an empty pass.
        var none = await RetentionRunner.RunOnceAsync(_conn, docs,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1)), now.AddMinutes(1));
        Assert.Equal((0, 0L), (none.HealthEventRetentionDays, none.LastHealthEventsRemoved));
        Assert.Single(await HealthEventLog.RecentAsync(_conn, now.AddMinutes(-1), 10), r => r.Rule == "purge");
    }

    [Fact]
    public async Task Hourly_passes_that_remove_rows_leave_one_retention_row_per_day()
    {
        await RollupSchema.EnsureAsync(_conn);
        await HealthEventSchema.EnsureAsync(_conn);
        using var docs = ObserverStore.For(_conn);
        var policy = new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1), TimeSpan.FromDays(30));
        var day = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date, TimeSpan.Zero).AddDays(-1);

        // Three passes on one day, each with one expired closed event to remove.
        for (var i = 0; i < 3; i++)
        {
            var at = day.AddHours(1 + i);
            var (old, _) = await HealthEventLog.OpenAsync(_conn, "API", $"status-{i}", "warn", "old", at.AddDays(-40));
            await HealthEventLog.CloseAsync(_conn, old.Id, at.AddDays(-39));
            await RetentionRunner.RunOnceAsync(_conn, docs, policy, at);
        }

        var purge = Assert.Single(await HealthEventLog.RecentAsync(_conn, day.AddDays(-1), 50), r => r.Rule == "purge");
        Assert.Equal($"Retention purges on {day:yyyy-MM-dd} (UTC) removed 3 health events in 3 passes.", purge.Message);
        Assert.Equal((day.AddHours(1), day.AddHours(3)), (purge.StartedAt, purge.EndedAt!.Value));
    }

    [Fact]
    public async Task Inventory_reports_the_health_event_log_as_its_own_type()
    {
        var before = await RetentionInventory.ReadAsync(_conn);
        var missing = before.Single(r => r.Type == "health-events");
        Assert.Equal((null, null), (missing.SizeBytes, missing.OldestUnixNano));

        await HealthEventSchema.EnsureAsync(_conn);
        await HealthEventLog.InfoAsync(_conn, "Retention", "purge", "x", T0);
        var row = (await RetentionInventory.ReadAsync(_conn)).Single(r => r.Type == "health-events");
        Assert.True(row.SizeBytes > 0);
        Assert.Equal(T0.ToUnixTimeMilliseconds(), row.OldestUnixNano!.Value / 1_000_000L);
    }
}
