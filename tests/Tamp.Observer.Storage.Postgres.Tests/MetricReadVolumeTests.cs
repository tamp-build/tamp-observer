using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-163: the floor's metric reads select each series' newest points in Postgres (per bucket for a series read)
/// instead of loading every point in the window and the staleness lookback, so a high-volume metric hands .NET rows
/// bounded by series times buckets. The rows are exactly the reference selection, and the readings are the ones the
/// reducer gives over every point.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MetricReadVolumeTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private IDocumentStore _store = null!;
    private MartenObservabilityStore _reads = null!;
    private string _conn = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        _reads = new MartenObservabilityStore(_store, _conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task A_high_volume_metric_reads_one_row_per_series_and_bucket()
    {
        var project = Guid.NewGuid();
        var volume = MetricReadVolume.Generate(project);
        await _store.BulkInsertAsync(volume.Points.ToList());

        await MetricReadVolume.AssertBoundedAndExactAsync(_reads, project, volume,
            window => _reads.LatestMetricPointsAsync(project, window),
            (name, window, buckets, service) => _reads.MetricSeriesPointsAsync(project, name, window, buckets, service));
        Assert.Empty(await _reads.GetLatestMetricsAsync(Guid.NewGuid(), MetricReadVolume.Window));
    }

    [Fact]
    public async Task Metric_reads_before_any_metric_was_stored_are_empty()
    {
        // No metric table yet: Marten creates it on the first write.
        var window = new TimeWindow(0, 1000);
        Assert.Empty(await _reads.GetLatestMetricsAsync(Guid.NewGuid(), window));
        Assert.Equal([new MetricBucket(0, null), new MetricBucket(500, null)],
            await _reads.GetMetricSeriesAsync(Guid.NewGuid(), "queue.depth", window, buckets: 2));
    }
}
