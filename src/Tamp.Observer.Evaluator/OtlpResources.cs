using Google.Protobuf;
using Tamp.Observer.Evaluator.Otlp;
using MetricKinds = Tamp.Observer.Domain.MetricKinds;

namespace Tamp.Observer.Evaluator;

/// <summary>OTLP / tamp-observer resource attribute keys the evaluator reads.</summary>
public static class ResourceKeys
{
    /// <summary>Our convention for naming the trust-root Project on the resource (ADR 0007).</summary>
    public const string ProjectKey = "tamp.project.key";
    public const string ServiceName = "service.name";
    public const string ServiceNamespace = "service.namespace";
    public const string ServiceVersion = "service.version";
    public const string DeploymentEnvironment = "deployment.environment";
    public const string ServiceInstanceId = "service.instance.id";

    /// <summary>OTLP exception attribute; the preferred Issue fingerprint source (ADR 0015).</summary>
    public const string ExceptionType = "exception.type";

    /// <summary>OTLP exception attribute: the exception's message.</summary>
    public const string ExceptionMessage = "exception.message";

    /// <summary>OTLP exception attribute: the exception's stack trace (read by the stack-trace panel, TOBS-27).</summary>
    public const string ExceptionStacktrace = "exception.stacktrace";

    /// <summary>OTel attribute naming the class of error that failed an operation: an exception's full type name, or
    /// an HTTP status code or keyword. The Issue fingerprint source for a span with no exception.type (TOBS-114).</summary>
    public const string ErrorType = "error.type";

    /// <summary>The name of the OTel span event that records an exception (TOBS-91).</summary>
    public const string ExceptionEventName = "exception";

    /// <summary>The browser-minted session id, stamped on spans/logs for the correlation walk (ADR 0010/0014).</summary>
    public const string SessionId = "tamp.session.id";

    /// <summary>Logger category on a log record (e.g. Sample's db.query); folded into the Issue grouping key (TOBS-42).</summary>
    public const string LogCategory = "log.category";
}

/// <summary>The resource attributes of one resource block within an OTLP payload.</summary>
public sealed class ResourceAttributes(IReadOnlyDictionary<string, string> attrs)
{
    public string? Get(string key) => attrs.TryGetValue(key, out var v) ? v : null;
    public IReadOnlyDictionary<string, string> All => attrs;
}

/// <summary>A span extracted from a trace payload. <paramref name="ExceptionEvents"/> holds the string attributes of
/// the span's OTel <c>exception</c> events in recording order (TOBS-91); every other span event is not read.</summary>
public sealed record ParsedSpan(
    string TraceId, string SpanId, string? ParentSpanId, string Name, int Kind,
    long StartUnixNano, long EndUnixNano, int StatusCode, string? StatusMessage,
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<IReadOnlyDictionary<string, string>>? ExceptionEvents = null);

/// <summary>A log record extracted from a logs payload.</summary>
public sealed record ParsedLog(
    long TimeUnixNano, int SeverityNumber, string? SeverityText, string? Body,
    string? TraceId, string? SpanId, IReadOnlyDictionary<string, string> Attributes);

/// <summary>A gauge/sum number data point extracted from a metrics payload (TOBS-43). <paramref name="Kind"/> is
/// <see cref="MetricKinds.Gauge"/> or <see cref="MetricKinds.Sum"/> (TOBS-155).</summary>
public sealed record ParsedMetricPoint(
    string Name, long TimeUnixNano, double Value, IReadOnlyDictionary<string, string> Attributes,
    string Kind = MetricKinds.Gauge);

/// <summary>One resource block with its resolved attributes and the signal bodies under it.</summary>
public sealed record ParsedResource(
    ResourceAttributes Attributes,
    IReadOnlyList<ParsedSpan> Spans,
    IReadOnlyList<ParsedLog> Logs,
    IReadOnlyList<ParsedMetricPoint> Metrics);

/// <summary>
/// Parses OTLP payload bytes into resources plus the span/log bodies the admit path stores (ADR 0004).
/// Uses the trimmed wire-compatible schema; metrics yield gauge and sum number points (histograms and summaries
/// deferred).
/// </summary>
public static class OtlpParser
{
    /// <summary>OTLP <c>DataPointFlags.DATA_POINT_FLAGS_NO_RECORDED_VALUE_MASK</c>: bit 0 of a data point's flags.</summary>
    public const uint NoRecordedValueFlag = 1;

    public static IReadOnlyList<ParsedResource> Parse(string signal, byte[] payload) => signal switch
    {
        "traces" => ParseTraces(payload),
        "logs" => ParseLogs(payload),
        "metrics" => ParseMetrics(payload),
        _ => [],
    };

