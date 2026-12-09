using ClickHouse.Client.ADO;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// The retention rows the Storage and health page shows for the ClickHouse tier (TOBS-173): size and rows from the
/// active parts in <c>system.parts</c>, and the oldest row by the column each TTL keys on, so the page describes what
/// this tier holds rather than the Postgres tables the evaluator no longer writes on it.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ClickHouseRetentionInventoryTests(ClickHouseFixture fx)
{
    private static long Nano(DateTimeOffset t) => t.ToUnixTimeMilliseconds() * 1_000_000L;

    [Fact]
    public async Task A_database_without_the_tier_tables_has_no_rows()
    {
        var conn = await CreateDatabaseAsync($"inv_none_{Guid.NewGuid():N}");
        var inventory = await ClickHouseRetentionInventory.ReadAsync(conn);
        Assert.Empty(inventory.Types);
        Assert.True(inventory.TtlMergeInterval > TimeSpan.Zero);
    }

    [Fact]
    public async Task Empty_tables_read_no_oldest_row()
    {
        var conn = await fx.CreateEnsuredDatabaseAsync("inv_empty");
        var inventory = await ClickHouseRetentionInventory.ReadAsync(conn);

        Assert.Equal(["spans", "logs", "rollup"], inventory.Types.Select(t => t.Type));
        // min() over no rows reads 0 on ClickHouse, which would be shown as a row from 1970: it must read as none.
        Assert.All(inventory.Types, t => Assert.Equal((0L, (long?)null), (t.Rows, t.OldestUnixNano)));
        // ClickHouse's own default TTL merge interval, which nothing here overrides.
        Assert.Equal(TimeSpan.FromHours(4), inventory.TtlMergeInterval);
    }

    [Fact]
    public async Task Rows_report_part_sizes_and_the_oldest_row_by_the_ttl_column()
    {
        var conn = await fx.CreateEnsuredDatabaseAsync("inv_rows");
        var sink = new ClickHouseEventSink(conn);
        // Whole milliseconds, so a received time reads back exactly as written.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var (project, service, version) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        // The oldest span by received time has the NEWEST agent clock: the row is judged by when it was received
        // (TOBS-137), never by the agent's own time.
        var oldReceived = now.AddDays(-12);
        var old = Span(project, service, version, "t1", "op", Nano(now.AddHours(1)), 5, 0);
        old.ReceivedAt = oldReceived;
        var recent = Span(project, service, version, "t2", "op", Nano(now.AddDays(-20)), 5, 0);
        recent.ReceivedAt = now.AddHours(-1);
        var log = Log(project, service, version, null, "body", Nano(now));
        log.ReceivedAt = now.AddDays(-3);
        var bucket = Nano(now.AddDays(-40)) / 60_000_000_000L * 60_000_000_000L;
        var rollup = new RollupDelta(
            [new SignalRollupRow(project, service, "span", bucket, 2, 0, 10, LatencyHistogram.Empty(), LatencyHistogram.Empty())],
            [], [], []);
        await sink.WriteAsync(new AdmittedBatch([], [], [], [old, recent], [log], [], rollup));

        var inventory = await ClickHouseRetentionInventory.ReadAsync(conn);

        var spans = inventory.Types.Single(t => t.Type == "spans");
        Assert.Equal(2, spans.Rows);
        Assert.Equal(Nano(oldReceived), spans.OldestUnixNano);
        Assert.Equal(await PartBytesAsync(conn, ClickHouseSchema.SpansTable), spans.SizeBytes);
        Assert.True(spans.SizeBytes > 0);

        var logs = inventory.Types.Single(t => t.Type == "logs");
        Assert.Equal((1L, Nano(now.AddDays(-3))), (logs.Rows, logs.OldestUnixNano));

        // The rollup's footprint is every rollup table and backfill twin; its oldest row is the earliest bucket.
        var rollupRow = inventory.Types.Single(t => t.Type == "rollup");
        Assert.Equal(bucket, rollupRow.OldestUnixNano);
        var tables = ClickHouseRollupSchema.RollupTables.Concat(ClickHouseRollupSchema.RollupTables.Select(ClickHouseRollupSchema.Backfill));
        long expected = 0;
        foreach (var t in tables)
            expected += await PartBytesAsync(conn, t);
        Assert.Equal(expected, rollupRow.SizeBytes);
        Assert.True(rollupRow.SizeBytes > 0);
    }

    [Fact]
    public async Task The_oldest_row_is_exact_when_it_lands_in_a_later_part()
    {
        // TOBS-185: the oldest row is read in bounded steps over the parts, never a min() over the whole table. Each
        // write is its own part; the oldest rows arrive in the middle one, so neither the first nor the last part
        // written holds them.
        var conn = await fx.CreateEnsuredDatabaseAsync("inv_parts");
        var oldest = await WriteOutOfOrderAsync(conn);

        var inventory = await ClickHouseRetentionInventory.ReadAsync(conn);

        Assert.Equal((3L, Nano(oldest)), Pick(inventory, "spans"));
        Assert.Equal((3L, Nano(oldest)), Pick(inventory, "logs"));
    }

    [Fact]
    public async Task The_oldest_row_is_exact_when_the_parts_carry_no_ttl_information()
    {
        // Parts written without a TTL (a table from before retention, or one whose TTL was removed) carry no TTL
        // information, so the first step points at the earliest-written part, which does not hold the oldest rows.
        // The bound it gives is newer than the oldest row, and the bounded read must still find it.
        var conn = await fx.CreateEnsuredDatabaseAsync("inv_nottl");
        foreach (var table in new[] { ClickHouseSchema.SpansTable, ClickHouseSchema.LogsTable })
            await ExecAsync(conn, $"ALTER TABLE {table} REMOVE TTL");
        var oldest = await WriteOutOfOrderAsync(conn);

        var inventory = await ClickHouseRetentionInventory.ReadAsync(conn);

        Assert.Equal((3L, Nano(oldest)), Pick(inventory, "spans"));
        Assert.Equal((3L, Nano(oldest)), Pick(inventory, "logs"));
    }

    private static (long Rows, long? Oldest) Pick(ClickHouseInventory inventory, string type)
    {
        var row = inventory.Types.Single(t => t.Type == type);
        return (row.Rows, row.OldestUnixNano);
    }

    // Three writes (three parts per table) received an hour ago, twelve days ago and three days ago, in that order.
    // Returns the oldest received time.
    private static async Task<DateTimeOffset> WriteOutOfOrderAsync(string conn)
    {
        var sink = new ClickHouseEventSink(conn);
        // Whole milliseconds, so a received time reads back exactly as written.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var (project, service, version) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var received = new[] { now.AddHours(-1), now.AddDays(-12), now.AddDays(-3) };
        for (var i = 0; i < received.Length; i++)
        {
            var span = Span(project, service, version, $"t{i}", "op", Nano(now), 5, 0);
            span.ReceivedAt = received[i];
            var log = Log(project, service, version, null, $"body {i}", Nano(now));
            log.ReceivedAt = received[i];
            await sink.WriteAsync(new AdmittedBatch([], [], [], [span], [log], [], RollupDelta.Empty));
        }
        return received.Min();
    }

    private static async Task ExecAsync(string connectionString, string sql)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<string> CreateDatabaseAsync(string name)
    {
        await using (var c = new ClickHouseConnection(fx.ConnectionString))
        {
            await c.OpenAsync();
            await using var cmd = c.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE {name}";
            await cmd.ExecuteNonQueryAsync();
        }
        return new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Database = name }.ConnectionString;
    }

    private static async Task<long> PartBytesAsync(string connectionString, string table)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT toInt64(sum(bytes_on_disk)) FROM system.parts WHERE database = currentDatabase() AND active AND table = '{table}'";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }
}
