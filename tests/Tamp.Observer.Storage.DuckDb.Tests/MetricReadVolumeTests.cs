using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-163: the DuckDB tier's metric reads select each series' newest points in DuckDB (per bucket for a series
/// read) over the Postgres-written rows, so a high-volume metric hands .NET rows bounded by series times buckets. The
/// rows are exactly the reference selection, and the readings are the reducer's over every point and the floor's.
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
    }
}
