using System.Diagnostics;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Metrics.V1;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-138: the parser reads what the real OpenTelemetry .NET SDK's OTLP exporter sends. Each test records telemetry
/// through the SDK, parses the exported bytes, and checks the result two ways: against the values the test recorded
/// (independent of any schema), and against a decode of the same bytes with the official OTLP types (every field the
/// parser extracts must agree). A field our trimmed schema numbers wrongly fails here, where a payload built with
/// that same schema would have round-tripped and passed. Pure unit tests: nothing leaves the process.
/// </summary>
public sealed class OtlpSdkRoundTripTests
{
    private const string ProjectKey = "acme";

    private static OpenTelemetry.Resources.ResourceBuilder Resource() =>
        SdkOtlpExport.Resource(ProjectKey, "checkout-api", "2026.12.1", "prod");

    [Fact]
    public void Sdk_spans_parse_to_what_was_recorded()
    {
        string traceId = "", rootId = "", childId = "";
        var payload = SdkOtlpExport.Traces(Resource(), source =>
        {
            using var root = source.StartActivity("GET /checkout", ActivityKind.Server)!;
            root.SetTag("http.route", "/checkout");
            root.SetTag("http.response.status_code", 500); // not a string: not kept
            using (var child = source.StartActivity("db.query", ActivityKind.Client)!)
            {
                child.SetStatus(ActivityStatusCode.Ok);
                childId = child.SpanId.ToHexString();
            }
            root.AddEvent(new ActivityEvent("retry"));
            root.AddException(new InvalidOperationException("the cart is empty"));
            root.SetStatus(ActivityStatusCode.Error, "boom");
            traceId = root.TraceId.ToHexString();
            rootId = root.SpanId.ToHexString();
        });

        var resource = Assert.Single(OtlpParser.Parse("traces", payload));
        AssertAdmitAttributes(resource);
        Assert.Equal(2, resource.Spans.Count);

        var root = Assert.Single(resource.Spans, s => s.SpanId == rootId);
        Assert.Equal(traceId, root.TraceId);
        Assert.Null(root.ParentSpanId);
        Assert.Equal("GET /checkout", root.Name);
        Assert.Equal(2, root.Kind); // SPAN_KIND_SERVER
        Assert.Equal(2, root.StatusCode); // STATUS_CODE_ERROR
        Assert.Equal("boom", root.StatusMessage);
        Assert.Equal("/checkout", root.Attributes["http.route"]);
        Assert.False(root.Attributes.ContainsKey("http.response.status_code"));
        Assert.True(root.StartUnixNano > 0 && root.EndUnixNano >= root.StartUnixNano);
        var exception = Assert.Single(root.ExceptionEvents!); // the "retry" event is not read
        Assert.Equal("System.InvalidOperationException", exception[ResourceKeys.ExceptionType]);
        Assert.Equal("the cart is empty", exception[ResourceKeys.ExceptionMessage]);

        var child = Assert.Single(resource.Spans, s => s.SpanId == childId);
        Assert.Equal(traceId, child.TraceId);
        Assert.Equal(rootId, child.ParentSpanId);
        Assert.Equal(3, child.Kind); // SPAN_KIND_CLIENT
        Assert.Equal(1, child.StatusCode); // STATUS_CODE_OK
        Assert.Null(child.ExceptionEvents);

        // Every field the parser extracts agrees with the official decode of the same bytes.
        var official = ExportTraceServiceRequest.Parser.ParseFrom(payload);
        var expected = official.ResourceSpans.SelectMany(rs => rs.ScopeSpans).SelectMany(ss => ss.Spans)
            .Select(s => string.Join('|',
                Convert.ToHexStringLower(s.TraceId.Span), Convert.ToHexStringLower(s.SpanId.Span),
                Convert.ToHexStringLower(s.ParentSpanId.Span), s.Name, (int)s.Kind, s.StartTimeUnixNano,
                s.EndTimeUnixNano, (int)(s.Status?.Code ?? 0), s.Status?.Message ?? "", Flatten(Strings(s.Attributes)),
                string.Join(';', s.Events.Where(e => e.Name == "exception").Select(e => Flatten(Strings(e.Attributes))))));
        var actual = resource.Spans.Select(s => string.Join('|',
            s.TraceId, s.SpanId, s.ParentSpanId ?? "", s.Name, s.Kind, s.StartUnixNano, s.EndUnixNano, s.StatusCode,
            s.StatusMessage ?? "", Flatten(s.Attributes), string.Join(';', (s.ExceptionEvents ?? []).Select(Flatten))));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Sdk_logs_parse_to_what_was_recorded()
    {
        var activity = new Activity("correlated").SetIdFormat(ActivityIdFormat.W3C);
        var payload = SdkOtlpExport.Logs(Resource(), logger =>
        {
            activity.Start();
            logger.LogInformation("hello from the sdk");
            logger.LogError(new InvalidOperationException("payment declined"), "checkout failed");
            activity.Stop();
        });

        var resource = Assert.Single(OtlpParser.Parse("logs", payload));
        AssertAdmitAttributes(resource);
        Assert.Equal(2, resource.Logs.Count);

        var info = Assert.Single(resource.Logs, l => l.Body == "hello from the sdk");
        Assert.Equal(9, info.SeverityNumber); // SEVERITY_NUMBER_INFO
        Assert.Equal(activity.TraceId.ToHexString(), info.TraceId);
        Assert.Equal(activity.SpanId.ToHexString(), info.SpanId);
        Assert.True(info.TimeUnixNano > 0);

        var error = Assert.Single(resource.Logs, l => l.Body == "checkout failed");
        Assert.Equal(17, error.SeverityNumber); // SEVERITY_NUMBER_ERROR
        Assert.Contains("InvalidOperationException", error.Attributes[ResourceKeys.ExceptionType], StringComparison.Ordinal);
        Assert.Equal("payment declined", error.Attributes[ResourceKeys.ExceptionMessage]);

        var official = ExportLogsServiceRequest.Parser.ParseFrom(payload);
        var expected = official.ResourceLogs.SelectMany(rl => rl.ScopeLogs).SelectMany(sl => sl.LogRecords)
            .Select(l => string.Join('|',
                l.TimeUnixNano, l.ObservedTimeUnixNano, (int)l.SeverityNumber, l.SeverityText,
                l.Body?.ValueCase == AnyValue.ValueOneofCase.StringValue ? l.Body.StringValue : "",
                Convert.ToHexStringLower(l.TraceId.Span), Convert.ToHexStringLower(l.SpanId.Span),
                Flatten(Strings(l.Attributes))));
        var actual = resource.Logs.Select(l => string.Join('|',
            l.TimeUnixNano, l.ObservedTimeUnixNano, l.SeverityNumber, l.SeverityText ?? "", l.Body ?? "", l.TraceId ?? "", l.SpanId ?? "",
            Flatten(l.Attributes)));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Sdk_gauges_and_sums_parse_to_what_was_recorded()
    {
        var payload = SdkOtlpExport.Metrics(Resource(), meter =>
        {
            meter.CreateGauge<double>("queue.depth").Record(42.5, new KeyValuePair<string, object?>("queue", "orders"));
            meter.CreateObservableGauge("up", () => 1L);
            var requests = meter.CreateCounter<long>("requests");
            requests.Add(3);
            requests.Add(4);
            meter.CreateCounter<double>("bytes.sent").Add(1.5);
            var inflight = meter.CreateUpDownCounter<long>("inflight");
            inflight.Add(5);
            inflight.Add(-2);
        });

        var resource = Assert.Single(OtlpParser.Parse("metrics", payload));
        AssertAdmitAttributes(resource);
        Assert.Equal(
            [("bytes.sent", 1.5), ("inflight", 3.0), ("queue.depth", 42.5), ("requests", 7.0), ("up", 1.0)],
            resource.Metrics.Select(p => (p.Name, p.Value)).OrderBy(p => p.Name, StringComparer.Ordinal));
        Assert.Equal("orders", Assert.Single(resource.Metrics, p => p.Name == "queue.depth").Attributes["queue"]);
        Assert.All(resource.Metrics, p => Assert.True(p.TimeUnixNano > 0));

        // The exporter fills in the instrumentation scope (field 1 of ScopeMetrics) and both value encodings: the
        // shape that a wrongly numbered ScopeMetrics.metrics read as zero metrics (TOBS-138).
        var official = ExportMetricsServiceRequest.Parser.ParseFrom(payload);
        var scope = Assert.Single(Assert.Single(official.ResourceMetrics).ScopeMetrics);
        Assert.StartsWith("tobs.sdk.metrics.", scope.Scope.Name, StringComparison.Ordinal);
        var cases = scope.Metrics.SelectMany(m => NumberPoints(m)).Select(dp => dp.ValueCase).ToHashSet();
        Assert.Equal([NumberDataPoint.ValueOneofCase.AsDouble, NumberDataPoint.ValueOneofCase.AsInt], cases.Order());
        Assert.Contains(scope.Metrics, m => m.DataCase == Metric.DataOneofCase.Gauge);
        Assert.Contains(scope.Metrics, m => m.DataCase == Metric.DataOneofCase.Sum && !m.Sum.IsMonotonic);

        Assert.Equal(OfficialNumberPoints(official), resource.Metrics.Select(Row));
    }

    [Fact]
    public void Sdk_histograms_are_dropped_and_do_not_disturb_the_number_points_beside_them()
    {
        var payload = SdkOtlpExport.Metrics(Resource(), meter =>
        {
            meter.CreateHistogram<double>("latency").Record(12.5);
            meter.CreateHistogram<double>("latency.exp").Record(3.25);
            meter.CreateCounter<long>("requests").Add(2);
        }, exponentialHistograms: "latency.exp");

        // The payload really does carry both histogram kinds, so the drop below is not vacuous.
        var official = ExportMetricsServiceRequest.Parser.ParseFrom(payload);
        var metrics = official.ResourceMetrics.SelectMany(rm => rm.ScopeMetrics).SelectMany(sm => sm.Metrics).ToList();
        Assert.Equal(Metric.DataOneofCase.Histogram, Assert.Single(metrics, m => m.Name == "latency").DataCase);
        Assert.Equal(Metric.DataOneofCase.ExponentialHistogram, Assert.Single(metrics, m => m.Name == "latency.exp").DataCase);

        var resource = Assert.Single(OtlpParser.Parse("metrics", payload));
        var only = Assert.Single(resource.Metrics);
        Assert.Equal(("requests", 2.0), (only.Name, only.Value));
        Assert.Equal(OfficialNumberPoints(official), resource.Metrics.Select(Row));
    }

    private static void AssertAdmitAttributes(ParsedResource resource)
    {
        Assert.Equal(ProjectKey, resource.Attributes.Get(ResourceKeys.ProjectKey));
        Assert.Equal("checkout-api", resource.Attributes.Get(ResourceKeys.ServiceName));
        Assert.Equal("2026.12.1", resource.Attributes.Get(ResourceKeys.ServiceVersion));
        Assert.Equal("prod", resource.Attributes.Get(ResourceKeys.DeploymentEnvironment));
        Assert.Equal("instance-1", resource.Attributes.Get(ResourceKeys.ServiceInstanceId));
    }

    private static IEnumerable<NumberDataPoint> NumberPoints(Metric m) => m.DataCase switch
    {
        Metric.DataOneofCase.Gauge => m.Gauge.DataPoints,
        Metric.DataOneofCase.Sum => m.Sum.DataPoints,
        _ => [],
    };

    private static IEnumerable<string> OfficialNumberPoints(ExportMetricsServiceRequest official) =>
        official.ResourceMetrics.SelectMany(rm => rm.ScopeMetrics).SelectMany(sm => sm.Metrics)
            .SelectMany(m => NumberPoints(m).Select(dp => string.Join('|',
                m.Name, dp.TimeUnixNano,
                dp.ValueCase == NumberDataPoint.ValueOneofCase.AsInt ? dp.AsInt : dp.AsDouble,
                Flatten(Strings(dp.Attributes)))));

    private static string Row(ParsedMetricPoint p) => string.Join('|', p.Name, p.TimeUnixNano, p.Value, Flatten(p.Attributes));

    private static Dictionary<string, string> Strings(IEnumerable<KeyValue> attributes) =>
        attributes.Where(kv => kv.Value?.ValueCase == AnyValue.ValueOneofCase.StringValue)
            .ToDictionary(kv => kv.Key, kv => kv.Value.StringValue, StringComparer.Ordinal);

    private static string Flatten(IReadOnlyDictionary<string, string> attributes) =>
        string.Join(',', attributes.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));
}
