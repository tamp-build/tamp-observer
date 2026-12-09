using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-167: both metric reads (latest and series) select one project's points in a time window, so the startup schema
/// apply builds a (project, time) index over the exact expressions their SQL uses, and the plan for one project's read
/// is a range over it rather than a walk over every project's points in the window.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MetricProjectIndexTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const int Projects = 40;
    private const int PointsPerProject = 100;
    private static readonly TimeWindow Window = new(1_000_000_000_000, 2_000_000_000_000);

    private IDocumentStore _store = null!;
    private string _conn = null!;
    private Guid[] _projects = [];

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        await ObserverSchema.ApplyAsync(_store, _conn);

        // Many projects, every point inside the window and under one name: the time and name indexes narrow nothing,
        // the project narrows to one in forty.
        _projects = Enumerable.Range(0, Projects).Select(_ => Guid.NewGuid()).ToArray();
        var service = Guid.NewGuid();
        var step = (Window.EndUnixNano - Window.StartUnixNano) / PointsPerProject;
        var points = _projects.SelectMany(p => Enumerable.Range(0, PointsPerProject).Select(i => new IngestedMetric
        {
            Id = Guid.NewGuid(), ProjectId = p, ServiceId = service, VersionId = Guid.NewGuid(), Name = "load",
            Value = i, TimeUnixNano = Window.StartUnixNano + i * step, ReceiptId = "r-index",
        })).ToList();
        await _store.BulkInsertAsync(points);
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var analyze = new NpgsqlCommand($"ANALYZE observer.{TelemetryIndexes.MetricTable}", conn);
        await analyze.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task The_schema_apply_builds_a_valid_project_and_time_index_on_the_metric_table()
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"
SELECT i.indisvalid, pg_get_indexdef(i.indexrelid) FROM pg_index i
JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'observer' AND c.relname = @name", conn);
        cmd.Parameters.AddWithValue("name", TelemetryIndexes.MetricProjectTimeIndex);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync(), "the index was not built");
        Assert.True(r.GetBoolean(0), "the index is invalid");
        var def = r.GetString(1);
        Assert.Contains("'ProjectId'", def, StringComparison.Ordinal);
        Assert.Contains("'TimeUnixNano'", def, StringComparison.Ordinal);
        Assert.True(def.IndexOf("'ProjectId'", StringComparison.Ordinal) < def.IndexOf("'TimeUnixNano'", StringComparison.Ordinal),
            $"the index must lead with the project: {def}");
    }

    [Fact]
    public async Task The_latest_metrics_read_is_a_range_over_the_project_index()
    {
        var (sql, bind) = MartenObservabilityStore.LatestMetricQuery(_projects[7], Window);
        Assert.Contains(TelemetryIndexes.MetricProjectTimeIndex, await ExplainAsync(sql, bind), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_metric_series_read_is_a_range_over_the_project_index()
    {
        var (sql, bind) = MartenObservabilityStore.MetricSeriesQuery(_projects[7], "load", Window, buckets: 12);
        Assert.Contains(TelemetryIndexes.MetricProjectTimeIndex, await ExplainAsync(sql, bind), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_reads_still_return_only_the_project_asked_for()
    {
        var reads = new MartenObservabilityStore(_store, _conn);
        var points = await reads.LatestMetricPointsAsync(_projects[3], Window);
        var latest = Assert.Single(points);
        Assert.Equal((double)(PointsPerProject - 1), latest.Value);
    }

    // The plan Postgres picks with sequential scans ruled out: of the indexes the predicate can use, the planner takes the
    // one its statistics say narrows most, so the project index appearing means it serves the read.
    private async Task<string> ExplainAsync(string sql, Action<NpgsqlCommand> bind)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", conn))
            await off.ExecuteNonQueryAsync();
        await using var explain = new NpgsqlCommand("EXPLAIN " + sql, conn);
        bind(explain);
        var lines = new List<string>();
        await using var reader = await explain.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            lines.Add(reader.GetString(0));
        return string.Join("\n", lines);
    }
}
