using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// Drives the real evaluator over metrics exported by the real OpenTelemetry .NET SDK (TOBS-149), so each tier's metric
/// reads are checked against what the admit path actually stored rather than hand-written rows. Two exports land in
/// order: the first carries finite gauges and a sum, the second the non-finite values an SDK really sends (an
/// observable gauge with no defined value reports NaN), including a NaN newer than a finite point of the same gauge.
/// <see cref="AssertReadsAsync"/> is the one expectation every tier is held to, so the representation cannot drift.
/// </summary>
public static class SdkMetricIngest
{
    /// <summary>A gauge that is finite in the first export and NaN in the second.</summary>
    public const string Ratio = "cache.hit_ratio";

    /// <summary>What an admit produced: the project and service the points were stamped with, and a window holding them.</summary>
    public sealed record Admitted(Guid ProjectId, Guid ServiceId, TimeWindow Window);

    /// <summary>
    /// Seeds a project under <paramref name="projectKey"/>, exports the two metric payloads through the SDK, admits
    /// both through <paramref name="sink"/> and returns where they landed.
    /// </summary>
    public static async Task<Admitted> AdmitAsync(IDocumentStore store, IEventSink sink, string projectKey)
    {
        await using (var s = store.LightweightSession())
        {
            s.Store(new Project { Key = projectKey, Name = projectKey, CreatedAtUtc = DateTimeOffset.UtcNow });
            await s.SaveChangesAsync();
        }

        var before = NowNanos();
        var finite = SdkOtlpExport.Metrics(SdkOtlpExport.Resource(projectKey, "api", "v1", "prod"), meter =>
        {
            meter.CreateGauge<double>("queue.depth").Record(42.5);
            meter.CreateCounter<long>("requests").Add(7);
            meter.CreateObservableGauge(Ratio, () => 0.75);
        });
        var nonFinite = SdkOtlpExport.Metrics(SdkOtlpExport.Resource(projectKey, "api", "v1", "prod"), meter =>
        {
            meter.CreateObservableGauge(Ratio, () => double.NaN);
            meter.CreateObservableGauge("rate.max", () => double.PositiveInfinity);
            meter.CreateObservableGauge("rate.min", () => double.NegativeInfinity);
        });

        var bucket = new LandedPayloadBucket(("metrics", finite), ("metrics", nonFinite));
        var stats = await new IngestEvaluator(store, bucket, sink, NullLogger<IngestEvaluator>.Instance).DrainAsync();
        Assert.Equal(new DrainStats(Admitted: 2, Quarantined: 0), stats);

        await using var q = store.QuerySession();
        var project = await q.Query<Project>().SingleAsync(p => p.Key == projectKey);
        var service = await q.Query<Service>().SingleAsync(x => x.ProjectId == project.Id);
        return new Admitted(project.Id, service.Id, new TimeWindow(before, NowNanos() + 60_000_000_000));
    }

    /// <summary>
    /// The metric reads every tier must return for <see cref="AdmitAsync"/>: the latest read reports each gauge's
    /// newest point as sent, non-finite or not, and a series skips non-finite points instead of letting one become a
    /// bucket's value, so its values are always finite.
    /// </summary>
    public static async Task AssertReadsAsync(IObservabilityStore reads, Admitted admitted)
    {
        var latest = await reads.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window);
        Assert.Equal(
            [
                (Ratio, double.NaN),
                ("queue.depth", 42.5),
                ("rate.max", double.PositiveInfinity),
                ("rate.min", double.NegativeInfinity),
                ("requests", 7.0),
            ],
            latest.Select(m => (m.Name, m.Value)));
        Assert.All(latest, m => Assert.Equal(admitted.ServiceId, m.ServiceId));

        // The NaN is newer than the 0.75, and is skipped rather than replacing it as the bucket's last value.
        var ratio = await reads.GetMetricSeriesAsync(admitted.ProjectId, Ratio, admitted.Window, buckets: 4, admitted.ServiceId);
        Assert.Equal([0.75, 0, 0, 0], ratio.Select(b => b.Value));

        // A gauge that only ever reported a non-finite value has nothing to chart: its buckets read as empty ones do.
        foreach (var name in new[] { "rate.max", "rate.min" })
        {
            var series = await reads.GetMetricSeriesAsync(admitted.ProjectId, name, admitted.Window, buckets: 4);
            Assert.Equal([0.0, 0, 0, 0], series.Select(b => b.Value));
        }

        var depth = await reads.GetMetricSeriesAsync(admitted.ProjectId, "queue.depth", admitted.Window, buckets: 4);
        Assert.Equal([42.5, 0, 0, 0], depth.Select(b => b.Value));
    }

    private static long NowNanos() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000;
}
