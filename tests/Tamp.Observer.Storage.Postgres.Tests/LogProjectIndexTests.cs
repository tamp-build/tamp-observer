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
/// </summary>
[Trait("Category", "Integration")]
public sealed class LogProjectIndexTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const int BusyProjects = 30;
    private const int RowsPerBusyProject = 100;
    private const int QuietRows = 5;
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private IDocumentStore _store = null!;
    private string _conn = null!;
    private readonly Guid _quiet = Guid.NewGuid();
    private List<IngestedLog> _quietRows = [];

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        await ObserverSchema.ApplyAsync(_store, _conn);

        // The quiet project logged a few rows early; the busy ones received thousands since. A poll for the quiet project
        // from before its rows, walked along the shared ReceivedAt index, passes every busy row received after them.
        var (service, version) = (Guid.NewGuid(), Guid.NewGuid());
        _quietRows = Enumerable.Range(0, QuietRows).Select(i => Log(_quiet, service, version, Start.AddSeconds(i), $"quiet {i}")).ToList();
        var busy = Enumerable.Range(0, BusyProjects).Select(_ => Guid.NewGuid()).ToArray();
        var rows = new List<IngestedLog>(_quietRows);
        for (var i = 0; i < RowsPerBusyProject; i++)
            foreach (var project in busy)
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_tail_poll_is_a_limited_walk_over_the_project_index(bool narrowed)
    {
        await using var session = _store.QuerySession();
        var query = narrowed
            ? new LogTailQuery(_quiet, LogReceipt.StartingAt(Start.AddMinutes(-1)), MinSeverityNumber: 9, Limit: 50, Search: "x")
            : new LogTailQuery(_quiet, LogReceipt.StartingAt(Start.AddMinutes(-1)), Limit: 50);
        var command = MartenObservabilityStore.TailQuery(session, query).ToCommand();

        var lines = await ExplainAsync(command.CommandText, command.Parameters);

        Assert.Contains(TelemetryIndexes.LogProjectReceivedIndex, string.Join("\n", lines), StringComparison.Ordinal);
        Assert.StartsWith("Limit", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_quiet_project_tail_still_serves_its_own_rows_in_received_order()
    {
        var reads = new MartenObservabilityStore(_store, _conn);
        var page = await reads.TailLogsAsync(new LogTailQuery(_quiet, LogReceipt.StartingAt(Start.AddMinutes(-1)), Limit: 50));
        Assert.Equal(_quietRows.Select(l => l.Id), page.Logs.Select(l => l.Id));
    }

    private static IngestedLog Log(Guid project, Guid service, Guid version, DateTimeOffset received, string body) => new()
    {
        Id = Guid.NewGuid(), ProjectId = project, ServiceId = service, VersionId = version,
        TimeUnixNano = received.ToUnixTimeMilliseconds() * 1_000_000, SeverityNumber = 9, SeverityText = "INFO",
        Body = body, Attributes = [], InstanceId = "host-1", ReceiptId = "r-index", ReceivedAt = received,
    };

    // The plan Postgres picks with sequential scans ruled out: of the indexes the predicate can use (the shared ReceivedAt
    // one among them), the planner takes the one its statistics say is cheapest, so the project index appearing means it
    // serves the poll.
    private async Task<List<string>> ExplainAsync(string sql, NpgsqlParameterCollection parameters)
    {
        await using var conn = new NpgsqlConnection(_conn);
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
        return lines;
    }
}
