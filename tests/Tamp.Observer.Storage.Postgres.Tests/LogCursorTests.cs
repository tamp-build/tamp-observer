using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-150 on the Postgres floor: "load older" pages on (time, id), so rows sharing the boundary's nanosecond are
/// neither skipped nor repeated, and live tail follows received order, so a late row with an old event time appears.
/// The shared <see cref="LogCursorCases"/> hold every tier to the same walks.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LogCursorTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private IDocumentStore _store = null!;
    private MartenObservabilityStore _reads = null!;

    public async Task InitializeAsync()
    {
        var conn = pg.ConnectionString;
        await RollupSchema.EnsureAsync(conn);
        _store = ObserverStore.For(conn);
        await _store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        _reads = new MartenObservabilityStore(_store, conn);
    }

    public Task DisposeAsync()
    {
        _store.Dispose();
        return Task.CompletedTask;
    }

    private async Task Write(IReadOnlyList<IngestedLog> logs)
    {
        await using var s = _store.LightweightSession();
        s.Store(logs.ToArray());
        await s.SaveChangesAsync();
    }

    [Fact]
    public Task Paging_and_tail_walk_every_row_once_in_order_and_a_late_row_appears() =>
        LogCursorCases.AssertAllAsync(_reads, Write);

    [Fact]
    public Task A_tail_walk_over_sub_microsecond_receipts_serves_each_row_once() =>
        // Postgres keeps microseconds and rounds the rest, so the cursor must be the stored value, not the document's.
        LogCursorCases.AssertSubMicrosecondReceiptsWalkOnceAsync(_reads, Write);

    [Fact]
    public async Task The_tail_poll_is_a_range_over_the_received_time_index()
    {
        await using var session = _store.QuerySession();
        var query = new LogTailQuery(Guid.NewGuid(), LogReceipt.StartingAt(LogCursorCases.Received), Search: "x");
        var command = MartenObservabilityStore.TailQuery(session, query).ToCommand();

        var plan = await ExplainWithoutSeqScan(command.CommandText, command.Parameters);

        Assert.Contains("mt_doc_ingestedlog_idx_received_at", plan, StringComparison.Ordinal);
    }

    // The plan Postgres picks when a sequential scan is ruled out: an index the predicate can use shows up in it, and a
    // predicate that does not match the index expression leaves only the (disabled, still planned) sequential scan.
    private async Task<string> ExplainWithoutSeqScan(string sql, NpgsqlParameterCollection parameters)
    {
        await using var conn = new NpgsqlConnection(pg.ConnectionString);
        await conn.OpenAsync();
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", conn))
            await off.ExecuteNonQueryAsync();
        await using var explain = new NpgsqlCommand("EXPLAIN " + sql, conn);
        foreach (NpgsqlParameter p in parameters)
            explain.Parameters.Add(p.Clone());
        var lines = new List<string>();
        await using var reader = await explain.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            lines.Add(reader.GetString(0));
        return string.Join("\n", lines);
    }
}
