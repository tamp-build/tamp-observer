using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-188: a live-tail poll reads one project's logs received after its cursor, in received order. Over the ReceivedAt
/// index every project shares, a quiet project next to busy ones walks past the busy projects' rows before it fills a
/// page. The startup schema apply builds a (project, received) index over the exact expressions the tail compares, and
/// the floor's poll plans onto it.
/// TOBS-204: the poll is checked by the rows its plan visits, under <c>EXPLAIN ANALYZE</c>, rather than by the index it
/// names: since TOBS-201 a (project, time) index also leads with the project, and for a few rows all after the cursor the
/// planner may read them through it and sort them, which visits exactly those rows. A quiet project, a busy project with a
/// backlog of pages and a long-lived project, polled near the end of its history and from its start, each visit about
/// their page, never other projects' rows or the project's whole history.
/// TOBS-205: a project holding a large share of the table that has stopped sending (<see cref="LogTailSkew"/>) polls along
/// its own rows too, where the planner had taken the ReceivedAt index every project shares.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LogProjectIndexTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const int BusyProjects = 30;
    private const int RowsPerBusyProject = 100;
    private const int QuietRows = 5;
    private const int LongRows = 300;
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private IDocumentStore _store = null!;
    private string _conn = null!;
    private readonly Guid _quiet = Guid.NewGuid();
    private readonly Guid _long = Guid.NewGuid();
    private readonly Guid[] _busy = Enumerable.Range(0, BusyProjects).Select(_ => Guid.NewGuid()).ToArray();
    private List<IngestedLog> _quietRows = [];
    private readonly List<IngestedLog> _rows = [];

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        await ObserverSchema.ApplyAsync(_store, _conn);

        // The quiet project logged a few rows early; the busy ones received thousands since. A poll for the quiet project
        // from before its rows, walked along the shared ReceivedAt index, passes every busy row received after them. The
        // long-lived project logged through the day before (a tenth of the table): its rows lie behind every busy row.
        var (service, version) = (Guid.NewGuid(), Guid.NewGuid());
        _quietRows = Enumerable.Range(0, QuietRows).Select(i => Log(_quiet, service, version, Start.AddSeconds(i), $"quiet {i}")).ToList();
        var rows = _rows;
        rows.AddRange(_quietRows);
        rows.AddRange(Enumerable.Range(0, LongRows).Select(i => Log(_long, service, version, LongReceived(i), $"long {i}")));
        for (var i = 0; i < RowsPerBusyProject; i++)
            foreach (var project in _busy)
                rows.Add(Log(project, service, version, Start.AddMinutes(1).AddMilliseconds(rows.Count), $"busy {i}"));
        await _store.BulkInsertAsync(rows);
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var analyze = new NpgsqlCommand($"ANALYZE observer.{TelemetryIndexes.LogTable}", conn);
        await analyze.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task The_schema_apply_builds_a_valid_project_and_received_index_on_the_log_table()
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"
SELECT i.indisvalid, pg_get_indexdef(i.indexrelid) FROM pg_index i
JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'observer' AND c.relname = @name", conn);
        cmd.Parameters.AddWithValue("name", TelemetryIndexes.LogProjectReceivedIndex);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync(), "the index was not built");
        Assert.True(r.GetBoolean(0), "the index is invalid");
        var def = r.GetString(1);
        Assert.Contains(TelemetryIndexes.LogTable, def, StringComparison.Ordinal);
        Assert.Contains("'ProjectId'", def, StringComparison.Ordinal);
        Assert.Contains("'ReceivedAt'", def, StringComparison.Ordinal);
        Assert.True(def.IndexOf("'ProjectId'", StringComparison.Ordinal) < def.IndexOf("'ReceivedAt'", StringComparison.Ordinal),
            $"the index must lead with the project: {def}");
    }

    [Fact]
    public async Task The_tail_poll_is_a_limited_ordered_walk_over_the_project_rows_after_its_cursor()
    {
        // Asserted as the rows the plan visits rather than the index it names (TOBS-204): which project index serves a
        // poll is the planner's choice. A quiet project's rows all after the cursor may be read through the (project,
        // time) index and sorted, which visits only those rows; what matters is that no plan walks the ReceivedAt index
        // every project shares, or the project's whole history for a page.
        var reads = new MartenObservabilityStore(_store, _conn);
        var failures = new List<string>();
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        foreach (var (read, query, max) in TailCases())
        {
            await using var session = _store.QuerySession();
            var command = MartenObservabilityStore.TailQuery(session, query).ToCommand();
            var plan = await RawReadPlans.ExplainAsync(conn, command.CommandText, command.Parameters.Cast<NpgsqlParameter>());
            if (!plan.Limited)
                failures.Add($"{read}: the plan is not limited:\n{plan}");
            if (plan.Visited(TelemetryIndexes.LogTable) > max)
                failures.Add($"{read}: visits {plan.Visited(TelemetryIndexes.LogTable)} rows, at most {max} expected:\n{plan}");

            // And it serves the project's rows after the cursor in received order (every row here has its own received
            // time, so no tie depends on how a uuid sorts).
            var expected = _rows.Where(l => l.ProjectId == query.ProjectId && l.ReceivedAt > query.After.ReceivedAt
                    && (query.Search is null || l.Body!.Contains(query.Search, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(l => l.ReceivedAt).Take(query.Limit).Select(l => l.Id);
            if (!expected.SequenceEqual((await reads.TailLogsAsync(query)).Logs.Select(l => l.Id)))
                failures.Add($"{read}: did not serve the project's next rows in received order");
        }
        Assert.True(failures.Count == 0, string.Join("\n\n", failures));
    }

    public static TheoryData<string> LargeProjectIds => [LogTailSkew.Lowest.ToString(), LogTailSkew.Highest.ToString()];

    [Theory]
    [MemberData(nameof(LargeProjectIds))]
    public async Task A_project_holding_much_of_the_table_that_stopped_sending_polls_along_its_own_rows(string largeProject)
    {
        // TOBS-205: with the project compared by equality, the planner took the ReceivedAt index every project shares for
        // this project's poll (it follows insert order, so it scored cheaper) and walked every row received since the
        // project's last: 2515 rows visited to serve 10. Its own database, since the skew is the table's whole shape. The
        // project's id sorts first, then last, among the projects: where it sorts must not change the plan.
        var connectionString = await pg.CreateDatabaseAsync();
        try
        {
            using var store = ObserverStore.For(connectionString);
            await ObserverSchema.ApplyAsync(store, connectionString);
            var data = LogTailSkew.Generate(Guid.Parse(largeProject));
            await store.BulkInsertAsync(data.Rows);
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync();
            await using (var analyze = new NpgsqlCommand($"ANALYZE observer.{TelemetryIndexes.LogTable}", conn))
                await analyze.ExecuteNonQueryAsync();

            var reads = new MartenObservabilityStore(store, connectionString);
            var failures = new List<string>();
            foreach (var (read, query, max) in LogTailSkew.Cases(data))
            {
                await using var session = store.QuerySession();
                var command = MartenObservabilityStore.TailQuery(session, query).ToCommand();
                var plan = await RawReadPlans.ExplainAsync(conn, command.CommandText, command.Parameters.Cast<NpgsqlParameter>());
                if (!plan.Limited)
                    failures.Add($"{read}: the plan is not limited:\n{plan}");
                if (plan.Visited(TelemetryIndexes.LogTable) > max)
                    failures.Add($"{read}: visits {plan.Visited(TelemetryIndexes.LogTable)} rows, at most {max} expected:\n{plan}");

                // The rows and the cursor are the ones the poll served before: the project's next rows after the
                // cursor in received order, a tie on the received instant broken on the id.
                var page = await reads.TailLogsAsync(query);
                if (!data.Expected(query).SequenceEqual(page.Logs.Select(l => l.Id)) || page.Last != data.ExpectedLast(query))
                    failures.Add($"{read}: did not serve the project's next rows in received order");
            }

            // Walked a page at a time from before its first row, at page sizes that cut through its bursts, the tail
            // serves every row of the project once, in received order.
            foreach (var limit in new[] { 3, 7 })
            {
                var (logs, _) = await LogCursorCases.TailAll(reads, data.Large, LogTailSkew.BeforeAll, limit);
                if (!data.LargeInOrder.Select(l => l.Id).SequenceEqual(logs.Select(l => l.Id)))
                    failures.Add($"a walk {limit} rows at a time did not serve every row once in received order");
            }
            Assert.True(failures.Count == 0, string.Join("\n\n", failures));
        }
        finally
        {
            await pg.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task The_quiet_project_tail_still_serves_its_own_rows_in_received_order()
    {
        var reads = new MartenObservabilityStore(_store, _conn);
        var page = await reads.TailLogsAsync(new LogTailQuery(_quiet, LogReceipt.StartingAt(Start.AddMinutes(-1)), Limit: 50));
        Assert.Equal(_quietRows.Select(l => l.Id), page.Logs.Select(l => l.Id));
    }

    /// <summary>When row <paramref name="i"/> of the long-lived project was received: one every 4 minutes over the day
    /// before the others'.</summary>
    private static DateTimeOffset LongReceived(int i) => Start.AddDays(-1).AddSeconds(240 * i);

    /// <summary>Each poll checked, with the most log rows its plan may visit. A walk over the shared ReceivedAt index visits
    /// other projects' rows; a read of the project's rows sorted afterwards visits all of them after the cursor, the
    /// project's whole history for a cursor at its start, where an ordered walk stops at the page.</summary>
    private IEnumerable<(string Read, LogTailQuery Query, long MaxRows)> TailCases()
    {
        var beforeQuiet = LogReceipt.StartingAt(Start.AddMinutes(-1));
        yield return ("quiet project, from before its rows", new LogTailQuery(_quiet, beforeQuiet, Limit: 50), QuietRows);
        yield return ("quiet project, narrowed by filters no index serves",
            new LogTailQuery(_quiet, beforeQuiet, MinSeverityNumber: 9, Limit: 50, Search: "x"), QuietRows);
        yield return ("busy project, a backlog of five pages", new LogTailQuery(_busy[0], LogReceipt.StartingAt(Start), Limit: 20), 40);
        yield return ("long-lived project, ten rows from the end of its history",
            new LogTailQuery(_long, LogReceipt.StartingAt(LongReceived(LongRows - 10)), Limit: 50), 20);
        yield return ("long-lived project, from the start of its history",
            new LogTailQuery(_long, LogReceipt.StartingAt(Start.AddDays(-2)), Limit: 50), 100);
    }

    private static IngestedLog Log(Guid project, Guid service, Guid version, DateTimeOffset received, string body) => new()
    {
        Id = Guid.NewGuid(), ProjectId = project, ServiceId = service, VersionId = version,
        TimeUnixNano = received.ToUnixTimeMilliseconds() * 1_000_000, SeverityNumber = 9, SeverityText = "INFO",
        Body = body, Attributes = [], InstanceId = "host-1", ReceiptId = "r-index", ReceivedAt = received,
    };
}
