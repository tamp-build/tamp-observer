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
/// TOBS-203: narrowed by environment and version, compared as uuid as Marten compares a Guid member, the reads stay a
/// range over that index (no index is built over either member on the metric table) and select the same points.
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
    private readonly Guid _environment = Guid.NewGuid();
    private readonly Dictionary<(Guid Project, int Point), Guid> _versions = [];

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
            Id = Guid.NewGuid(), ProjectId = p, ServiceId = service, EnvironmentId = _environment,
            VersionId = _versions[(p, i)] = Guid.NewGuid(), Name = "load",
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
    public async Task The_reads_narrowed_by_environment_and_version_are_a_range_over_the_project_index()
    {
        var (p, version) = (_projects[7], _versions[(_projects[7], 42)]);
        foreach (var (sql, bind) in new[]
                 {
                     MartenObservabilityStore.LatestMetricQuery(p, Window, _environment, version),
                     MartenObservabilityStore.MetricSeriesQuery(p, "load", Window, buckets: 12, environmentId: _environment, versionId: version),
                 })
            Assert.Contains(TelemetryIndexes.MetricProjectTimeIndex, await ExplainAsync(sql, bind), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_reads_narrowed_by_environment_and_version_select_the_points_they_name()
    {
        // TOBS-203: compared as uuid rather than text, the narrowing selects the same points: the environment every point
        // is in, the one point of a release, and nothing for an environment or a release no point of the project has.
        var reads = new MartenObservabilityStore(_store, _conn);
        var p = _projects[3];
        Assert.Equal((double)(PointsPerProject - 1), Assert.Single(await reads.LatestMetricPointsAsync(p, Window, _environment)).Value);
        Assert.Equal(42.0, Assert.Single(await reads.LatestMetricPointsAsync(p, Window, versionId: _versions[(p, 42)])).Value);
        Assert.Equal(42.0, Assert.Single(await reads.LatestMetricPointsAsync(p, Window, _environment, _versions[(p, 42)])).Value);
        Assert.Empty(await reads.LatestMetricPointsAsync(p, Window, Guid.NewGuid()));
        Assert.Empty(await reads.LatestMetricPointsAsync(p, Window, versionId: _versions[(_projects[4], 42)]));
        var series = await reads.MetricSeriesPointsAsync(p, "load", Window, 10, environmentId: _environment, versionId: _versions[(p, 42)]);
        Assert.Equal(42.0, Assert.Single(series).Value);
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
