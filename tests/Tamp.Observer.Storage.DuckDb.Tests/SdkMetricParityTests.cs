using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-149 tier parity: metrics exported by the real OpenTelemetry .NET SDK and admitted through the real evaluator,
/// non-finite values included, read back from the DuckDB tier (over the Postgres-written rows) exactly as from the
/// Postgres floor. The other DuckDB metric tests write rows directly, so this is the one that starts from SDK bytes.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SdkMetricParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    [Fact]
    public async Task Sdk_exported_metrics_read_the_same_on_Postgres_and_DuckDB()
    {
        var admitted = await SdkMetricIngest.AdmitAsync(
            db.Store, new MartenEventSink(db.Store), "tobs149-duck-" + Guid.NewGuid().ToString("N")[..8]);
        var postgres = new MartenObservabilityStore(db.Store, db.ConnectionString);

        await SdkMetricIngest.AssertCredentialGatedAsync(db.Store, admitted);
        await SdkMetricIngest.AssertReadsAsync(postgres, admitted);
        await SdkMetricIngest.AssertReadsAsync(db.Reads, admitted);

        Assert.Equal(
            await postgres.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window),
            await db.Reads.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window));
        Assert.Equal(
            await postgres.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Ratio, admitted.Window, 8),
            await db.Reads.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Ratio, admitted.Window, 8));
    }

    /// <summary>
    /// TOBS-155: SDK-exported metrics reported for several attribute sets at one collection tie on its timestamp, and
    /// the two tiers used to pick whichever row their scan returned last. Both now combine the tie (a sum adds, a
    /// gauge averages) through the one shared reduction, a point flagged FLAG_NO_RECORDED_VALUE was never stored, and
    /// an empty bucket is null on both.
    /// </summary>
    [Fact]
    public async Task Tied_and_flagged_metric_points_read_the_same_on_Postgres_and_DuckDB()
    {
        var admitted = await SdkMetricIngest.AdmitTiesAsync(
            db.Store, new MartenEventSink(db.Store), "tobs155-duck-" + Guid.NewGuid().ToString("N")[..8]);
        var postgres = new MartenObservabilityStore(db.Store, db.ConnectionString);

        await SdkMetricIngest.AssertTieReadsAsync(postgres, admitted);
        await SdkMetricIngest.AssertTieReadsAsync(db.Reads, admitted);

        Assert.Equal(
            await postgres.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window),
            await db.Reads.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window));
        foreach (var name in new[] { SdkMetricIngest.Utilization, SdkMetricIngest.Jobs, SdkMetricIngest.Partial })
            Assert.Equal(
                await postgres.GetMetricSeriesAsync(admitted.ProjectId, name, admitted.Window, 8),
                await db.Reads.GetMetricSeriesAsync(admitted.ProjectId, name, admitted.Window, 8));
    }

    /// <summary>
    /// TOBS-158: instances and services that report a metric at different times all count in its latest reading and
    /// in each bucket, an instance that went quiet drops out after the staleness interval, and a point that set no
    /// value was never stored. DuckDB builds each row's series from the same document fields the floor reads.
    /// </summary>
    [Fact]
    public async Task Instances_reporting_at_different_times_read_the_same_on_Postgres_and_DuckDB()
    {
        var admitted = await SdkMetricIngest.AdmitInstancesAsync(
            db.Store, new MartenEventSink(db.Store), "tobs158-duck-" + Guid.NewGuid().ToString("N")[..8]);
        var postgres = new MartenObservabilityStore(db.Store, db.ConnectionString);

        await SdkMetricIngest.AssertInstanceReadsAsync(postgres, admitted);
        await SdkMetricIngest.AssertInstanceReadsAsync(db.Reads, admitted);

        Assert.Equal(
            await postgres.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window),
            await db.Reads.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window));
        foreach (var name in new[] { SdkMetricIngest.Done, SdkMetricIngest.Memory })
            Assert.Equal(
                await postgres.GetMetricSeriesAsync(admitted.ProjectId, name, admitted.Window, 8),
                await db.Reads.GetMetricSeriesAsync(admitted.ProjectId, name, admitted.Window, 8));
    }
}
