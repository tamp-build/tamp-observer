using Tamp.Observer.Tests.Shared;
using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-163: the DuckDB tier's metric reads select each series' newest points (per bucket for a series read), so a
/// high-volume metric hands .NET rows bounded by series times buckets. The rows are exactly the reference selection,
/// and the readings are the reducer's over every point and the floor's. TOBS-187: the selection runs inside Postgres
/// (postgres_query), over the floor's (project, time) index, so a read copies only the selected rows into DuckDB rather
/// than the whole metric table.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MetricReadVolumeTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    [Fact]
    public async Task A_high_volume_metric_reads_one_row_per_series_and_bucket_on_DuckDB_as_on_Postgres()
    {
        var project = Guid.NewGuid();
        var volume = MetricReadVolume.Generate(project);
        await db.Store.BulkInsertAsync(volume.Points.ToList());

        await MetricReadVolume.AssertBoundedAndExactAsync(db.Reads, project, volume,
            window => db.Reads.LatestMetricPointsAsync(project, window),
            (name, window, buckets, service) => db.Reads.MetricSeriesPointsAsync(project, name, window, buckets, service));

        var postgres = new MartenObservabilityStore(db.Store, db.ConnectionString);
        Assert.Equal(
            await postgres.GetLatestMetricsAsync(project, MetricReadVolume.Window),
            await db.Reads.GetLatestMetricsAsync(project, MetricReadVolume.Window));
        foreach (var name in new[] { MetricReadVolume.Load, MetricReadVolume.Requests })
            Assert.Equal(
                await postgres.GetMetricSeriesAsync(project, name, MetricReadVolume.Window, MetricReadVolume.Buckets),
                await db.Reads.GetMetricSeriesAsync(project, name, MetricReadVolume.Window, MetricReadVolume.Buckets));
        Assert.Empty(await db.Reads.GetLatestMetricsAsync(Guid.NewGuid(), MetricReadVolume.Window));
    }

    [Fact]
    public async Task Metric_reads_pushed_to_Postgres_are_a_range_over_the_project_index()
    {
        // Many projects, every point inside the window under one name and service: the name, service and time indexes
        // narrow nothing, the project narrows to one in forty.
        var window = new TimeWindow(1_000_000_000_000, 2_000_000_000_000);
        var projects = Enumerable.Range(0, 40).Select(_ => Guid.NewGuid()).ToArray();
        var service = Guid.NewGuid();
        var step = (window.EndUnixNano - window.StartUnixNano) / 100;
        await db.Store.BulkInsertAsync(projects.SelectMany(p => Enumerable.Range(0, 100).Select(i => new IngestedMetric
        {
            Id = Guid.NewGuid(), ProjectId = p, ServiceId = service, VersionId = Guid.NewGuid(), Name = "index.load",
            Value = i, TimeUnixNano = window.StartUnixNano + i * step, ReceiptId = "r-index",
        })).ToList());
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using (var analyze = new NpgsqlCommand($"ANALYZE observer.{TelemetryIndexes.MetricTable}", conn))
            await analyze.ExecuteNonQueryAsync();
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", conn))
            await off.ExecuteNonQueryAsync();

        // Every filter set, and none, so the plan is the one each shape of read gets.
        var (env, ver) = (Guid.NewGuid(), Guid.NewGuid());
        foreach (var sql in new[]
                 {
                     db.Reads.LatestMetricRemoteSql(projects[7], window),
                     db.Reads.LatestMetricRemoteSql(projects[7], window, env, ver),
                     db.Reads.MetricSeriesRemoteSql(projects[7], "index.load", window, 12),
                     db.Reads.MetricSeriesRemoteSql(projects[7], "index.load", window, 12, service, env, ver),
                 })
        {
            await using var explain = new NpgsqlCommand("EXPLAIN " + sql, conn);
            var lines = new List<string>();
            await using (var reader = await explain.ExecuteReaderAsync())
                while (await reader.ReadAsync())
                    lines.Add(reader.GetString(0));
            Assert.Contains(TelemetryIndexes.MetricProjectTimeIndex, string.Join("\n", lines), StringComparison.Ordinal);
        }

        // And the read returns the project asked for only: its newest point.
        Assert.Equal(99.0, Assert.Single(await db.Reads.LatestMetricPointsAsync(projects[3], window)).Value);
    }

    [Fact]
    public async Task Metric_names_written_into_the_remote_query_are_literal_and_match_the_Postgres_floor()
    {
        // postgres_query takes no parameters, so a series read writes its metric name into the text. Quotes, backslashes,
        // LIKE wildcards and non-ASCII must reach Postgres as plain characters, as the floor binds them: each name reads
        // its own points only, never a look-alike's.
        var project = Guid.NewGuid();
        var (service, other) = (Guid.NewGuid(), Guid.NewGuid());
        string[] names = ["it's", "it''s", "back\\slash", "100%", "1000", "under_score", "underXscore", "caf\u00e9", "a'); DROP TABLE x; --"];
        var window = new TimeWindow(10_000, 20_000);
        var points = names.SelectMany((n, i) => new[]
        {
            DuckDbPostgresFixture.Metric(project, service, n, i + 1, 12_000),
            DuckDbPostgresFixture.Metric(project, service, n, i + 10, 16_000),
            DuckDbPostgresFixture.Metric(project, other, n, i + 100, 17_000, attribute: "b"),
        }).ToList();
        await db.Store.BulkInsertAsync(points);
        var floor = new MartenObservabilityStore(db.Store, db.ConnectionString);

        Assert.Equal(await floor.GetLatestMetricsAsync(project, window), await db.Reads.GetLatestMetricsAsync(project, window));
        foreach (var (name, i) in names.Select((n, i) => (n, i)))
            foreach (var svc in new Guid?[] { null, service })
            {
                var expected = await floor.GetMetricSeriesAsync(project, name, window, 4, svc);
                var actual = await db.Reads.GetMetricSeriesAsync(project, name, window, 4, svc);
                Assert.True(expected.SequenceEqual(actual), $"[{name}] service {svc}: floor {string.Join(",", expected)}, duckdb {string.Join(",", actual)}");
                // The name's own points and no other's: the bucket holding the newest points reads them, and for one
                // service, its one series' value there.
                Assert.NotNull(actual[2].Value);
                if (svc is not null)
                    Assert.Equal(i + 10, actual[2].Value);
            }
    }
}
