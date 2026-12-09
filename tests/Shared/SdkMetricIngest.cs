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

    /// <summary>A credential-bearing attribute the first export's <c>queue.depth</c> gauge carries (TOBS-169): every
    /// tier's sink must store it gated, never as sent. See <see cref="AssertCredentialGatedAsync"/>.</summary>
    public const string CredentialKey = "http.request.header.authorization";

    /// <summary>The value sent for <see cref="CredentialKey"/>, which must not appear in any stored document.</summary>
    public const string CredentialValue = "Bearer tobs169-metric-secret";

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
            meter.CreateGauge<double>("queue.depth").Record(42.5, new KeyValuePair<string, object?>(CredentialKey, CredentialValue));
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

    /// <summary>
    /// TOBS-169: what <see cref="AdmitAsync"/> stored for the <c>queue.depth</c> point. Metric points live in Postgres on
    /// every tier (the tiered sink keeps them there and DuckDB reads those documents), so the stored document is the one
    /// to check whichever sink admitted it: the credential attribute keeps its key with the "not captured" value, and
    /// the value sent appears nowhere in it.
    /// </summary>
    public static async Task AssertCredentialGatedAsync(IDocumentStore store, Admitted admitted)
    {
        await using var q = store.QuerySession();
        var point = await q.Query<IngestedMetric>().SingleAsync(m => m.ProjectId == admitted.ProjectId && m.Name == "queue.depth");
        Assert.Equal(AttributeRedaction.NotCaptured, point.Attributes[CredentialKey]);
        Assert.DoesNotContain(CredentialValue, await q.Json.FindByIdAsync<IngestedMetric>(point.Id));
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

    /// <summary>A counter two instances of <c>api</c> and one of <c>worker</c> each add to, at different times.</summary>
    public const string Done = "jobs.total";

    /// <summary>A gauge two instances of <c>api</c> report, at different times.</summary>
    public const string Memory = "mem.used";

    /// <summary>A gauge whose newer point sets no value at all, without FLAG_NO_RECORDED_VALUE (hand-built).</summary>
    public const string Idle = "conn.idle";

    /// <summary>What <see cref="AdmitInstancesAsync"/> produced: the project, its two services and a window holding
    /// every point, starting an hour before the fresh exports.</summary>
    public sealed record AdmittedInstances(Guid ProjectId, Guid ApiId, Guid WorkerId, TimeWindow Window);

    /// <summary>
    /// TOBS-158: seeds a project under <paramref name="projectKey"/> and admits four payloads through
    /// <paramref name="sink"/>, so a metric's latest point comes from several instances and services reporting at
    /// different times. Three are exported by the real SDK, one after another: <c>api</c> instance-1 (<see cref="Done"/>
    /// 10, <see cref="Memory"/> 100), <c>api</c> instance-2 (20 and 300) and <c>worker</c> instance-1 (<see cref="Done"/>
    /// 5). The fourth is built from the official OTLP types to place points in time: an <c>api</c> instance that went
    /// away twenty minutes before the others reported (<see cref="Done"/> 100, <see cref="Memory"/> 1000), and an
    /// <see cref="Idle"/> gauge reading 4 then, followed by a point at the fresh exports' time that sets no value.
    /// </summary>
    public static async Task<AdmittedInstances> AdmitInstancesAsync(IDocumentStore store, IEventSink sink, string projectKey)
    {
        await using (var s = store.LightweightSession())
        {
            s.Store(new Project { Key = projectKey, Name = projectKey, CreatedAtUtc = DateTimeOffset.UtcNow });
            await s.SaveChangesAsync();
        }

        var before = NowNanos();
        byte[] Export(string service, string instance, long done, double? memory) =>
            SdkOtlpExport.Metrics(SdkOtlpExport.Resource(projectKey, service, "v1", "prod", instance), meter =>
            {
                meter.CreateCounter<long>(Done).Add(done);
                if (memory is double m)
                    meter.CreateGauge<double>(Memory).Record(m);
            });
        var first = Export("api", "instance-1", 10, 100);
        var second = Export("api", "instance-2", 20, 300);
        var worker = Export("worker", "instance-1", 5, null);
        var gone = before - (long)TimeSpan.FromMinutes(20).TotalNanoseconds;
        var handBuilt = HandBuiltPayload(projectKey, "instance-gone",
            new Official.Metrics.V1.Metric { Name = Done, Sum = Sum(Point(gone, asInt: 100)) },
            new Official.Metrics.V1.Metric { Name = Memory, Gauge = Gauge(Point(gone, asDouble: 1000)) },
            new Official.Metrics.V1.Metric
            {
                Name = Idle,
                Gauge = Gauge(Point(gone, asDouble: 4), new Official.Metrics.V1.NumberDataPoint { TimeUnixNano = (ulong)NowNanos() }),
            });

        var bucket = new LandedPayloadBucket(("metrics", first), ("metrics", second), ("metrics", worker), ("metrics", handBuilt));
        var stats = await new IngestEvaluator(store, bucket, sink, NullLogger<IngestEvaluator>.Instance).DrainAsync();
        Assert.Equal(new DrainStats(Admitted: 4, Quarantined: 0), stats);

        await using var q = store.QuerySession();
        var project = await q.Query<Project>().SingleAsync(p => p.Key == projectKey);
        var services = await q.Query<Service>().Where(x => x.ProjectId == project.Id).ToListAsync();
        return new AdmittedInstances(
            project.Id,
            services.Single(x => x.ServiceName == "api").Id,
            services.Single(x => x.ServiceName == "worker").Id,
            new TimeWindow(before - (long)TimeSpan.FromHours(1).TotalNanoseconds, NowNanos() + 60_000_000_000));
    }

    /// <summary>
    /// The reads every tier must return for <see cref="AdmitInstancesAsync"/> (TOBS-158). The latest reading combines
    /// each live instance's latest point, not only the instance that reported last: <c>api</c>'s counter totals 10 + 20
    /// and its gauge averages 100 and 300. The instance that went quiet twenty minutes earlier is stale by then, so its
    /// 100 is left out, but it is the reading of the bucket it reported in. A series with no service filter combines
    /// the services the same way, rather than taking whichever reported last, and the point that set no value was
    /// never stored, so the gauge before it is still the latest.
    /// </summary>
    public static async Task AssertInstanceReadsAsync(IObservabilityStore reads, AdmittedInstances admitted)
    {
        var latest = (await reads.GetLatestMetricsAsync(admitted.ProjectId, admitted.Window))
            .ToDictionary(m => (m.Name, m.ServiceId), m => (m.Value, m.Kind, m.Points));
        Assert.Equal(4, latest.Count);
        Assert.Equal((30.0, MetricKinds.Sum, 2), latest[(Done, admitted.ApiId)]);
        Assert.Equal((5.0, MetricKinds.Sum, 1), latest[(Done, admitted.WorkerId)]);
        Assert.Equal((200.0, MetricKinds.Gauge, 2), latest[(Memory, admitted.ApiId)]);
        Assert.Equal((4.0, MetricKinds.Gauge, 1), latest[(Idle, admitted.ApiId)]);

        // Four buckets of about fifteen minutes: the quiet instance's points land in the third, the fresh ones in the last.
        async Task<double?[]> Series(string name, Guid? service) =>
            (await reads.GetMetricSeriesAsync(admitted.ProjectId, name, admitted.Window, buckets: 4, service))
                .Select(b => b.Value).ToArray();
        Assert.Equal([null, null, 100.0, 30.0], await Series(Done, admitted.ApiId));
        Assert.Equal([null, null, null, 5.0], await Series(Done, admitted.WorkerId));
        Assert.Equal([null, null, 100.0, 35.0], await Series(Done, null));
        Assert.Equal([null, null, 1000.0, 200.0], await Series(Memory, null));
        Assert.Equal([null, null, 4.0, null], await Series(Idle, admitted.ApiId));
    }

    private static KeyValuePair<string, object?> Tag(string key, string value) => new(key, value);

    private static Official.Metrics.V1.NumberDataPoint Point(long at, double? asDouble = null, long? asInt = null)
    {
        var dp = new Official.Metrics.V1.NumberDataPoint { TimeUnixNano = (ulong)at };
        if (asInt is long i) dp.AsInt = i; else dp.AsDouble = asDouble ?? 0;
        return dp;
    }

    private static Official.Metrics.V1.Gauge Gauge(params Official.Metrics.V1.NumberDataPoint[] points)
    {
        var gauge = new Official.Metrics.V1.Gauge();
        gauge.DataPoints.AddRange(points);
        return gauge;
    }

    private static Official.Metrics.V1.Sum Sum(params Official.Metrics.V1.NumberDataPoint[] points)
    {
        var sum = new Official.Metrics.V1.Sum
        {
            AggregationTemporality = Official.Metrics.V1.AggregationTemporality.Cumulative, IsMonotonic = true,
        };
        sum.DataPoints.AddRange(points);
        return sum;
    }

    // The service resource SdkOtlpExport.Resource builds for api, as the official types carry it, with the metrics given.
    private static byte[] HandBuiltPayload(string projectKey, string instance, params Official.Metrics.V1.Metric[] metrics)
    {
        var resource = new Official.Resource.V1.Resource();
        foreach (var (key, value) in new[]
        {
            (ResourceKeys.ServiceName, "api"), (ResourceKeys.ServiceVersion, "v1"),
            (ResourceKeys.ServiceInstanceId, instance), (ResourceKeys.ProjectKey, projectKey),
            (ResourceKeys.DeploymentEnvironment, "prod"),
        })
            resource.Attributes.Add(new Official.Common.V1.KeyValue
            {
                Key = key, Value = new Official.Common.V1.AnyValue { StringValue = value },
            });
        var scope = new Official.Metrics.V1.ScopeMetrics { Scope = new Official.Common.V1.InstrumentationScope { Name = "hand.built" } };
        scope.Metrics.AddRange(metrics);
        var rm = new Official.Metrics.V1.ResourceMetrics { Resource = resource };
        rm.ScopeMetrics.Add(scope);
        return new Official.Metrics.V1.MetricsData { ResourceMetrics = { rm } }.ToByteArray();
    }

    private static byte[] FlaggedPayload(string projectKey, long at)
    {
        var gauge = new Official.Metrics.V1.Gauge();
        gauge.DataPoints.Add(new Official.Metrics.V1.NumberDataPoint { TimeUnixNano = (ulong)at, AsDouble = 5 });
        gauge.DataPoints.Add(new Official.Metrics.V1.NumberDataPoint
        {
            TimeUnixNano = (ulong)(at + 1_000_000_000),
            AsDouble = 0,
            Flags = (uint)Official.Metrics.V1.DataPointFlags.NoRecordedValueMask,
        });
        return HandBuiltPayload(projectKey, "instance-1", new Official.Metrics.V1.Metric { Name = Connections, Gauge = gauge });
    }

    private static long NowNanos() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000;
}
