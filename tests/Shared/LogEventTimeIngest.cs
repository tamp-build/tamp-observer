using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Metrics.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// TOBS-LOGTIME: telemetry that does not carry its own time, admitted through the real evaluator so every tier is held
/// to what the admit path actually stored. A log read from a file or a stream often sets only
/// <c>observed_time_unix_nano</c>, which the evaluator's trimmed schema used to drop, so the record was stored at Unix
/// time 0: the rollup charted it at its received time while every log read filters on the stored time, and a chart
/// bucket counting N error logs drilled into none. Per OTLP the record's time is its observed time then, and a record
/// with neither (or a span or metric point sent without its required time) is stored at its received time, where the
/// rollup charts it. <see cref="AssertFindableAsync"/> is the one expectation every tier is held to: whatever a chart
/// bucket counts, a read over that bucket's window returns.
/// Payloads are built with the official OTLP types (TOBS-138), never the evaluator's own trimmed schema.
/// </summary>
public static class LogEventTimeIngest
{
    /// <summary>The body of the error log that carries only its observed time.</summary>
    public const string ObservedOnly = "observed only: payment declined";

    /// <summary>The body of the error log that carries neither time.</summary>
    public const string NoTime = "no time: inventory unavailable";

    /// <summary>The body of the error log that carries its own time, and an observed time that must not win over it.</summary>
    public const string Timed = "timed: card expired";

    /// <summary>The span sent without a start time.</summary>
    public const string Untimed = "GET /untimed";

    /// <summary>The gauge whose one point is sent without a time.</summary>
    public const string Gauge = "untimed.depth";

    private const long Sec = 1_000_000_000L;
    private const long Bucket = RollupGrid.BucketNanos;

    /// <summary>What an admit produced: the project, a window on the rollup grid holding every event (one chart bucket
    /// per rollup bucket), the times the timed logs carried, and the span of received times the admit could have
    /// stamped.</summary>
    public sealed record Admitted(
        Guid ProjectId, TimeWindow Window, long ObservedNano, long TimedNano, long ReceivedFrom, long ReceivedTo)
    {
        /// <summary>Chart buckets in <see cref="Window"/>: one per rollup bucket.</summary>
        public int Buckets => (int)((Window.EndUnixNano - Window.StartUnixNano) / Bucket);
    }

