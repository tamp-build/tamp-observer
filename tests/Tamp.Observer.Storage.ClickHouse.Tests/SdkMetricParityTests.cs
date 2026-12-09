using Marten;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-149 tier parity: metrics exported by the real OpenTelemetry .NET SDK, non-finite values included, admitted
/// through the real evaluator writing to the tiered sink a ClickHouse deployment runs (Postgres for entities and
/// metrics, ClickHouse for telemetry), read back from the ClickHouse store exactly as from the Postgres floor. The
/// other ClickHouse metric tests write rows directly, so this is the one that starts from SDK bytes.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class SdkMetricParityTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task Sdk_exported_metrics_read_the_same_on_Postgres_and_ClickHouse()
    {
        var tiered = new CompositeTieredEventSink(new MartenEventSink(_store), fx.Sink);
        var admitted = await SdkMetricIngest.AdmitAsync(_store, tiered, "tobs149-ch");
        var postgres = new MartenObservabilityStore(_store, _conn);
        var clickhouse = new ClickHouseObservabilityStore(fx.ConnectionString, postgres);

        await SdkMetricIngest.AssertCredentialGatedAsync(_store, admitted);
        await SdkMetricIngest.AssertReadsAsync(postgres, admitted);
        await SdkMetricIngest.AssertReadsAsync(clickhouse, admitted);

        Assert.Equal(
            await postgres.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window),
            await clickhouse.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window));
        Assert.Equal(
            await postgres.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Ratio, admitted.Window, 8),
            await clickhouse.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Ratio, admitted.Window, 8));
    }

    /// <summary>
    /// TOBS-155: tied attribute sets, a NaN beside a finite point and a FLAG_NO_RECORDED_VALUE point, admitted through
    /// the tiered sink. ClickHouse reads metrics through the Postgres store, so it must return exactly the combined
    /// readings the floor does.
    /// </summary>
    [Fact]
    public async Task Tied_and_flagged_metric_points_read_the_same_on_Postgres_and_ClickHouse()
    {
        var tiered = new CompositeTieredEventSink(new MartenEventSink(_store), fx.Sink);
        var admitted = await SdkMetricIngest.AdmitTiesAsync(_store, tiered, "tobs155-ch");
        var postgres = new MartenObservabilityStore(_store, _conn);
        var clickhouse = new ClickHouseObservabilityStore(fx.ConnectionString, postgres);

        await SdkMetricIngest.AssertTieReadsAsync(postgres, admitted);
        await SdkMetricIngest.AssertTieReadsAsync(clickhouse, admitted);

        Assert.Equal(
            await postgres.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window),
            await clickhouse.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window));
        Assert.Equal(
            await postgres.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Jobs, admitted.Window, 8),
            await clickhouse.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Jobs, admitted.Window, 8));
    }

    /// <summary>
    /// TOBS-158: instances and services reporting at different times, a quiet instance and a point with no value,
    /// admitted through the tiered sink. ClickHouse reads metrics through the Postgres store, so it must combine the
    /// instances exactly as the floor does.
    /// </summary>
    [Fact]
    public async Task Instances_reporting_at_different_times_read_the_same_on_Postgres_and_ClickHouse()
    {
        var tiered = new CompositeTieredEventSink(new MartenEventSink(_store), fx.Sink);
        var admitted = await SdkMetricIngest.AdmitInstancesAsync(_store, tiered, "tobs158-ch");
        var postgres = new MartenObservabilityStore(_store, _conn);
        var clickhouse = new ClickHouseObservabilityStore(fx.ConnectionString, postgres);

        await SdkMetricIngest.AssertInstanceReadsAsync(postgres, admitted);
        await SdkMetricIngest.AssertInstanceReadsAsync(clickhouse, admitted);

        Assert.Equal(
            await postgres.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window),
            await clickhouse.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window));
        Assert.Equal(
            await postgres.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Done, admitted.Window, 8),
            await clickhouse.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Done, admitted.Window, 8));
    }
}
