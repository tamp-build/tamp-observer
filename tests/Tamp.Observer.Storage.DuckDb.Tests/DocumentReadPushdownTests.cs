using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-199: every DuckDB read of the span and log documents runs its selection inside Postgres (postgres_query), as the
/// live tail (TOBS-174) and the metric reads (TOBS-187) do. Read through the attach, their predicates were JSON
/// expressions the attach does not push into Postgres, so each read copied the whole table, every project's rows, into
/// DuckDB to narrow it there. Pushed down, each selection is a range over the floor's own indexes where it has one, a
/// window read hands DuckDB at most a page, and caller text reaches Postgres as plain characters, selecting what the
/// floor selects.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DocumentReadPushdownTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private const string SpanTable = "mt_doc_ingestedspan";
    private const string LogTable = "mt_doc_ingestedlog";

    // Stands for the table's own event time member in the expected index lists below.
    private const string EventTime = "@time";

    [Fact]
    public async Task Document_reads_select_in_Postgres_through_the_floors_indexes()
    {
        // Many projects, each with spans and logs across the window, so every read's selection has rows to narrow.
        var window = new TimeWindow(1_000_000_000_000, 2_000_000_000_000);
        var step = (window.EndUnixNano - window.StartUnixNano) / 50;
        var projects = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToArray();
        var (service, env) = (Guid.NewGuid(), Guid.NewGuid());
        // A release per project and tenth of its rows, so a release narrows to a few rows of one project.
        var versions = projects.ToDictionary(p => p, _ => Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToArray());
        var spans = new List<IngestedSpan>();
        var logs = new List<IngestedLog>();
        foreach (var p in projects)
            for (var i = 0; i < 50; i++)
            {
                var at = window.StartUnixNano + i * step;
                var attrs = new Dictionary<string, string> { ["tamp.session.id"] = $"s-{i % 5}", ["exception.stacktrace"] = $"at Frame{i % 3}" };
                var span = Span(p, service, $"op-{i % 4}", at, 1_000, status: i % 3 == 0 ? 2 : 0, trace: $"trace-{p:N}-{i}",
                    fingerprint: i % 3 == 0 ? $"fp-{i % 2}" : null, attrs: attrs);
                span.Id = Guid.NewGuid();
                span.EnvironmentId = env;
                span.VersionId = versions[p][i % 10];
                spans.Add(span);
                var log = Log(p, service, at, $"line {i}", trace: $"trace-{p:N}-{i}", fingerprint: i % 4 == 0 ? $"fp-{i % 2}" : null, attrs: attrs);
                log.Id = Guid.NewGuid();
                log.EnvironmentId = env;
                log.VersionId = versions[p][i % 10];
                logs.Add(log);
            }
        await db.Store.BulkInsertAsync(spans);
        await db.Store.BulkInsertAsync(logs);
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        foreach (var table in new[] { SpanTable, LogTable })
        {
            await using var analyze = new NpgsqlCommand($"ANALYZE observer.{table}", conn);
            await analyze.ExecuteNonQueryAsync();
        }
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", conn))
            await off.ExecuteNonQueryAsync();

        var sent = new List<string>();
        using var reads = new DuckDbObservabilityStore(db.ConnectionString) { OnRemoteQuery = sent.Add };
        var p7 = projects[7];
        var version = versions[p7][0];
        // A trace of its own: each project's trace ids are its own, so the trace narrows to a few rows.
        var trace3 = $"trace-{p7:N}-3";
        var page = new LogKey(window.StartUnixNano + 20 * step, Guid.NewGuid());
        // Each read, and the floor index each of its selections must read through: its event time (StartUnixNano for
        // spans, TimeUnixNano for logs), the trace, the version. The series read a row's chart time, which is its event
        // time or its received time (TOBS-156), so they range over both indexes. The reads by fingerprint or session go
        // through the (project, fingerprint) and (project, session) indexes, checked in RawTableIndexPushdownTests.
        var cases = new (string Read, Func<Task> Run, string[] Indexes, bool Limited)[]
        {
            ("log window", () => reads.GetLogsAsync(new LogQuery(p7, window, Limit: 20)), [EventTime], true),
            ("log window, ascending", () => reads.GetLogsAsync(new LogQuery(p7, window, Limit: 20, Ascending: true)), [EventTime], true),
            ("log window, text filters, paged", () => reads.GetLogsAsync(new LogQuery(p7, window, MinSeverityNumber: 9, Limit: 20,
                Category: "c'at", SessionId: "s-1", Search: "it's 100%", Before: page, EnvironmentId: env)), [EventTime], true),
            ("trace", () => reads.GetTraceAsync(p7, trace3), ["TraceId"], false),
            ("latency", () => reads.GetLatencyPercentilesAsync(new SpanQuery(p7, window)), [EventTime], false),
            ("operation issues", () => reads.GetOperationIssuesAsync(new SpanQuery(p7, window, EnvironmentId: env)), [EventTime], false),
            ("issue environments", () => reads.GetIssueEnvironmentCountsAsync(p7, "fp-0", window), [EventTime], false),
            ("stack traces", () => reads.GetExceptionStacktracesAsync(p7, version), ["VersionId"], true),
            ("latest by trace", () => reads.GetLatestOccurrenceByTraceAsync(p7, trace3), ["TraceId"], true),
            ("span series", () => reads.GetSpanSeriesAsync(new SpanQuery(p7, window), 5), [EventTime, "ReceivedAt"], false),
            ("issue series", () => reads.GetIssueSeriesAsync(p7, window, 5, env), [EventTime, "ReceivedAt"], false),
            ("issue sessions", () => reads.GetIssueSessionCountAsync(p7, window), [EventTime, "ReceivedAt"], false),
        };
        var indexes = new Dictionary<(string Table, string Member), string>();
        var failures = new List<string>();
        foreach (var (read, run, expected, limited) in cases)
        {
            sent.Clear();
            await run();
            Assert.True(sent.Count > 0, $"{read}: nothing was sent to Postgres");
            foreach (var sql in sent)
            {
                var table = sql.Contains(SpanTable, StringComparison.Ordinal) ? SpanTable : LogTable;
                var lines = await ExplainAsync(conn, sql);
                var plan = string.Join("\n", lines);
                if (plan.Contains("Seq Scan", StringComparison.Ordinal))
                    failures.Add($"{read} scans {table}:\n{plan}");
                if (limited && !lines[0].StartsWith("Limit", StringComparison.Ordinal))
                    failures.Add($"{read} is not limited in Postgres:\n{plan}");
                foreach (var member in expected)
                {
                    var name = member == EventTime ? (table == SpanTable ? "StartUnixNano" : "TimeUnixNano") : member;
                    if (!indexes.TryGetValue((table, name), out var index))
                        indexes[(table, name)] = index = await IndexOverAsync(conn, table, name);
                    var definition = await IndexDefinitionAsync(conn, index);
                    // The observer's (project, ...) indexes (TOBS-188, TOBS-201) lead with the project every read
                    // selects, so any of them keeps the read to one project's rows; here every row of a project is in
                    // the window, so the planner may take whichever is smallest with the project alone. Which one
                    // serves each read over a longer history is checked in RawTableIndexPushdownTests.
                    string[] accepted = [index, .. await ProjectIndexesAsync(conn, table)];
                    if (!accepted.Any(i => plan.Contains(i, StringComparison.Ordinal)))
                        failures.Add($"{read} must read {table} through {string.Join(" or ", accepted)} ({definition}):\n{plan}");
                }
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n\n", failures));

        // And each read returns the project asked for only.
        var floor = new MartenObservabilityStore(db.Store, db.ConnectionString);
        Assert.Equal(50, (await reads.GetLatencyPercentilesAsync(new SpanQuery(p7, window))).Count);
        Assert.Equal(await floor.GetLatencyPercentilesAsync(new SpanQuery(p7, window)), await reads.GetLatencyPercentilesAsync(new SpanQuery(p7, window)));
        Assert.Equal(TelemetryShape.Of((await floor.GetTraceAsync(p7, trace3)).Logs), TelemetryShape.Of((await reads.GetTraceAsync(p7, trace3)).Logs));
        Assert.Single((await reads.GetTraceAsync(p7, trace3)).Spans);
        Assert.Equal(await floor.GetExceptionStacktracesAsync(p7, version), await reads.GetExceptionStacktracesAsync(p7, version));
        Assert.Equal(3, (await reads.GetExceptionStacktracesAsync(p7, version))!.Count);
        Assert.Equal(await floor.GetIssueEnvironmentCountsAsync(p7, "fp-0", window), await reads.GetIssueEnvironmentCountsAsync(p7, "fp-0", window));
        Assert.Equal(await floor.GetOperationIssuesAsync(new SpanQuery(p7, window)), await reads.GetOperationIssuesAsync(new SpanQuery(p7, window)));
    }

    [Fact]
    public async Task A_window_read_copies_at_most_a_page_and_pages_as_the_floor_does()
    {
        // A project's logs across the window with other projects' logs between them, a few in another environment and
        // a few carrying a word the search looks for. Before TOBS-199 every page copied every one of them into DuckDB.
        var window = new TimeWindow(0, 10_000_000);
        var project = Guid.NewGuid();
        var (service, staging) = (Guid.NewGuid(), Guid.NewGuid());
        var rows = new List<IngestedLog>();
        for (var i = 0; i < 300; i++)
        {
            var log = Log(project, service, 1_000 + i * 10_000, i % 7 == 0 ? $"row {i} Needle" : $"row {i}");
            if (i % 5 == 0)
                log.EnvironmentId = staging;
            rows.Add(log);
            // Ties on time, so the keyset's id half decides some page boundaries.
            if (i % 9 == 0)
                rows.Add(Log(project, service, 1_000 + i * 10_000, $"row {i} twin"));
            rows.Add(Log(Guid.NewGuid(), service, 1_000 + i * 10_000 + 5, "elsewhere Needle"));
        }
        foreach (var row in rows)
            row.Id = Guid.NewGuid();
        await db.Store.BulkInsertAsync(rows);
        var floor = new MartenObservabilityStore(db.Store, db.ConnectionString);
        var sent = new List<string>();
        using var reads = new DuckDbObservabilityStore(db.ConnectionString) { OnRemoteQuery = sent.Add };

        foreach (var (query, matching) in new[]
                 {
                     (new LogQuery(project, window, Limit: 25), rows.Count(l => l.ProjectId == project)),
                     (new LogQuery(project, window, Limit: 25, EnvironmentId: staging), 60),
                     (new LogQuery(project, window, Limit: 10, Search: "NEEDLE"), 43),
                 })
        {
            // What Postgres hands DuckDB for one page is the remote query's result: a page, not the window.
            Assert.True(matching > query.Limit, "the case must match more rows than a page");
            sent.Clear();
            Assert.Equal(query.Limit, (await reads.GetLogsAsync(query)).Count);
            Assert.Equal((long)query.Limit, await CountAsync($"SELECT count(*) FROM ({Assert.Single(sent)}) page"));

            // Walked a page at a time, the window serves every matching row once, in the floor's order.
            var expected = await WalkAsync(floor, query);
            Assert.Equal(matching, expected.Count);
            Assert.Equal(expected, await WalkAsync(reads, query));
        }
    }

    [Fact]
    public async Task Caller_text_written_into_the_remote_query_is_literal_and_reads_match_the_floor()
    {
        // postgres_query takes no parameters, so a fingerprint, session or trace id is written into the remote query.
        // Quotes, backslashes, LIKE wildcards and non-ASCII must reach Postgres as plain characters, as the floor binds
        // them: each value reads its own occurrences only, never a look-alike's, and never another project's.
        var (project, other) = (Guid.NewGuid(), Guid.NewGuid());
        var service = Guid.NewGuid();
        string[] texts = ["it's", "it''s", "back\\slash", "100%", "1000", "under_score", "underXscore", "caf\u00e9", "a'); DROP TABLE x; --"];
        var window = new TimeWindow(0, 100_000);
        var docs = new List<object>();
        foreach (var (text, i) in texts.Select((t, i) => (t, i)))
        {
            Dictionary<string, string> Attrs() => new()
            {
                ["tamp.session.id"] = text, ["exception.type"] = "Boom", ["exception.message"] = text,
                ["exception.stacktrace"] = $"at {text}",
            };
            docs.Add(Span(project, service, "op", 1_000 + i * 10, 5, status: 2, trace: text, fingerprint: text, attrs: Attrs()));
            docs.Add(Log(project, service, 2_000 + i * 10, $"log {i}", severity: 17, trace: text, fingerprint: text, attrs: Attrs()));
            // The same text in another project, newer: never read for this one.
            docs.Add(Span(other, service, "op", 50_000 + i, 5, status: 2, trace: text, fingerprint: text, attrs: Attrs()));
            docs.Add(Log(other, service, 60_000 + i, "other", severity: 17, trace: text, fingerprint: text, attrs: Attrs()));
        }
        await db.Save([.. docs]);
        var floor = new MartenObservabilityStore(db.Store, db.ConnectionString);
        var duck = db.Reads;

        foreach (var (text, i) in texts.Select((t, i) => (t, i)))
        {
            var latest = await floor.GetLatestOccurrenceAsync(project, text);
            Assert.True(latest is { Source: "log" } && latest.AtUnixNano == 2_000 + i * 10, $"[{text}]: floor latest {latest}");
            Assert.Equal(latest, await duck.GetLatestOccurrenceAsync(project, text));
            Assert.Equal(await floor.GetLatestOccurrenceBySessionAsync(project, text), await duck.GetLatestOccurrenceBySessionAsync(project, text));
            Assert.Equal(await floor.GetLatestOccurrenceByTraceAsync(project, text), await duck.GetLatestOccurrenceByTraceAsync(project, text));
            var listed = await duck.GetOccurrencesBySessionAsync(project, text);
            Assert.Equal(await floor.GetOccurrencesBySessionAsync(project, text), listed);
            Assert.Equal(2, listed.Count);
            Assert.Equal(await floor.GetLatestExceptionAsync(project, text), await duck.GetLatestExceptionAsync(project, text));
            Assert.Equal(text, (await duck.GetLatestExceptionAsync(project, text))!.Message);
            Assert.Equal(await floor.GetIssueEnvironmentCountsAsync(project, text, window), await duck.GetIssueEnvironmentCountsAsync(project, text, window));
            Assert.Equal(2, Assert.Single(await duck.GetIssueEnvironmentCountsAsync(project, text, window)).Count);
            var expected = await floor.GetTraceAsync(project, text);
            var actual = await duck.GetTraceAsync(project, text);
            Assert.Equal(TelemetryShape.Of(expected.Spans), TelemetryShape.Of(actual.Spans));
            Assert.Equal(TelemetryShape.Of(expected.Logs), TelemetryShape.Of(actual.Logs));
            Assert.Equal((1, 1), (actual.Spans.Count, actual.Logs.Count));
        }

        // The session list's counts: one fingerprint per session, the look-alikes apart. The floor counts these from its
        // rollup, which this test does not write, so DuckDB is held to the documents.
        var counts = await duck.GetSessionIssueCountsAsync(project, [.. texts, "no such session"]);
        Assert.NotNull(counts);
        Assert.Equal(texts.Order(StringComparer.Ordinal), counts.Keys.Order(StringComparer.Ordinal));
        Assert.All(counts.Values, n => Assert.Equal(1, n));
    }

    private static async Task<List<Guid>> WalkAsync(IObservabilityStore store, LogQuery query)
    {
        var all = new List<Guid>();
        LogKey? before = null;
        for (var guard = 0; guard < 1000; guard++)
        {
            var page = await store.GetLogsAsync(query with { Before = before });
            all.AddRange(page.Select(l => l.Id));
            if (page.Count < query.Limit)
                return all;
            before = new LogKey(page[^1].TimeUnixNano, page[^1].Id);
        }
        throw new InvalidOperationException("the window walk never ended");
    }

    // The one index on the table built over the member, other than the log table's (project, received) index.
    private static async Task<string> IndexOverAsync(NpgsqlConnection conn, string table, string member)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT indexname FROM pg_indexes WHERE schemaname = 'observer' AND tablename = @table"
            + " AND strpos(indexdef, @member) > 0 AND strpos(indexdef, '''ProjectId''') = 0", conn);
        cmd.Parameters.AddWithValue("table", table);
        cmd.Parameters.AddWithValue("member", $"'{member}'");
        var found = new List<string>();
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                found.Add(reader.GetString(0));
        return Assert.Single(found);
    }

    // The observer's own (project, ...) indexes on the table (TelemetryIndexes).
    private static async Task<List<string>> ProjectIndexesAsync(NpgsqlConnection conn, string table)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT indexname FROM pg_indexes WHERE schemaname = 'observer' AND tablename = @table"
            + " AND strpos(indexdef, '''ProjectId''') > 0", conn);
        cmd.Parameters.AddWithValue("table", table);
        var found = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            found.Add(reader.GetString(0));
        return found;
    }

    private static async Task<string> IndexDefinitionAsync(NpgsqlConnection conn, string index)
    {
        await using var cmd = new NpgsqlCommand("SELECT indexdef FROM pg_indexes WHERE indexname = @index", conn);
        cmd.Parameters.AddWithValue("index", index);
        return (string)(await cmd.ExecuteScalarAsync())!;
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

    private async Task<long> CountAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}
