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

    /// <summary>
    /// The resource keys the evaluator resolves entities from: the Project (<see cref="ProjectKey"/>), the Service
    /// (<see cref="ServiceName"/>, <see cref="ServiceNamespace"/>), the Environment (<see cref="DeploymentEnvironment"/>),
    /// the Version (<see cref="ServiceVersion"/>) and the instance bucket (<see cref="ServiceInstanceId"/>). The credential
    /// scan leaves their values as sent (TOBS-227): masking one would change which entity telemetry resolves to (every
    /// masked service.name would become one Service, a masked project key would name no Project), and each is stored as
    /// the entity's own name, which the operator controls, rather than as free text.
    /// </summary>
    public static bool IsIdentity(string key) => key is ProjectKey or ServiceName or ServiceNamespace or ServiceVersion
        or DeploymentEnvironment or ServiceInstanceId;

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

    /// <summary>Stamped by the evaluator on a span, log record or metric point whose strings (its own or its
    /// resource's) held characters the stores cannot hold: the number replaced with U+FFFD (TOBS-133).</summary>
    public const string SanitizedChars = "tamp.sanitized.chars";

    /// <summary>Stamped by the evaluator, when the credential scan is on, on a span, log record or metric point that
    /// had credential-shaped text masked in its own strings (a log body, a span's name or status message, string
    /// attribute values) or its resource's string attribute values: the number of substrings replaced with
    /// <see cref="Domain.AttributeRedaction.NotCaptured"/> (TOBS-213, TOBS-227).</summary>
    public const string MaskedValues = "tamp.redaction.masked";

    /// <summary>Stamped beside <see cref="MaskedValues"/> on a record with a value longer than the scan's per-value
    /// cap: the number of characters past the cap, which were kept as sent without being scanned (TOBS-213).</summary>
    public const string UnscannedChars = "tamp.redaction.unscanned.chars";
}

/// <summary>The resource attributes of one resource block within an OTLP payload.</summary>
public sealed class ResourceAttributes(IReadOnlyDictionary<string, string> attrs)
{
    public string? Get(string key) => attrs.TryGetValue(key, out var v) ? v : null;
    public IReadOnlyDictionary<string, string> All => attrs;
}

/// <summary>A span extracted from a trace payload. <paramref name="ExceptionEvents"/> holds the string attributes of
/// the span's OTel <c>exception</c> events in recording order (TOBS-91); every other span event is not read.
/// <paramref name="SanitizedChars"/> counts the characters of its strings replaced because no store can hold them
/// (TOBS-133).</summary>
public sealed record ParsedSpan(
    string TraceId, string SpanId, string? ParentSpanId, string Name, int Kind,
    long StartUnixNano, long EndUnixNano, int StatusCode, string? StatusMessage,
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<IReadOnlyDictionary<string, string>>? ExceptionEvents = null,
    int SanitizedChars = 0)
{
    /// <summary>How long the span lasted, never negative (TOBS-189): a span with no end time (0) or one that ends
    /// before it starts lasted 0, which is how the rollup already counted it, rather than a negative duration.</summary>
    public long DurationNano => Math.Max(0, EndUnixNano - StartUnixNano);
}

/// <summary>A log record extracted from a logs payload. <paramref name="SanitizedChars"/> as on
/// <see cref="ParsedSpan"/>. <paramref name="TimeUnixNano"/> and <paramref name="ObservedTimeUnixNano"/> are the
/// record's two OTLP timestamps as sent, 0 when unset or past the signed range (TOBS-193);
/// <see cref="EventTimeUnixNano"/> is the one it happened at.</summary>
public sealed record ParsedLog(
    long TimeUnixNano, int SeverityNumber, string? SeverityText, string? Body,
    string? TraceId, string? SpanId, IReadOnlyDictionary<string, string> Attributes,
    int SanitizedChars = 0, long ObservedTimeUnixNano = 0)
{
    /// <summary>
    /// The record's event time as OTLP defines it (TOBS-175): <c>time_unix_nano</c> when set, otherwise
    /// <c>observed_time_unix_nano</c>, which a log collected from a file or a stream often carries alone. 0 when the
    /// record carries neither, so its time is unknown and the admit path stores it at its received time.
    /// </summary>
    public long EventTimeUnixNano => TimeUnixNano > 0 ? TimeUnixNano : Math.Max(0, ObservedTimeUnixNano);
}

