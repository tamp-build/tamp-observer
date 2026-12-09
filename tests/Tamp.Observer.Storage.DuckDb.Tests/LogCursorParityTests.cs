using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-150 on the DuckDB tier, held to the same <see cref="LogCursorCases"/> as the Postgres floor: "load older" over
/// (time, id) and live tail in received order, with ties at every page boundary and a late arrival. The tail's received
/// bound runs inside Postgres, where the floor's index serves it, so a poll does not scan the log table.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LogCursorParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private Task Write(IReadOnlyList<IngestedLog> logs) => db.Save([.. logs]);

    [Fact]
    public Task Paging_and_tail_walk_every_row_once_in_order_and_a_late_row_appears() =>
        LogCursorCases.AssertAllAsync(db.Reads, Write);

    [Fact]
    public Task A_tail_walk_over_sub_microsecond_receipts_serves_each_row_once() =>
        LogCursorCases.AssertSubMicrosecondReceiptsWalkOnceAsync(db.Reads, Write);

    [Fact]
    public async Task The_tail_positions_match_the_Postgres_floor()
    {
        // Received instants finer than a microsecond: both tiers must report Postgres's stored value.
        var project = Guid.NewGuid();
        var rows = LogCursorCases.Seed(project, Guid.NewGuid(), Guid.NewGuid());
        for (var i = 0; i < rows.Count; i++)
            rows[i].ReceivedAt = LogCursorCases.Received.AddTicks(i * 7 + 3);
        await Write(rows);
        var floor = new Postgres.MartenObservabilityStore(db.Store, db.ConnectionString);

        foreach (var limit in LogCursorCases.PageSizes)
        {
            var from = LogReceipt.StartingAt(LogCursorCases.Received);
            for (var guard = 0; guard < 100; guard++)
            {
                var expected = await floor.TailLogsAsync(new LogTailQuery(project, from, Limit: limit));
                var actual = await db.Reads.TailLogsAsync(new LogTailQuery(project, from, Limit: limit));
                Assert.Equal(expected.Logs.Select(l => l.Id), actual.Logs.Select(l => l.Id));
                Assert.Equal(expected.Last, actual.Last);
                if (actual.Last is not { } last)
                    break;
                from = last;
            }
        }
    }

    [Fact]
    public async Task The_tail_bound_pushed_to_Postgres_is_a_range_over_the_received_time_index()
    {
        await using (var s = db.Store.LightweightSession())
        {
            // Marten creates the table (and its indexes) on first write.
            s.Store(LogCursorCases.Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())[0]);
            await s.SaveChangesAsync();
        }
        var sql = db.Reads.TailRemoteSql(new LogTailQuery(Guid.NewGuid(), LogReceipt.StartingAt(LogCursorCases.Received)));

        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", conn))
            await off.ExecuteNonQueryAsync();
        await using var explain = new NpgsqlCommand("EXPLAIN " + sql, conn);
        var lines = new List<string>();
        await using var reader = await explain.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            lines.Add(reader.GetString(0));

        Assert.Contains("mt_doc_ingestedlog_idx_received_at", string.Join("\n", lines), StringComparison.Ordinal);
    }
}
