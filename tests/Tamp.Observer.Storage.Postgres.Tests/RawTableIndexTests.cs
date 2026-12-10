using System.Collections.Concurrent;
using Marten;
using Marten.Services;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Tests.Shared.RawReadPlans;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-201: the startup schema apply builds the raw span and log tables' (project, ...) indexes, each valid, over the
/// expressions the reads use, and puts back one that was dropped or left invalid. The floor's main raw reads, run against
/// a realistic multi-project dataset under <c>EXPLAIN ANALYZE</c>, go through them and visit about the rows they select,
/// never every project's: the log window, the percentiles and operation issues, the latest occurrence and exception by
/// fingerprint, the session reads, and (through Marten's own indexes) the trace reads. The span and session series and
/// the session issue counts read the rollup on this tier, not the raw tables.
/// TOBS-202: the percentiles and the operation issues compare their scope as uuid, so a read narrowed by service or
/// release goes through the ServiceId or VersionId index, and selects what it did.
/// TOBS-203: so do the issue environment breakdown, which then goes through the (project, fingerprint, time) indexes and
/// visits only the Issue's occurrences in the window, and an environment's fingerprint counts, which then visit only the
/// project's rows; both select what they did.
/// TOBS-204: the startup schema apply creates statistics on each table's fingerprint expression, so once the table is
/// analyzed the planner sees how few rows "has a fingerprint" keeps: the unnarrowed operation issues and the fingerprint
/// counts go through the (project, fingerprint, ...) indexes and visit only the error occurrences.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RawTableIndexTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private readonly SqlRecorder _recorder = new();
    private IDocumentStore _store = null!;
    private string _conn = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = DocumentStore.For(o =>
        {
            ObserverStoreConfiguration.Configure(o, _conn);
            o.Logger(_recorder);
        });
        await ObserverSchema.ApplyAsync(_store, _conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    /// <summary>Each index this ticket adds, with the members it is built over in order and its condition, if partial.</summary>
    public static TheoryData<string, string[], string?> Indexes => new()
    {
        { TelemetryIndexes.LogProjectTimeIndex, ["ProjectId", "TimeUnixNano"], null },
        { TelemetryIndexes.LogFingerprintIndex, ["ProjectId", "Fingerprint", "TimeUnixNano"], "Fingerprint" },
        { TelemetryIndexes.LogSessionIndex, ["ProjectId", "tamp.session.id", "TimeUnixNano"], "Fingerprint|tamp.session.id" },
        { TelemetryIndexes.SpanProjectStartIndex, ["ProjectId", "StartUnixNano"], null },
        { TelemetryIndexes.SpanProjectReceivedIndex, ["ProjectId", "ReceivedAt"], null },
        { TelemetryIndexes.SpanFingerprintIndex, ["ProjectId", "Fingerprint", "StartUnixNano"], "Fingerprint" },
        { TelemetryIndexes.SpanSessionIndex, ["ProjectId", "tamp.session.id", "StartUnixNano"], "Fingerprint|tamp.session.id" },
    };

    [Theory]
    [MemberData(nameof(Indexes))]
    public async Task The_schema_apply_builds_each_index_valid_over_the_expressions_the_reads_use(string index, string[] members, string? partial)
    {
        var (valid, def) = await IndexAsync(index);
        Assert.True(valid, $"{index} is invalid");
        var (columns, where) = def.IndexOf(" WHERE ", StringComparison.Ordinal) is var w and >= 0 ? (def[..w], def[w..]) : (def, "");
        var at = members.Select(m => columns.IndexOf($"'{m}'", StringComparison.Ordinal)).ToArray();
        Assert.True(at.All(i => i >= 0) && at.Order().SequenceEqual(at), $"{index} must be built over {string.Join(", ", members)} in that order: {def}");
        // The project and the ids compare as uuid, the times as bigint, the received time as Marten's timestamptz.
        Assert.Contains("'ProjectId'::text))::uuid", columns, StringComparison.Ordinal);
        if (members.Any(m => m.EndsWith("UnixNano", StringComparison.Ordinal)))
            Assert.Contains("::bigint", columns, StringComparison.Ordinal);
        if (members.Contains("ReceivedAt"))
            Assert.Contains("mt_immutable_timestamptz", columns, StringComparison.Ordinal);
        if (partial is null)
            Assert.Equal("", where);
        else
            foreach (var member in partial.Split('|'))
                Assert.Contains($"'{member}'::text) IS NOT NULL", where, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(TelemetryIndexes.SpanFingerprintStatistics, SpanTable)]
    [InlineData(TelemetryIndexes.LogFingerprintStatistics, LogTable)]
    public async Task The_schema_apply_creates_statistics_on_each_tables_fingerprint_expression(string statistics, string table)
    {
        // TOBS-204: over exactly the expression the reads compare, which is how Postgres matches statistics to a predicate.
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        Assert.Equal($"CREATE STATISTICS observer.{statistics} ON (data ->> 'Fingerprint'::text) FROM observer.{table}",
            await StatisticsAsync(conn, statistics));
    }

    [Fact]
    public async Task A_dropped_or_invalid_index_is_put_back_on_the_next_start()
    {
        // An install from before an index, an operator's DROP INDEX and a concurrent build interrupted midway (which
        // leaves an INVALID index that IF NOT EXISTS alone would skip forever) all get it back on the next schema apply.
        var names = TelemetryIndexes.Names.ToList();
        await using (var conn = new NpgsqlConnection(_conn))
        {
            await conn.OpenAsync();
            for (var i = 0; i < names.Count; i++)
            {
                var sql = i % 2 == 0
                    ? $"DROP INDEX observer.{names[i]}"
                    : $"UPDATE pg_index SET indisvalid = false WHERE indexrelid = 'observer.{names[i]}'::regclass";
                await using var cmd = new NpgsqlCommand(sql, conn);
                await cmd.ExecuteNonQueryAsync();
            }
            // And an operator's DROP STATISTICS (TOBS-204).
            await using var drop = new NpgsqlCommand($"DROP STATISTICS observer.{TelemetryIndexes.SpanFingerprintStatistics}", conn);
            await drop.ExecuteNonQueryAsync();
        }

        using (var restarted = ObserverStore.For(_conn))
            await ObserverSchema.ApplyAsync(restarted, _conn);

        foreach (var name in names)
            Assert.True((await IndexAsync(name)).Valid, $"{name} was not put back valid");
        await using var check = new NpgsqlConnection(_conn);
        await check.OpenAsync();
        foreach (var name in TelemetryIndexes.StatisticsNames)
            Assert.NotNull(await StatisticsAsync(check, name));
    }

    /// <summary>The definition of the statistics object <paramref name="name"/> in the observer schema, or null.</summary>
    private static async Task<string?> StatisticsAsync(NpgsqlConnection conn, string name)
    {
        await using var cmd = new NpgsqlCommand(@"
SELECT pg_get_statisticsobjdef(s.oid) FROM pg_statistic_ext s JOIN pg_namespace n ON n.oid = s.stxnamespace
WHERE n.nspname = 'observer' AND s.stxname = @name", conn);
        cmd.Parameters.AddWithValue("name", name);
        return await cmd.ExecuteScalarAsync() as string;
    }

    [Fact]
    public async Task The_main_raw_reads_go_through_the_project_indexes_and_visit_about_the_rows_they_select()
    {
        var data = await SeedAsync();
        var reads = new MartenObservabilityStore(_store, _conn);
        var p = data.Projects[7];
        var (service, version) = (data.Services[p][1], data.Versions[p][0]);
        var session = Session(p, 1);
        var page = new LogKey(Window.StartUnixNano + (Window.EndUnixNano - Window.StartUnixNano) / 2, Guid.NewGuid());
        long Rows(Func<IngestedSpan, bool> span) => data.Spans.Count(s => s.ProjectId == p && span(s));
        var projectRows = Rows(_ => true);
        var windowRows = Rows(s => InWindow(s.StartUnixNano));
        var serviceRows = Rows(s => s.ServiceId == service);
        var versionRows = Rows(s => s.VersionId == version);
        var sessionRows = Rows(s => s.Attributes.GetValueOrDefault("tamp.session.id") == session);
        var errorRows = Rows(s => s.Fingerprint is not null);
        var windowErrorRows = Rows(s => s.Fingerprint is not null && InWindow(s.StartUnixNano));
        Bound[] Both(long max) => [new(SpanTable, max), new(LogTable, max)];
        string[] fingerprint = [TelemetryIndexes.SpanFingerprintIndex, TelemetryIndexes.LogFingerprintIndex];
        string[] sessions = [TelemetryIndexes.SpanSessionIndex, TelemetryIndexes.LogSessionIndex];

        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        var serviceIndex = await MartenIndexAsync(conn, SpanTable, "ServiceId");
        var versionIndex = await MartenIndexAsync(conn, SpanTable, "VersionId");

        // Each read, the most rows of each table it may visit, and the indexes it must go through. The trace reads are
        // served by Marten's TraceId index, which a trace id narrows to its own rows.
        var cases = new (string Read, Func<Task> Run, Bound[] Bounds, string[] Indexes)[]
        {
            ("log window", () => reads.GetLogsAsync(new LogQuery(p, Window, Limit: 20)), Both(40), [TelemetryIndexes.LogProjectTimeIndex]),
            ("log window, ascending", () => reads.GetLogsAsync(new LogQuery(p, Window, Limit: 20, Ascending: true)), Both(40),
                [TelemetryIndexes.LogProjectTimeIndex]),
            ("log window, paged", () => reads.GetLogsAsync(new LogQuery(p, Window, Limit: 20, Before: page)), Both(40),
                [TelemetryIndexes.LogProjectTimeIndex]),
            ("log window, by service", () => reads.GetLogsAsync(new LogQuery(p, Window, ServiceId: service, Limit: 20)), Both(projectRows), []),
            ("trace", () => reads.GetTraceAsync(p, Trace(p, 3)), Both(2), []),
            ("latest by trace", () => reads.GetLatestOccurrenceByTraceAsync(p, Trace(p, 2)), Both(2), []),
            ("latest by fingerprint", () => reads.GetLatestOccurrenceAsync(p, Fingerprint(p, 0)), Both(1), fingerprint),
            ("latest by rare fingerprint", () => reads.GetLatestOccurrenceAsync(p, RareFingerprint(p)), Both(1), fingerprint),
            ("latest exception", () => reads.GetLatestExceptionAsync(p, RareFingerprint(p)), Both(1), fingerprint),
            ("latest by session", () => reads.GetLatestOccurrenceBySessionAsync(p, RareSession(p)), Both(1), sessions),
            ("occurrences by session", () => reads.GetOccurrencesBySessionAsync(p, session), Both(sessionRows), sessions),
        };

        var failures = new List<string>();
        foreach (var (read, run, bounds, indexes) in cases)
        {
            _recorder.Clear();
            await run();
            Assert.True(!_recorder.Commands.IsEmpty, $"{read}: no command was recorded");
            foreach (var (sql, parameters) in _recorder.Commands)
                Check(read, await ExplainAsync(conn, sql, parameters), bounds, indexes, failures);
        }

        // The span reads that write their own SQL (TOBS-202): narrowed by service or release, through that index. The
        // unnarrowed operation issues read the window's error spans only, through the (project, fingerprint, start)
        // index, which the fingerprint statistics let the planner cost (TOBS-204).
        foreach (var (read, query, max, index) in new (string, SpanQuery, long, string)[]
                 {
                     ("span window", new SpanQuery(p, Window), windowRows, TelemetryIndexes.SpanProjectStartIndex),
                     ("span window, by service", new SpanQuery(p, Window, ServiceId: service), serviceRows, serviceIndex),
                     ("span window, by release", new SpanQuery(p, Window, VersionId: version), versionRows, versionIndex),
                 })
        {
            var unnarrowed = query.ServiceId is null && query.VersionId is null;
            foreach (var (name, (sql, bind), bound, through) in new[]
                     {
                         ("percentiles", MartenObservabilityStore.LatencyQuery(query), max, index),
                         ("operation issues", MartenObservabilityStore.OperationIssuesQuery(query),
                             unnarrowed ? windowErrorRows : max, unnarrowed ? TelemetryIndexes.SpanFingerprintIndex : index),
                     })
            {
                await using var cmd = new NpgsqlCommand(sql);
                bind(cmd);
                Check($"{name}, {read}", await ExplainAsync(conn, sql, cmd.Parameters), [new(SpanTable, bound)], [through], failures);
            }
        }

        // The issue environment reads that write their own SQL (TOBS-203), the project compared as uuid. The breakdown
        // reads the Issue's occurrences in the window, one range over the (project, fingerprint, time) index of the table
        // it reads. The fingerprint counts read the project's error occurrences in any environment over all time: compared
        // as text they matched no project index and walked every project's rows; as uuid they visit only this project's.
        // With the statistics on the fingerprint expression (TOBS-204) the planner knows "has a fingerprint" keeps the
        // errors only, so the counts go through the (project, fingerprint, time) index too and visit the project's error
        // occurrences; without them it costed that partial index like the whole-project ones and visited every row of
        // the project.
        var issueRows = data.Spans.Count(s => s.ProjectId == p && s.Fingerprint == Fingerprint(p, 0) && InWindow(s.StartUnixNano));
        foreach (var table in new[] { SpanTable, LogTable })
        {
            var (sql, bind) = MartenObservabilityStore.IssueEnvironmentCountsQuery(table, p, Fingerprint(p, 0), Window);
            await using (var cmd = new NpgsqlCommand(sql))
            {
                bind(cmd);
                Check($"issue environments, {table}", await ExplainAsync(conn, sql, cmd.Parameters), Both(issueRows), fingerprint, failures);
            }
            (sql, bind) = MartenObservabilityStore.EnvironmentFingerprintCountsQuery(table, p, [data.Environments[p][0]]);
            await using (var cmd = new NpgsqlCommand(sql))
            {
                bind(cmd);
                Check($"environment fingerprints, {table}", await ExplainAsync(conn, sql, cmd.Parameters), Both(errorRows), fingerprint, failures);
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n\n", failures));
    }

    [Fact]
    public async Task The_issue_environment_reads_select_what_they_name()
    {
        // TOBS-203: comparing the project and the environments as uuid rather than text selects the same occurrences: an
        // Issue's in the window per environment (an unattributed one as no environment), and a project's environments'
        // fingerprints, none for an Issue or an environment of another project.
        var data = await SeedAsync();
        var reads = new MartenObservabilityStore(_store, _conn);
        var p = data.Projects[11];
        var other = data.Projects[12];
        foreach (var fingerprint in new[] { Fingerprint(p, 0), Fingerprint(p, 2), RareFingerprint(p), Fingerprint(other, 0) })
            foreach (var window in new[] { Window, new TimeWindow(HistoryStart, Window.EndUnixNano) })
                Assert.Equal(IssueEnvironmentCounts(data, p, fingerprint, window), await reads.GetIssueEnvironmentCountsAsync(p, fingerprint, window));
        Assert.Contains(IssueEnvironmentCounts(data, p, Fingerprint(p, 2), Window), c => c.EnvironmentId is null);
        Assert.Equal(2, IssueEnvironmentCounts(data, p, Fingerprint(p, 0), Window).Count);
        foreach (var envs in EnvironmentScopes(data, p))
            Assert.Equal(EnvironmentFingerprintCounts(data, p, envs), await reads.GetEnvironmentFingerprintCountsAsync(p, envs));
        Assert.Equal(3, EnvironmentFingerprintCounts(data, p, data.Environments[p]).Count);
    }

    [Fact]
    public async Task The_percentiles_and_operation_issues_select_what_the_scope_names()
    {
        // TOBS-202: comparing the scope as uuid rather than text selects the same spans: the project's spans in the window,
        // in the service, environment and release asked for, and none for another project's.
        var data = await SeedAsync();
        var reads = new MartenObservabilityStore(_store, _conn);
        var p = data.Projects[11];
        foreach (var query in SpanScopes(data, p))
        {
            var selected = Select(data, query).ToList();
            Assert.Equal(Percentiles(selected), await reads.GetLatencyPercentilesAsync(query));
            Assert.Equal(OperationIssues(selected), await reads.GetOperationIssuesAsync(query));
        }
        Assert.NotEmpty(Select(data, SpanScopes(data, p).ElementAt(4)));
    }

    private async Task<Dataset> SeedAsync()
    {
        var data = Generate();
        await _store.BulkInsertAsync(data.Spans);
        await _store.BulkInsertAsync(data.Logs);
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        foreach (var table in new[] { SpanTable, LogTable })
        {
            await using var analyze = new NpgsqlCommand($"ANALYZE observer.{table}", conn);
            await analyze.ExecuteNonQueryAsync();
        }
        return data;
    }

    private async Task<(bool Valid, string Definition)> IndexAsync(string name)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"
SELECT i.indisvalid, pg_get_indexdef(i.indexrelid) FROM pg_index i
JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'observer' AND c.relname = @name", conn);
        cmd.Parameters.AddWithValue("name", name);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync(), $"{name} was not built");
        return (r.GetBoolean(0), r.GetString(1));
    }

    /// <summary>Records the SQL and parameters of every command the store's sessions run.</summary>
    private sealed class SqlRecorder : IMartenLogger, IMartenSessionLogger
    {
        public ConcurrentQueue<(string Sql, NpgsqlParameter[] Parameters)> Commands { get; } = new();

        public void Clear() => Commands.Clear();

        public IMartenSessionLogger StartSession(IQuerySession session) => this;

        public void SchemaChange(string sql) { }

        public void OnBeforeExecute(NpgsqlCommand command) =>
            Commands.Enqueue((command.CommandText, command.Parameters.Cast<NpgsqlParameter>().Select(p => p.Clone()).ToArray()));

        public void OnBeforeExecute(NpgsqlBatch batch)
        {
            foreach (var c in batch.BatchCommands)
                Commands.Enqueue((c.CommandText, c.Parameters.Cast<NpgsqlParameter>().Select(p => p.Clone()).ToArray()));
        }

        public void LogSuccess(NpgsqlCommand command) { }

        public void LogFailure(NpgsqlCommand command, Exception ex) { }

        public void LogSuccess(NpgsqlBatch batch) { }

        public void LogFailure(NpgsqlBatch batch, Exception ex) { }

        public void LogFailure(Exception ex, string message) { }

        public void RecordSavedChanges(IDocumentSession session, IChangeSet commit) { }
    }
}