/// <summary>A gauge/sum number data point extracted from a metrics payload (TOBS-43). <paramref name="Kind"/> is
/// <see cref="MetricKinds.Gauge"/> or <see cref="MetricKinds.Sum"/> (TOBS-155). <paramref name="SanitizedChars"/> as on
/// <see cref="ParsedSpan"/>.</summary>
public sealed record ParsedMetricPoint(
    string Name, long TimeUnixNano, double Value, IReadOnlyDictionary<string, string> Attributes,
    string Kind = MetricKinds.Gauge, int SanitizedChars = 0);

/// <summary>One resource block with its resolved attributes and the signal bodies under it.
/// <paramref name="SanitizedChars"/> counts the characters replaced in the resource attributes (TOBS-133).
/// <paramref name="Block"/> is the resource block as parsed, kept so a rejected resource can be quarantined as a
/// standalone payload (<see cref="OtlpParser.Standalone"/>); null for a resource built by hand.</summary>
public sealed record ParsedResource(
    ResourceAttributes Attributes,
    IReadOnlyList<ParsedSpan> Spans,
    IReadOnlyList<ParsedLog> Logs,
    IReadOnlyList<ParsedMetricPoint> Metrics,
    int SanitizedChars = 0,
    IMessage? Block = null)
{
    /// <summary>Spans, log records and metric points under this resource.</summary>
    public int RecordCount => Spans.Count + Logs.Count + Metrics.Count;
}

/// <summary>
/// Parses OTLP payload bytes into resources plus the span/log bodies the admit path stores (ADR 0004).
/// Uses the trimmed wire-compatible schema; metrics yield gauge and sum number points (histograms and summaries
/// deferred). Every string read is passed through <see cref="TextSanitizer"/> (TOBS-133), so nothing downstream sees
/// a character a store cannot hold; how many were replaced is carried on each record.
/// </summary>
public static class OtlpParser
{
    /// <summary>OTLP <c>DataPointFlags.DATA_POINT_FLAGS_NO_RECORDED_VALUE_MASK</c>: bit 0 of a data point's flags.</summary>
    public const uint NoRecordedValueFlag = 1;

