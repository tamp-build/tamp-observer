using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-150 on the DuckDB tier, held to the same <see cref="LogCursorCases"/> as the Postgres floor: "load older" over
/// (time, id) and live tail in received order, with ties at every page boundary and a late arrival. The whole tail poll
/// (cursor, filters, order and limit) runs inside Postgres, where the floor's index serves it, so a poll copies at most a
/// page into DuckDB however old its cursor (TOBS-174).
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
    public async Task The_tail_poll_pushed_to_Postgres_is_a_limited_walk_over_the_received_time_index()
    {
        await using (var s = db.Store.LightweightSession())
        {
            // Marten creates the table (and its indexes) on first write.
            s.Store(LogCursorCases.Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())[0]);
            await s.SaveChangesAsync();
        }
        // Every filter set, caller text included, so the plan is the one a fully narrowed poll gets.
        var sql = db.Reads.TailRemoteSql(new LogTailQuery(Guid.NewGuid(), LogReceipt.StartingAt(LogCursorCases.Received),
            ServiceId: Guid.NewGuid(), MinSeverityNumber: 9, Limit: 50, Category: "c'at", Search: "it's 100%",
            EnvironmentId: Guid.NewGuid(), VersionId: Guid.NewGuid()));

        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", conn))
            await off.ExecuteNonQueryAsync();
        await using var explain = new NpgsqlCommand("EXPLAIN " + sql, conn);
        var lines = new List<string>();
        await using var reader = await explain.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            lines.Add(reader.GetString(0));
        var plan = string.Join("\n", lines);

        Assert.Contains("mt_doc_ingestedlog_idx_received_at", plan, StringComparison.Ordinal);
        Assert.StartsWith("Limit", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_poll_from_an_old_cursor_copies_at_most_a_page_and_the_walk_still_serves_every_row_once()
    {
        // TOBS-174: a tab that slept for hours, or a cursor made by hand, used to copy every row the project received
        // since the cursor into DuckDB on every poll, to keep a page of them. Hours of a project's logs, a few of them
        // in another environment, and other projects' logs between them.
        var project = Guid.NewGuid();
        var (service, version, staging) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var start = LogCursorCases.Received.AddHours(-8);
        var rows = new List<IngestedLog>();
        for (var i = 0; i < 240; i++)
        {
            var log = LogCursorCases.Seed(project, service, version)[0];
            log.Body = $"row {i}";
            log.ReceivedAt = start.AddMinutes(2 * i);
            if (i % 10 == 0)
                log.EnvironmentId = staging;
            rows.Add(log);
            var other = LogCursorCases.Seed(Guid.NewGuid(), service, version)[0];
            other.ReceivedAt = start.AddMinutes(2 * i + 1);
            rows.Add(other);
        }
        await Write(rows);
        var mine = rows.Where(l => l.ProjectId == project).ToList();
        var ancient = new LogReceipt(0, Guid.Empty);

        foreach (var (query, matching) in new[]
                 {
                     (new LogTailQuery(project, ancient, Limit: 25), mine.Count),
                     (new LogTailQuery(project, ancient, Limit: 25, EnvironmentId: staging), mine.Count / 10),
                     (new LogTailQuery(project, ancient, Limit: 25, Search: "ROW 1"), mine.Count(l => l.Body!.StartsWith("row 1", StringComparison.Ordinal))),
                 })
        {
            // What Postgres hands DuckDB for one poll is the remote query's result: a page, not everything since the cursor.
            Assert.True(matching > query.Limit, "the case must match more rows than a page");
            Assert.Equal((long)query.Limit, await CountAsync($"SELECT count(*) FROM ({db.Reads.TailRemoteSql(query)}) poll"));
            var page = await db.Reads.TailLogsAsync(query);
            Assert.Equal(query.Limit, page.Logs.Count);
        }

        // Walked a page at a time, the tail still serves every row once, in received order, exactly as the floor does.
        var floor = new Postgres.MartenObservabilityStore(db.Store, db.ConnectionString);
        foreach (var env in new Guid?[] { null, staging })
        {
            var expected = await WalkAsync(floor, project, env);
            var actual = await WalkAsync(db.Reads, project, env);
            Assert.Equal(env is null ? mine.Count : mine.Count / 10, expected.Count);
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public async Task Tail_text_filters_are_literal_and_match_the_Postgres_floor()
    {
        // The tail's text filters are written into the remote query (postgres_query takes no parameters): quotes,
        // backslashes and LIKE wildcards in them must reach Postgres as plain characters, as the floor binds them.
        var project = Guid.NewGuid();
        var (service, version) = (Guid.NewGuid(), Guid.NewGuid());
        var rows = LogSearchCases.Bodies.Select((b, i) =>
        {
            var log = LogCursorCases.Seed(project, service, version)[0];
            log.Body = b.Body;
            log.Attributes = new Dictionary<string, string> { ["log.category"] = b.Body[4..] };
            log.ReceivedAt = LogCursorCases.Received.AddTicks(i * 10L);
            return log;
        }).ToList();
        await Write(rows);
        var floor = new Postgres.MartenObservabilityStore(db.Store, db.ConnectionString);
        var from = LogReceipt.StartingAt(LogCursorCases.Received);

        async Task Same(LogTailQuery query, string label)
        {
            var expected = (await floor.TailLogsAsync(query)).Logs.Select(l => l.Id).ToList();
            var actual = (await db.Reads.TailLogsAsync(query)).Logs.Select(l => l.Id).ToList();
            Assert.True(expected.SequenceEqual(actual), $"{label}: floor {expected.Count}, duckdb {actual.Count}");
        }

        foreach (var c in LogSearchCases.Cases)
        {
            var query = new LogTailQuery(project, from, Search: c.Search);
            var tags = LogSearchCases.Tags((await floor.TailLogsAsync(query)).Logs.Select(l => l.Body));
            Assert.True(c.Expected.SequenceEqual(tags), $"postgres, search [{c.Search}]: {string.Join(",", tags)}");
            await Same(query, $"search [{c.Search}]");
        }
        foreach (var (tag, body) in LogSearchCases.Bodies)
        {
            var query = new LogTailQuery(project, from, Category: body[4..]);
            await Same(query, $"category [{body[4..]}]");
            Assert.Equal(tag, LogSearchCases.Tags((await db.Reads.TailLogsAsync(query)).Logs.Select(l => l.Body)).Single());
        }
    }

    private static async Task<List<Guid>> WalkAsync(IObservabilityStore store, Guid project, Guid? environment)
    {
        var all = new List<Guid>();
        var at = new LogReceipt(0, Guid.Empty);
        for (var guard = 0; guard < 1000; guard++)
        {
            var page = await store.TailLogsAsync(new LogTailQuery(project, at, Limit: 25, EnvironmentId: environment));
            if (page.Last is not { } last)
                return all;
            all.AddRange(page.Logs.Select(l => l.Id));
            at = last;
        }
        throw new InvalidOperationException("the tail never caught up");
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}
