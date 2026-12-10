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
/// page into DuckDB however old its cursor (TOBS-174), and walks only its own project's rows (TOBS-188), also for a
/// project holding a large share of the table that has stopped sending (TOBS-205).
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
    public async Task The_tail_poll_pushed_to_Postgres_is_a_limited_walk_over_the_project_rows_after_its_cursor()
    {
        // TOBS-188: a quiet project beside busy ones. Its rows were received first and theirs after, so a walk along the
        // ReceivedAt index every project shares passes every busy row before it finds the end of the quiet project's.
        var (service, version) = (Guid.NewGuid(), Guid.NewGuid());
        var quiet = LogCursorCases.Seed(Guid.NewGuid(), service, version).Take(3).ToList();
        var rows = new List<IngestedLog>(quiet);
        var busy = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToArray();
        for (var i = 0; i < 60; i++)
            foreach (var project in busy)
            {
                var log = LogCursorCases.Seed(project, service, version)[0];
                log.ReceivedAt = LogCursorCases.Received.AddMinutes(1).AddMilliseconds(rows.Count);
                rows.Add(log);
            }
        await db.Store.BulkInsertAsync(rows);
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using (var analyze = new NpgsqlCommand("ANALYZE observer.mt_doc_ingestedlog", conn))
            await analyze.ExecuteNonQueryAsync();
        // Checked by the rows the plan visits rather than the index it names (TOBS-204): since TOBS-201 a (project, time)
        // index also leads with the project, and for a few rows all after the cursor the planner may read them through it
        // and sort them, which visits exactly those rows. A walk over the ReceivedAt index every project shares visits the
        // busy rows; a read of a busy project's backlog sorted afterwards visits all of it rather than a page.
        var from = LogReceipt.StartingAt(LogCursorCases.Received.AddMinutes(-1));
        // Every filter no index serves, caller text included, so the plan is the one such a narrowed poll gets; and
        // none. A service or version filter can read through that id's own index instead (TOBS-197), when the planner
        // finds it cheaper, as it does for an id no row carries; that is covered by the id filter test below.
        var failures = new List<string>();
        foreach (var (read, query, max) in new (string, LogTailQuery, long)[]
                 {
                     ("quiet project", new LogTailQuery(quiet[0].ProjectId, from, Limit: 50), quiet.Count),
                     ("quiet project, narrowed", new LogTailQuery(quiet[0].ProjectId, from, MinSeverityNumber: 9, Limit: 50,
                         Category: "c'at", Search: "it's 100%", EnvironmentId: Guid.NewGuid()), quiet.Count),
                     ("busy project, a backlog of three pages", new LogTailQuery(busy[0], from, Limit: 20), 40),
                 })
        {
            var plan = await RawReadPlans.ExplainAsync(conn, db.Reads.TailRemoteSql(query));
            if (!plan.Limited)
                failures.Add($"{read}: the plan is not limited:\n{plan}");
            if (plan.Visited(Postgres.TelemetryIndexes.LogTable) > max)
                failures.Add($"{read}: visits {plan.Visited(Postgres.TelemetryIndexes.LogTable)} rows, at most {max} expected:\n{plan}");
        }
        Assert.True(failures.Count == 0, string.Join("\n\n", failures));

        // The quiet project's poll serves its own rows, as the floor's does.
        var floor = new Postgres.MartenObservabilityStore(db.Store, db.ConnectionString);
        var expected = (await floor.TailLogsAsync(new LogTailQuery(quiet[0].ProjectId, from))).Logs.Select(l => l.Id).ToList();
        Assert.Equal(quiet.Select(l => l.Id).Order(), expected.Order());
        Assert.Equal(expected, (await db.Reads.TailLogsAsync(new LogTailQuery(quiet[0].ProjectId, from))).Logs.Select(l => l.Id));
    }

    [Fact]
    public async Task A_project_holding_much_of_the_table_that_stopped_sending_polls_along_its_own_rows_as_the_floor_does()
    {
        // TOBS-205: the pushed-down poll compared the project by equality, as the floor did, and Postgres served it from the
        // ReceivedAt index every project shares, walking every row received since the project's last. Both tiers now
        // bound the project as a range from itself to itself and order by the project first. The project's id sorts after
        // every other project's in the fixture's database, where a row comparison led by the project misestimated most.
        var data = LogTailSkew.Generate(LogTailSkew.Highest);
        await db.Store.BulkInsertAsync(data.Rows);
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using (var analyze = new NpgsqlCommand("ANALYZE observer.mt_doc_ingestedlog", conn))
            await analyze.ExecuteNonQueryAsync();

        var floor = new Postgres.MartenObservabilityStore(db.Store, db.ConnectionString);
        var failures = new List<string>();
        foreach (var (read, query, max) in LogTailSkew.Cases(data))
        {
            var plan = await RawReadPlans.ExplainAsync(conn, db.Reads.TailRemoteSql(query));
            if (!plan.Limited)
                failures.Add($"{read}: the plan is not limited:\n{plan}");
            if (plan.Visited(Postgres.TelemetryIndexes.LogTable) > max)
                failures.Add($"{read}: visits {plan.Visited(Postgres.TelemetryIndexes.LogTable)} rows, at most {max} expected:\n{plan}");

            // The same rows, in the same order, ending at the same cursor, as the floor serves and as before.
            var expected = await floor.TailLogsAsync(query);
            var actual = await db.Reads.TailLogsAsync(query);
            if (!data.Expected(query).SequenceEqual(expected.Logs.Select(l => l.Id)) || expected.Last != data.ExpectedLast(query))
                failures.Add($"{read}: the floor did not serve the project's next rows in received order");
            if (!expected.Logs.Select(l => l.Id).SequenceEqual(actual.Logs.Select(l => l.Id)) || expected.Last != actual.Last)
                failures.Add($"{read}: DuckDB served {actual.Logs.Count} rows to {actual.Last}, the floor {expected.Logs.Count} to {expected.Last}");
        }

        // Walked a page at a time at sizes that cut through the bursts, so the id breaks the tie at page boundaries, both
        // tiers serve every row of the project once, in received order.
        foreach (var limit in new[] { 7, 13 })
        {
            var (onFloor, _) = await LogCursorCases.TailAll(floor, data.Large, LogTailSkew.BeforeAll, limit);
            var (onDuckDb, _) = await LogCursorCases.TailAll(db.Reads, data.Large, LogTailSkew.BeforeAll, limit);
            if (!data.LargeInOrder.Select(l => l.Id).SequenceEqual(onFloor.Select(l => l.Id)))
                failures.Add($"the floor's walk {limit} rows at a time did not serve every row once in received order");
            if (!onFloor.Select(l => l.Id).SequenceEqual(onDuckDb.Select(l => l.Id)))
                failures.Add($"DuckDB's walk {limit} rows at a time did not serve the floor's rows");
        }
        Assert.True(failures.Count == 0, string.Join("\n\n", failures));
    }

    [Fact]
    public async Task The_tail_id_filters_use_the_floors_id_indexes_and_serve_the_floors_rows()
    {
        // TOBS-197: a loud project whose rows nearly all share one service, version and environment, with a few rows in
        // rare ones. The id filters reach Postgres compared as uuid, as Marten compares a Guid member and as its
        // ServiceId and VersionId indexes are built, so a poll narrowed to a rare id reads those few rows through that
        // index. Compared as text, neither index matched and the poll walked the whole project to fill its page.
        var project = Guid.NewGuid();
        var (service, version) = (Guid.NewGuid(), Guid.NewGuid());
        var (rareService, rareVersion, rareEnv) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var rows = new List<IngestedLog>();
        for (var i = 0; i < 1500; i++)
        {
            var log = LogCursorCases.Seed(project, service, version)[0];
            log.ReceivedAt = LogCursorCases.Received.AddMilliseconds(i);
            // Overlapping rare sets, so each filter selects different rows: of every 300 rows, the service of rows 0 to
            // 3, the version of rows 2 to 5 and the environment of rows 4 to 7 are the rare ones.
            var k = i % 300;
            if (k < 4)
                log.ServiceId = rareService;
            if (k is >= 2 and < 6)
                log.VersionId = rareVersion;
            if (k is >= 4 and < 8)
                log.EnvironmentId = rareEnv;
            rows.Add(log);
        }
        await db.Store.BulkInsertAsync(rows);
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using (var analyze = new NpgsqlCommand("ANALYZE observer.mt_doc_ingestedlog", conn))
            await analyze.ExecuteNonQueryAsync();
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", conn))
            await off.ExecuteNonQueryAsync();
        var serviceIndex = await IndexOverAsync(conn, "ServiceId");
        var versionIndex = await IndexOverAsync(conn, "VersionId");

        var from = LogReceipt.StartingAt(LogCursorCases.Received.AddMinutes(-1));
        var floor = new Postgres.MartenObservabilityStore(db.Store, db.ConnectionString);
        foreach (var (query, index, matching) in new (LogTailQuery, string?, int)[]
                 {
                     (new LogTailQuery(project, from, ServiceId: rareService, Limit: 50), serviceIndex,
                         rows.Count(l => l.ServiceId == rareService)),
                     (new LogTailQuery(project, from, Limit: 50, VersionId: rareVersion), versionIndex,
                         rows.Count(l => l.VersionId == rareVersion)),
                     // No index is built over EnvironmentId on either tier: it compares as the floor compares it, so the
                     // two serve the same rows.
                     (new LogTailQuery(project, from, Limit: 50, EnvironmentId: rareEnv), null,
                         rows.Count(l => l.EnvironmentId == rareEnv)),
                     // Every filter at once, caller text included.
                     (new LogTailQuery(project, from, ServiceId: rareService, MinSeverityNumber: 9, Limit: 50, Category: "c'at",
                         Search: "it's 100%", EnvironmentId: rareEnv, VersionId: rareVersion), null, 0),
                     (new LogTailQuery(project, from, ServiceId: rareService, Limit: 50, VersionId: rareVersion), null,
                         rows.Count(l => l.ServiceId == rareService && l.VersionId == rareVersion)),
                 })
        {
            var lines = await ExplainAsync(conn, db.Reads.TailRemoteSql(query));
            var plan = string.Join("\n", lines);
            Assert.StartsWith("Limit", lines[0], StringComparison.Ordinal);
            if (index is not null)
                Assert.True(plan.Contains(index, StringComparison.Ordinal), $"the poll must read through {index}:\n{plan}");

            var expected = (await floor.TailLogsAsync(query)).Logs.Select(l => l.Id).ToList();
            var actual = (await db.Reads.TailLogsAsync(query)).Logs.Select(l => l.Id).ToList();
            Assert.Equal(matching, expected.Count);
            Assert.Equal(expected, actual);
        }
    }

    // The one index on the log table built over a Guid member, which Marten builds over a uuid cast of the member.
    private static async Task<string> IndexOverAsync(NpgsqlConnection conn, string member)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT indexname, indexdef FROM pg_indexes WHERE schemaname = 'observer' AND tablename = 'mt_doc_ingestedlog'"
            + " AND strpos(indexdef, @member) > 0", conn);
        cmd.Parameters.AddWithValue("member", $"'{member}'");
        var found = new List<(string Name, string Def)>();
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                found.Add((reader.GetString(0), reader.GetString(1)));
        var (name, def) = Assert.Single(found);
        Assert.Contains("uuid", def, StringComparison.Ordinal);
        return name;
    }

    private static async Task<List<string>> ExplainAsync(NpgsqlConnection conn, string sql)
    {
        await using var explain = new NpgsqlCommand("EXPLAIN " + sql, conn);
        var lines = new List<string>();
        await using var reader = await explain.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            lines.Add(reader.GetString(0));
        return lines;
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
        for (var i = 0; i < 300; i++)
        {
            var log = LogCursorCases.Seed(project, service, version)[0];
            log.Body = $"row {i}";
            log.ReceivedAt = start.AddMinutes(2 * i);
            if (i % 5 == 0)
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
                     (new LogTailQuery(project, ancient, Limit: 25, EnvironmentId: staging), mine.Count / 5),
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
            Assert.Equal(env is null ? mine.Count : mine.Count / 5, expected.Count);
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