    /// <summary>
    /// Seeds a project under <paramref name="projectKey"/> and admits three payloads through <paramref name="sink"/>:
    /// three error logs (one with only an observed time five minutes back, one with neither time, one with both times,
    /// its own three minutes back), a span with no start time and a gauge point with no time.
    /// </summary>
    public static async Task<Admitted> AdmitAsync(IDocumentStore store, IEventSink sink, string projectKey)
    {
        await using (var s = store.LightweightSession())
        {
            s.Store(new Project { Key = projectKey, Name = projectKey, CreatedAtUtc = DateTimeOffset.UtcNow });
            await s.SaveChangesAsync();
        }

        var now = NowNanos();
        var grid = now - now % Bucket;
        // Inside the clock-skew tolerance, so each charts at its own time, minutes away from the received time.
        var observed = grid - 5 * Bucket + 7 * Sec;
        var timed = grid - 3 * Bucket + 11 * Sec;

        var logs = new ScopeLogs
        {
            LogRecords =
            {
                Log(ObservedOnly, time: 0, observed: observed),
                Log(NoTime, time: 0, observed: 0),
                Log(Timed, time: timed, observed: grid - 1 * Bucket),
            },
        };
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            SpanId = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()[..8]),
            Name = Untimed,
            Kind = Span.Types.SpanKind.Server,
            // Not an error, so the Issue chart below counts only the error logs.
            Status = new Status { Code = Status.Types.StatusCode.Ok },
        };
        var gauge = new OpenTelemetry.Proto.Metrics.V1.Gauge { DataPoints = { new NumberDataPoint { AsDouble = 9 } } };

        var before = NowNanos();
        var bucket = new LandedPayloadBucket(
            ("logs", new LogsData { ResourceLogs = { new ResourceLogs { Resource = ResourceOf(projectKey), ScopeLogs = { logs } } } }.ToByteArray()),
            ("traces", new TracesData
            {
                ResourceSpans = { new ResourceSpans { Resource = ResourceOf(projectKey), ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
            }.ToByteArray()),
            ("metrics", new MetricsData
            {
                ResourceMetrics =
                {
                    new ResourceMetrics
                    {
                        Resource = ResourceOf(projectKey),
                        ScopeMetrics = { new ScopeMetrics { Metrics = { new Metric { Name = Gauge, Gauge = gauge } } } },
                    },
                },
            }.ToByteArray()));
        var stats = await new IngestEvaluator(store, bucket, sink, NullLogger<IngestEvaluator>.Instance).DrainAsync();
        Assert.Equal(new DrainStats(Admitted: 3, Quarantined: 0), stats);
        var after = NowNanos();

        await using var q = store.QuerySession();
        var project = await q.Query<Project>().SingleAsync(p => p.Key == projectKey);
        // Ten buckets back covers the observed-only log; two ahead covers an admit that crossed a minute.
        return new Admitted(project.Id, new TimeWindow(grid - 10 * Bucket, grid + 2 * Bucket), observed, timed, before, after);
    }

    /// <summary>
    /// The reads every tier must return for <see cref="AdmitAsync"/>: each log is stored at its event time (the
    /// observed time when it has no time, the received time when it has neither), and every chart bucket that counts
    /// an error log, span or point is matched by a read over that bucket's window returning it.
    /// </summary>
    public static async Task AssertFindableAsync(IObservabilityStore reads, Admitted admitted)
    {
        var all = (await reads.GetLogsAsync(new LogQuery(admitted.ProjectId, admitted.Window, MinSeverityNumber: 17)))
            .ToDictionary(l => l.Body!, l => l.TimeUnixNano);
        Assert.Equal(3, all.Count);
        Assert.Equal(admitted.ObservedNano, all[ObservedOnly]);
        Assert.Equal(admitted.TimedNano, all[Timed]);
        Assert.InRange(all[NoTime], admitted.ReceivedFrom, admitted.ReceivedTo);

        // The error-log chart: each Issue's occurrences per bucket. Every bucket's count is exactly what a log search
        // over that bucket finds, and the three logs land in three different buckets.
        var series = await reads.GetIssueSeriesAsync(admitted.ProjectId, admitted.Window, admitted.Buckets);
        var counts = Enumerable.Range(0, admitted.Buckets).Select(i => series.Sum(s => s.Buckets[i])).ToArray();
        Assert.Equal(3, counts.Sum());
        Assert.Equal(3, counts.Count(c => c > 0));
        for (var i = 0; i < admitted.Buckets; i++)
        {
            var found = await reads.GetLogsAsync(new LogQuery(admitted.ProjectId, BucketWindow(admitted, i), MinSeverityNumber: 17));
            Assert.True(counts[i] == found.Count, $"bucket {i}: charted {counts[i]} error log(s), a search over it found {found.Count}");
        }
        Assert.Equal(1, counts[BucketIndex(admitted, admitted.ObservedNano)]);
        Assert.Equal(1, counts[BucketIndex(admitted, all[NoTime])]);

        // The span with no start time: charted and found in the same bucket, at its received time, with no duration.
        var spanSeries = await reads.GetSpanSeriesAsync(new SpanQuery(admitted.ProjectId, admitted.Window), admitted.Buckets);
        Assert.Equal(1, spanSeries.Sum(b => b.Count));
        var spanBucket = spanSeries.Select((b, i) => (b.Count, i)).Single(b => b.Count > 0).i;
        var spanWindow = BucketWindow(admitted, spanBucket);
        Assert.InRange(spanWindow.StartUnixNano, admitted.ReceivedFrom - Bucket, admitted.ReceivedTo);
        var spans = await reads.GetLatencyPercentilesAsync(new SpanQuery(admitted.ProjectId, spanWindow));
        Assert.Equal((1L, 0.0), (spans.Count, spans.P95));

        // The point with no time: its value is the reading of the bucket it was received in.
        var gaugeSeries = await reads.GetMetricSeriesAsync(admitted.ProjectId, Gauge, admitted.Window, admitted.Buckets);
        var reading = Assert.Single(gaugeSeries, b => b.Value is not null);
        Assert.Equal(9.0, reading.Value);
        Assert.InRange(reading.StartUnixNano, admitted.ReceivedFrom - Bucket, admitted.ReceivedTo);
    }

    private static TimeWindow BucketWindow(Admitted admitted, int i) =>
        new(admitted.Window.StartUnixNano + i * Bucket, admitted.Window.StartUnixNano + (i + 1) * Bucket);

    private static int BucketIndex(Admitted admitted, long t) => (int)((t - admitted.Window.StartUnixNano) / Bucket);

    private static LogRecord Log(string body, long time, long observed) => new()
    {
        TimeUnixNano = (ulong)time,
        ObservedTimeUnixNano = (ulong)observed,
        SeverityNumber = SeverityNumber.Error,
        SeverityText = "Error",
        Body = new AnyValue { StringValue = body },
    };

    private static Resource ResourceOf(string projectKey)
    {
        var resource = new Resource();
        foreach (var (key, value) in new[]
        {
            (ResourceKeys.ProjectKey, projectKey), (ResourceKeys.ServiceName, "api"), (ResourceKeys.ServiceVersion, "v1"),
            (ResourceKeys.DeploymentEnvironment, "prod"),
        })
            resource.Attributes.Add(new KeyValue { Key = key, Value = new AnyValue { StringValue = value } });
        return resource;
    }

    private static long NowNanos() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000;
}