    private static List<ParsedResource> ParseTraces(byte[] payload)
    {
        var data = TracesData.Parser.ParseFrom(payload);
        var result = new List<ParsedResource>(data.ResourceSpans.Count);
        foreach (var rs in data.ResourceSpans)
        {
            var spans = new List<ParsedSpan>();
            foreach (var ss in rs.ScopeSpans)
                foreach (var s in ss.Spans)
                    spans.Add(new ParsedSpan(
                        Hex(s.TraceId), Hex(s.SpanId), NullableHex(s.ParentSpanId), s.Name, s.Kind,
                        (long)s.StartTimeUnixNano, (long)s.EndTimeUnixNano,
                        s.Status?.Code ?? 0, s.Status?.Message, StringAttrs(s.Attributes), ExceptionEvents(s)));
            result.Add(new ParsedResource(Attrs(rs.Resource), spans, [], []));
        }
        return result;
    }

    private static List<ParsedResource> ParseLogs(byte[] payload)
    {
        var data = LogsData.Parser.ParseFrom(payload);
        var result = new List<ParsedResource>(data.ResourceLogs.Count);
        foreach (var rl in data.ResourceLogs)
        {
            var logs = new List<ParsedLog>();
            foreach (var sl in rl.ScopeLogs)
                foreach (var lr in sl.LogRecords)
                    logs.Add(new ParsedLog(
                        (long)lr.TimeUnixNano, lr.SeverityNumber, EmptyToNull(lr.SeverityText),
                        BodyString(lr.Body), NullableHex(lr.TraceId), NullableHex(lr.SpanId),
                        StringAttrs(lr.Attributes)));
            result.Add(new ParsedResource(Attrs(rl.Resource), [], logs, []));
        }
        return result;
    }

    private static List<ParsedResource> ParseMetrics(byte[] payload)
    {
        var data = MetricsData.Parser.ParseFrom(payload);
        var result = new List<ParsedResource>(data.ResourceMetrics.Count);
        foreach (var rm in data.ResourceMetrics)
        {
            var points = new List<ParsedMetricPoint>();
            foreach (var sm in rm.ScopeMetrics)
                foreach (var m in sm.Metrics)
                {
                    // Gauge and Sum carry NumberDataPoints; histograms/summaries are deferred (TOBS-43) and parse
                    // with no data case set, so they are dropped here.
                    var (dataPoints, kind) = m.DataCase switch
                    {
                        Metric.DataOneofCase.Gauge => (m.Gauge.DataPoints, MetricKinds.Gauge),
                        Metric.DataOneofCase.Sum => (m.Sum.DataPoints, MetricKinds.Sum),
                        _ => (null, ""),
                    };
                    if (dataPoints is null)
                        continue;
                    foreach (var dp in dataPoints)
                    {
                        // FLAG_NO_RECORDED_VALUE (TOBS-155): the point says it holds no value, so its zero is not a
                        // reading. Stored, it would read as a real 0 and could become the latest value.
                        if ((dp.Flags & NoRecordedValueFlag) != 0)
                            continue;
                        // Neither as_double nor as_int set (TOBS-158): the point has no value either, flag or not.
                        // The oneof tracks presence on the wire, so a sent 0 still reads as AsDouble or AsInt.
                        if (dp.ValueCase == NumberDataPoint.ValueOneofCase.None)
                            continue;
                        var value = dp.ValueCase == NumberDataPoint.ValueOneofCase.AsInt ? dp.AsInt : dp.AsDouble;
                        points.Add(new ParsedMetricPoint(m.Name, (long)dp.TimeUnixNano, value, StringAttrs(dp.Attributes), kind));
                    }
                }
            result.Add(new ParsedResource(Attrs(rm.Resource), [], [], points));
        }
        return result;
    }

    // Only the exception events are kept: they are all the admit path reads (TOBS-91), and a span can carry many
    // other events (messaging, retries) that would otherwise be copied for nothing. Null when there are none.
    private static List<IReadOnlyDictionary<string, string>>? ExceptionEvents(Span span)
    {
        List<IReadOnlyDictionary<string, string>>? events = null;
        foreach (var e in span.Events)
            if (e.Name == ResourceKeys.ExceptionEventName)
                (events ??= []).Add(StringAttrs(e.Attributes));
        return events;
    }

    private static ResourceAttributes Attrs(Resource? resource)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (resource is not null)
            foreach (var kv in resource.Attributes)
                if (kv.Value is { ValueCase: AnyValue.ValueOneofCase.StringValue })
                    dict[kv.Key] = kv.Value.StringValue;
        return new ResourceAttributes(dict);
    }

    private static Dictionary<string, string> StringAttrs(IEnumerable<KeyValue> attrs)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in attrs)
            if (kv.Value is { ValueCase: AnyValue.ValueOneofCase.StringValue })
                dict[kv.Key] = kv.Value.StringValue;
        return dict;
    }

    private static string? BodyString(AnyValue? body) =>
        body is { ValueCase: AnyValue.ValueOneofCase.StringValue } ? body.StringValue : null;

    private static string Hex(ByteString b) => Convert.ToHexStringLower(b.Span);

    private static string? NullableHex(ByteString b) => b.Length == 0 ? null : Convert.ToHexStringLower(b.Span);

    private static string? EmptyToNull(string s) => string.IsNullOrEmpty(s) ? null : s;
}
