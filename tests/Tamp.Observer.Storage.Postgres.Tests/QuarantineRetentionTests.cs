using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-154: quarantine records have a keep window of their own, applied by the retention pass in bounded batches off
/// the index on the quarantine time, and a record's kept bytes go with it. Before this, a sender that kept sending to
/// an unknown project grew the quarantine without bound.
/// </summary>
[Trait("Category", "Integration")]
public sealed class QuarantineRetentionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync(); // the tests count every stored record
        _store = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private static QuarantinedResource Quarantined(DateTimeOffset at, byte[]? payload = null) => new(
        new QuarantinedEvent
        {
            Id = Guid.NewGuid(), ReceiptId = "r-" + at.ToUnixTimeSeconds(), ReceivedAt = at, QuarantinedAt = at,
            Signal = "logs", Reason = "unknown project 'ghost'", ClaimedProjectKey = "ghost",
            PayloadBytes = payload?.Length ?? 0, ResourceIndex = 0, RecordCount = 1,
        },
        payload);

    private async Task WriteAsync(params QuarantinedResource[] quarantined) =>
        await new MartenEventSink(_store).WriteAsync(new AdmittedBatch([], [], [], [], [], [], Quarantined: quarantined));

    private async Task<Guid[]> KeptAsync()
    {
        await using var q = _store.QuerySession();
        return (await q.Query<QuarantinedEvent>().ToListAsync()).Select(e => e.Id).Order().ToArray();
    }

    private async Task<long> PayloadRowsAsync()
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"SELECT count(*) FROM observer.{QuarantinePayloadSchema.Table}", conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Records_past_the_window_go_in_bounded_batches_with_their_bytes()
    {
        // Seven expired records (a sender that kept sending to an unknown project) and two inside the window.
        var expired = Enumerable.Range(0, 7).Select(i => Quarantined(Now.AddDays(-100).AddMinutes(i), [1, 2, 3])).ToArray();
        var fresh = new[] { Quarantined(Now.AddDays(-89), [4, 5]), Quarantined(Now.AddHours(-1)) };
        await WriteAsync([.. expired, .. fresh]);
        Assert.Equal(8, await PayloadRowsAsync());

        // At most 3 a statement: 3 + 3 + 1, the short batch ending the loop.
        var removed = await QuarantineRetention.PruneAsync(_conn, Now.AddDays(-90), batchSize: 3);

        Assert.Equal(7, removed);
        Assert.Equal(fresh.Select(f => f.Record.Id).Order().ToArray(), await KeptAsync());
        Assert.Equal(1, await PayloadRowsAsync()); // the expired records' bytes went with them
        Assert.NotNull(await QuarantinePayloads.ReadAsync(_conn, fresh[0].Record.Id));

        // A second pass finds nothing more.
        Assert.Equal(0, await QuarantineRetention.PruneAsync(_conn, Now.AddDays(-90), batchSize: 3));
    }

    [Fact]
    public async Task An_exact_multiple_of_the_batch_is_removed_and_the_loop_ends()
    {
        await WriteAsync([.. Enumerable.Range(0, 4).Select(i => Quarantined(Now.AddDays(-100).AddSeconds(i)))]);
        Assert.Equal(4, await QuarantineRetention.PruneAsync(_conn, Now.AddDays(-90), batchSize: 2));
        Assert.Empty(await KeptAsync());
    }

    [Fact]
    public async Task The_retention_pass_prunes_records_on_their_own_window_and_reports_it()
    {
        await RollupSchema.EnsureAsync(_conn); // the pass prunes the rollup too; it must exist for a clean report
        var old = Quarantined(Now.AddDays(-95), [9]);
        // Past the bytes' window but inside the records': the bytes go, the record stays.
        var middle = Quarantined(Now.AddDays(-40), [8]);
        var recent = Quarantined(Now.AddHours(-2), [7]);
        await WriteAsync(old, middle, recent);

        var status = await RetentionRunner.RunOnceAsync(_conn, _store,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1),
                QuarantinePayloads: TimeSpan.FromDays(30), Quarantine: TimeSpan.FromDays(90)), Now);

        Assert.Null(status.LastError);
        Assert.Equal((90, 1L), (status.QuarantineRetentionDays, status.LastQuarantineRemoved));
        Assert.Equal(1, RetentionRunner.Removed(status));
        Assert.Equal(new[] { middle.Record.Id, recent.Record.Id }.Order().ToArray(), await KeptAsync());
        Assert.Null(await QuarantinePayloads.ReadAsync(_conn, middle.Record.Id));
        Assert.NotNull(await QuarantinePayloads.ReadAsync(_conn, recent.Record.Id));

        // The day's health-event log line counts them with the rest.
        Assert.Contains("1 quarantine records", RetentionRunner.PurgeMessage(status));
    }

    [Fact]
    public async Task A_window_under_a_day_still_keeps_the_last_24_hours_and_none_keeps_everything()
    {
        await RollupSchema.EnsureAsync(_conn);
        var lastDay = Quarantined(Now.AddHours(-20));
        var older = Quarantined(Now.AddHours(-30));
        await WriteAsync(lastDay, older);

        // No window: kept forever, and reported as not set.
        var none = await RetentionRunner.RunOnceAsync(_conn, _store,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1)), Now);
        Assert.Equal((0, 0L), (none.QuarantineRetentionDays, none.LastQuarantineRemoved));
        Assert.Equal(2, (await KeptAsync()).Length);

        // An hour asked for is taken as a day: the Rejected (24h) count reads the last day's records.
        var status = await RetentionRunner.RunOnceAsync(_conn, _store,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1),
                Quarantine: TimeSpan.FromHours(1)), Now);
        Assert.Equal((1, 1L), (status.QuarantineRetentionDays, status.LastQuarantineRemoved));
        Assert.Equal(new[] { lastDay.Record.Id }, await KeptAsync());
    }

    [Fact]
    public async Task Pruning_before_anything_was_quarantined_is_a_no_op()
    {
        // A fresh database: neither the records' table nor the bytes' table exists yet.
        Assert.Equal(0, await QuarantineRetention.PruneAsync(_conn, Now));

        // The records' table without the bytes' table (an install from before TOBS-133 kept bytes).
        await _store.Storage.Database.EnsureStorageExistsAsync(typeof(QuarantinedEvent));
        await using (var s = _store.LightweightSession())
        {
            s.Store(Quarantined(Now.AddDays(-200)).Record);
            await s.SaveChangesAsync();
        }
        Assert.Equal(1, await QuarantineRetention.PruneAsync(_conn, Now.AddDays(-90)));
        Assert.Empty(await KeptAsync());
    }

    [Fact]
    public async Task The_records_and_the_kept_bytes_are_inventory_rows_of_their_own()
    {
        // TOBS-173: the kept bytes have their own window and size cap, so they are a row of their own, not folded into
        // the records' row.
        await ObserverSchema.ApplyAsync(_store, _conn);
        var before = await RetentionInventory.ReadAsync(_conn);
        Assert.All(before.Where(r => r.Type is RetentionInventory.Quarantine or RetentionInventory.QuarantinePayloads),
            r => Assert.Equal(((long?)null, RetentionInventory.PostgresStore), (r.OldestUnixNano, r.Store)));
        Assert.NotNull(before.Single(r => r.Type == RetentionInventory.QuarantinePayloads).SizeBytes);

        var oldest = Now.AddDays(-12);
        var oldestKept = Now.AddDays(-5);
        await WriteAsync(Quarantined(oldest), Quarantined(oldestKept, new byte[4096]), Quarantined(Now.AddHours(-1), new byte[16]));

        var rows = await RetentionInventory.ReadAsync(_conn);
        var records = rows.Single(r => r.Type == RetentionInventory.Quarantine);
        var kept = rows.Single(r => r.Type == RetentionInventory.QuarantinePayloads);
        Assert.Equal(oldest.ToUnixTimeMilliseconds() * 1_000_000L, records.OldestUnixNano);
        Assert.Equal(oldestKept.ToUnixTimeMilliseconds() * 1_000_000L, kept.OldestUnixNano);
        Assert.Equal(await RelationSizeAsync(QuarantineRetention.Table), records.SizeBytes);
        Assert.Equal(await RelationSizeAsync(QuarantinePayloadSchema.Table), kept.SizeBytes);
    }

    private async Task<long> RelationSizeAsync(string table)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"SELECT pg_total_relation_size('observer.{table}')", conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task The_prune_batch_and_the_oldest_read_are_served_by_the_quarantine_time_index()
    {
        await ObserverSchema.ApplyAsync(_store, _conn);
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();

        // Marten's computed index over QuarantinedAt, the one the statements below must reach.
        string index;
        await using (var idx = new NpgsqlCommand(
            "SELECT indexname FROM pg_indexes WHERE schemaname = 'observer' AND tablename = @t " +
            "AND indexdef LIKE '%mt_immutable_timestamptz%' AND indexdef LIKE '%QuarantinedAt%'", conn))
        {
            idx.Parameters.AddWithValue("t", QuarantineRetention.Table);
            index = Assert.IsType<string>(await idx.ExecuteScalarAsync());
        }

        // With sequential scans priced out, the planner reads both off that index, which it can only do when the
        // statement's expression is exactly the indexed one.
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", conn))
            await off.ExecuteNonQueryAsync();
        Assert.Contains(index, await PlanAsync(conn, QuarantineRetention.PruneBatchSql(withPayloads: true), cutoff: Now));
        Assert.Contains(index, await PlanAsync(conn,
            $"SELECT min({QuarantineRetention.QuarantinedAtExpr}) FROM observer.{QuarantineRetention.Table}", cutoff: null));
    }

    private static async Task<string> PlanAsync(NpgsqlConnection conn, string sql, DateTimeOffset? cutoff)
    {
        await using var cmd = new NpgsqlCommand("EXPLAIN " + sql, conn);
        if (cutoff is { } c)
        {
            cmd.Parameters.AddWithValue("cutoff", c.ToUniversalTime());
            cmd.Parameters.AddWithValue("batch", QuarantineRetention.DefaultBatchSize);
        }
        var lines = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            lines.Add(r.GetString(0));
        return string.Join("\n", lines);
    }
}
