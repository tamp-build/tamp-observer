using System.Diagnostics.Metrics;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using Official = OpenTelemetry.Proto;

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

        // The NaN is newer than the 0.75, and is skipped rather than replacing it as the bucket's last value. A bucket
        // with no point is null, not 0 (TOBS-155).
        var ratio = await reads.GetMetricSeriesAsync(admitted.ProjectId, Ratio, admitted.Window, buckets: 4, admitted.ServiceId);
        Assert.Equal([0.75, null, null, null], ratio.Select(b => b.Value));

        // A gauge that only ever reported a non-finite value has nothing to chart: its buckets are empty, so null.
        foreach (var name in new[] { "rate.max", "rate.min" })
        {
            var series = await reads.GetMetricSeriesAsync(admitted.ProjectId, name, admitted.Window, buckets: 4);
            Assert.Equal([null, null, null, null], series.Select(b => b.Value));
        }

        var depth = await reads.GetMetricSeriesAsync(admitted.ProjectId, "queue.depth", admitted.Window, buckets: 4);
        Assert.Equal([42.5, null, null, null], depth.Select(b => b.Value));
    }

    /// <summary>A gauge reported for three attribute sets (0.25, 0.5 and 0.75) in one export, so all three tie.</summary>
    public const string Utilization = "pool.utilization";

    /// <summary>A counter added to under three attribute sets (3, 4 and 5) in one export, so all three tie.</summary>
    public const string Jobs = "jobs.done";

    /// <summary>A gauge reported for two attribute sets in one export, one NaN and one 8.</summary>
    public const string Partial = "disk.free";

    /// <summary>A gauge whose newer point carries FLAG_NO_RECORDED_VALUE (hand-built: the .NET SDK never sets it).</summary>
    public const string Connections = "conn.open";

    /// <summary>
    /// TOBS-155: seeds a project under <paramref name="projectKey"/> and admits two payloads through
    /// <paramref name="sink"/>. The first is exported by the real SDK and carries metrics reported for several
    /// attribute sets at one collection, which the SDK stamps with one timestamp, so their points tie on it: the
    /// <see cref="Utilization"/> gauge, the <see cref="Jobs"/> counter and the half-NaN <see cref="Partial"/> gauge.
    /// The second is built from the official OTLP types, because no SDK here sets FLAG_NO_RECORDED_VALUE: a
    /// <see cref="Connections"/> gauge reading 5, then a newer point flagged as holding no value (and a zero).
    /// </summary>
    public static async Task<Admitted> AdmitTiesAsync(IDocumentStore store, IEventSink sink, string projectKey)
    {
        await using (var s = store.LightweightSession())
        {
            s.Store(new Project { Key = projectKey, Name = projectKey, CreatedAtUtc = DateTimeOffset.UtcNow });
            await s.SaveChangesAsync();
        }

        var before = NowNanos();
        var tied = SdkOtlpExport.Metrics(SdkOtlpExport.Resource(projectKey, "api", "v1", "prod"), meter =>
        {
            meter.CreateObservableGauge(Utilization, () => new[]
            {
                new Measurement<double>(0.25, Tag("pool", "a")),
                new Measurement<double>(0.5, Tag("pool", "b")),
                new Measurement<double>(0.75, Tag("pool", "c")),
            });
            var jobs = meter.CreateCounter<long>(Jobs);
            jobs.Add(3, Tag("queue", "a"));
            jobs.Add(4, Tag("queue", "b"));
            jobs.Add(5, Tag("queue", "c"));
            meter.CreateObservableGauge(Partial, () => new[]
            {
                new Measurement<double>(double.NaN, Tag("disk", "a")),
                new Measurement<double>(8, Tag("disk", "b")),
            });
        });
        var flagged = FlaggedPayload(projectKey, NowNanos());

        var bucket = new LandedPayloadBucket(("metrics", tied), ("metrics", flagged));
        var stats = await new IngestEvaluator(store, bucket, sink, NullLogger<IngestEvaluator>.Instance).DrainAsync();
        Assert.Equal(new DrainStats(Admitted: 2, Quarantined: 0), stats);

        await using var q = store.QuerySession();
        var project = await q.Query<Project>().SingleAsync(p => p.Key == projectKey);
        var service = await q.Query<Service>().SingleAsync(x => x.ProjectId == project.Id);
        return new Admitted(project.Id, service.Id, new TimeWindow(before, NowNanos() + 60_000_000_000));
    }

    /// <summary>
    /// The reads every tier must return for <see cref="AdmitTiesAsync"/> (TOBS-155): points that share the newest
    /// timestamp are combined, never picked by row order (a sum adds them, a gauge averages them, a NaN beside a
    /// finite point is left out), the flagged point was never stored, and an empty bucket is null.
    /// </summary>
    public static async Task AssertTieReadsAsync(IObservabilityStore reads, Admitted admitted)
    {
        var latest = await reads.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window);
        Assert.Equal(
            [
                (Connections, 5.0, MetricKinds.Gauge, 1),
                (Partial, 8.0, MetricKinds.Gauge, 1),
                (Jobs, 12.0, MetricKinds.Sum, 3),
                (Utilization, 0.5, MetricKinds.Gauge, 3),
            ],
            latest.Select(m => (m.Name, m.Value, m.Kind, m.Points)));
        Assert.All(latest, m => Assert.Equal(admitted.ServiceId, m.ServiceId));

        foreach (var (name, value) in new[] { (Utilization, 0.5), (Jobs, 12.0), (Partial, 8.0), (Connections, 5.0) })
        {
            var series = await reads.GetMetricSeriesAsync(admitted.ProjectId, name, admitted.Window, buckets: 4);
            Assert.Equal([value, null, null, null], series.Select(b => b.Value));
        }
    }

    private static KeyValuePair<string, object?> Tag(string key, string value) => new(key, value);

    // The service resource SdkOtlpExport.Resource builds, as the official types carry it.
    private static byte[] FlaggedPayload(string projectKey, long at)
    {
        var resource = new Official.Resource.V1.Resource();
        foreach (var (key, value) in new[]
        {
            (ResourceKeys.ServiceName, "api"), (ResourceKeys.ServiceVersion, "v1"),
            (ResourceKeys.ServiceInstanceId, "instance-1"), (ResourceKeys.ProjectKey, projectKey),
            (ResourceKeys.DeploymentEnvironment, "prod"),
        })
            resource.Attributes.Add(new Official.Common.V1.KeyValue
            {
                Key = key, Value = new Official.Common.V1.AnyValue { StringValue = value },
            });
        var gauge = new Official.Metrics.V1.Gauge();
        gauge.DataPoints.Add(new Official.Metrics.V1.NumberDataPoint { TimeUnixNano = (ulong)at, AsDouble = 5 });
        gauge.DataPoints.Add(new Official.Metrics.V1.NumberDataPoint
        {
            TimeUnixNano = (ulong)(at + 1_000_000_000),
            AsDouble = 0,
            Flags = (uint)Official.Metrics.V1.DataPointFlags.NoRecordedValueMask,
        });
        var scope = new Official.Metrics.V1.ScopeMetrics { Scope = new Official.Common.V1.InstrumentationScope { Name = "hand.built" } };
        scope.Metrics.Add(new Official.Metrics.V1.Metric { Name = Connections, Gauge = gauge });
        var rm = new Official.Metrics.V1.ResourceMetrics { Resource = resource };
        rm.ScopeMetrics.Add(scope);
        return new Official.Metrics.V1.MetricsData { ResourceMetrics = { rm } }.ToByteArray();
    }

    private static long NowNanos() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000;
}