    /// <summary>
    /// An OTLP fixed64 time as the signed nanoseconds the stores hold (TOBS-193). A value past
    /// <see cref="long.MaxValue"/> (after the year 2262) is no real time and would turn negative, so it reads as 0,
    /// the same as a time that was never sent, and the admit path places it as it places an unset one (TOBS-175).
    /// </summary>
    public static long UnixNano(ulong nanos) => nanos > long.MaxValue ? 0 : (long)nanos;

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
                {
                    var replaced = 0;
                    var name = TextSanitizer.Clean(s.Name, ref replaced);
                    var statusMessage = TextSanitizer.CleanNullable(s.Status?.Message, ref replaced);
                    var attrs = StringAttrs(s.Attributes, ref replaced);
                    var events = ExceptionEvents(s, ref replaced);
                    spans.Add(new ParsedSpan(
                        Hex(s.TraceId), Hex(s.SpanId), NullableHex(s.ParentSpanId), name, s.Kind,
                        UnixNano(s.StartTimeUnixNano), UnixNano(s.EndTimeUnixNano),
                        s.Status?.Code ?? 0, statusMessage, attrs, events, replaced));
                }
            var resourceReplaced = 0;
            result.Add(new ParsedResource(Attrs(rs.Resource, ref resourceReplaced), spans, [], [], resourceReplaced, rs));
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
                {
                    var replaced = 0;
                    var severityText = TextSanitizer.CleanNullable(EmptyToNull(lr.SeverityText), ref replaced);
                    var body = TextSanitizer.CleanNullable(BodyString(lr.Body), ref replaced);
                    var attrs = StringAttrs(lr.Attributes, ref replaced);
                    logs.Add(new ParsedLog(
                        UnixNano(lr.TimeUnixNano), lr.SeverityNumber, severityText,
                        body, NullableHex(lr.TraceId), NullableHex(lr.SpanId), attrs, replaced,
                        UnixNano(lr.ObservedTimeUnixNano)));
                }
            var resourceReplaced = 0;
            result.Add(new ParsedResource(Attrs(rl.Resource, ref resourceReplaced), [], logs, [], resourceReplaced, rl));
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
                    // Gauge and Sum carry NumberDataPoints; histograms and summaries are deferred (TOBS-43), parsed
                    // only for the quarantine redaction (TOBS-191), and dropped here.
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
                        var replaced = 0;
                        var name = TextSanitizer.Clean(m.Name, ref replaced);
                        var attrs = StringAttrs(dp.Attributes, ref replaced);
                        points.Add(new ParsedMetricPoint(name, UnixNano(dp.TimeUnixNano), value, attrs, kind, replaced));
                    }
                }
            var resourceReplaced = 0;
            result.Add(new ParsedResource(Attrs(rm.Resource, ref resourceReplaced), [], [], points, resourceReplaced, rm));
        }
        return result;
    }

    // Only the exception events are kept: they are all the admit path reads (TOBS-91), and a span can carry many
    // other events (messaging, retries) that would otherwise be copied for nothing. Null when there are none.
    private static List<IReadOnlyDictionary<string, string>>? ExceptionEvents(Span span, ref int replaced)
    {
        List<IReadOnlyDictionary<string, string>>? events = null;
        foreach (var e in span.Events)
            if (e.Name == ResourceKeys.ExceptionEventName)
                (events ??= []).Add(StringAttrs(e.Attributes, ref replaced));
        return events;
    }

    private static ResourceAttributes Attrs(Resource? resource, ref int replaced) =>
        new(resource is null ? new Dictionary<string, string>(StringComparer.Ordinal) : StringAttrs(resource.Attributes, ref replaced));

    private static Dictionary<string, string> StringAttrs(IEnumerable<KeyValue> attrs, ref int replaced)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in attrs)
            if (kv.Value is { ValueCase: AnyValue.ValueOneofCase.StringValue })
                dict[TextSanitizer.Clean(kv.Key, ref replaced)] = TextSanitizer.Clean(kv.Value.StringValue, ref replaced);
        return dict;
    }

    /// <summary>
    /// A standalone payload of <paramref name="signal"/> holding only <paramref name="resource"/>, as the sender sent
    /// it (TOBS-133): the same message type a landed item holds, so it can be replayed. Fields this schema does not
    /// model are kept, as the parser preserves unknown fields. Null when the resource was not parsed from a payload.
    /// </summary>
    public static byte[]? Standalone(string signal, ParsedResource resource) => resource.Block switch
    {
        ResourceSpans rs when signal == "traces" => new TracesData { ResourceSpans = { rs } }.ToByteArray(),
        ResourceLogs rl when signal == "logs" => new LogsData { ResourceLogs = { rl } }.ToByteArray(),
        ResourceMetrics rm when signal == "metrics" => new MetricsData { ResourceMetrics = { rm } }.ToByteArray(),
        _ => null,
    };

    /// <summary>The encoded size of <paramref name="resource"/>'s block, as it sits in its payload; 0 when it was not
    /// parsed from one.</summary>
    public static int EncodedSize(ParsedResource resource) => resource.Block?.CalculateSize() ?? 0;

    private static string? BodyString(AnyValue? body) =>
        body is { ValueCase: AnyValue.ValueOneofCase.StringValue } ? body.StringValue : null;

    private static string Hex(ByteString b) => Convert.ToHexStringLower(b.Span);

    private static string? NullableHex(ByteString b) => b.Length == 0 ? null : Convert.ToHexStringLower(b.Span);

    private static string? EmptyToNull(string s) => string.IsNullOrEmpty(s) ? null : s;
}
