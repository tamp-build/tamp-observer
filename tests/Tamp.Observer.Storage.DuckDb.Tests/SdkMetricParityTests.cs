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

        await SdkMetricIngest.AssertReadsAsync(postgres, admitted);
        await SdkMetricIngest.AssertReadsAsync(db.Reads, admitted);

        Assert.Equal(
            await postgres.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window),
            await db.Reads.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window));
        Assert.Equal(
            await postgres.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Ratio, admitted.Window, 8),
            await db.Reads.GetMetricSeriesAsync(admitted.ProjectId, SdkMetricIngest.Ratio, admitted.Window, 8));
    }
}
