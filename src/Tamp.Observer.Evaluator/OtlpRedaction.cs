using Google.Protobuf;
using Google.Protobuf.Collections;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator.Otlp;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// The baseline attribute redaction (<see cref="AttributeRedaction"/>, TOBS-28) applied to OTLP bytes before they are
/// kept as a quarantine payload (TOBS-181). Admitted telemetry has its credential-bearing attributes gated; a rejected
/// payload is stored for inspection and replay, so it is gated the same way: the key stays, the value becomes
/// <see cref="AttributeRedaction.NotCaptured"/> whatever its type, and a replay admits exactly what the original
/// would have.
/// </summary>
/// <remarks>
/// Covers every attribute list of the OTLP trace, log and metric signals (TOBS-191): resource, instrumentation
/// scope, span, span event, span link and log record attributes; number, histogram, exponential histogram and
/// summary data point attributes, exemplar filtered attributes and metric metadata. A key nested in a key-value list
/// value, at any depth and inside arrays, is judged like a top-level one, so a sensitive key under a non-sensitive
/// one is gated too. A log record's body is judged the same way (TOBS-195): a body that is a key-value list, or an
/// array holding them, has its sensitive keys gated at any depth, while a body of any other type (a string message)
/// names no key and is kept as sent, as are the bytes of a payload that does not parse as its signal.
/// </remarks>
public static class OtlpRedaction
{
    /// <summary>The payload of <paramref name="signal"/> with its sensitive attributes gated: the same array when
    /// nothing in it is sensitive, or when it does not parse as that signal.</summary>
    public static byte[] RedactPayload(string signal, byte[] payload)
    {
        IMessage message;
        try
        {
            message = signal switch
            {
                "traces" => TracesData.Parser.ParseFrom(payload),
                "logs" => LogsData.Parser.ParseFrom(payload),
                "metrics" => MetricsData.Parser.ParseFrom(payload),
                _ => null!,
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return payload;
        }
        return message is not null && Redact(message) ? message.ToByteArray() : payload;
    }

    /// <summary>Gate the sensitive attributes of an OTLP payload or resource block in place. True when any was.</summary>
    public static bool Redact(IMessage message) => message switch
    {
        TracesData d => Any(d.ResourceSpans, Redact),
        LogsData d => Any(d.ResourceLogs, Redact),
        MetricsData d => Any(d.ResourceMetrics, Redact),
        ResourceSpans rs => Redact(rs.Resource) | Any(rs.ScopeSpans, ss => Redact(ss.Scope) | Any(ss.Spans, Redact)),
        ResourceLogs rl => Redact(rl.Resource)
            | Any(rl.ScopeLogs, sl => Redact(sl.Scope) | Any(sl.LogRecords, Redact)),
        ResourceMetrics rm => Redact(rm.Resource) | Any(rm.ScopeMetrics, sm => Redact(sm.Scope) | Any(sm.Metrics, Redact)),
        _ => false,
    };

    private static bool Redact(Resource? resource) => resource is not null && Redact(resource.Attributes);

    private static bool Redact(InstrumentationScope? scope) => scope is not null && Redact(scope.Attributes);

    private static bool Redact(Span span) =>
        Redact(span.Attributes) | Any(span.Events, e => Redact(e.Attributes)) | Any(span.Links, l => Redact(l.Attributes));

    // The body is an AnyValue, not an attribute list, but a structured one is a key-value list like any attribute value.
    private static bool Redact(LogRecord record) => Redact(record.Attributes) | Redact(record.Body);

    private static bool Redact(Metric metric) => Redact(metric.Metadata) | metric.DataCase switch
    {
        Metric.DataOneofCase.Gauge => Any(metric.Gauge.DataPoints, Redact),
        Metric.DataOneofCase.Sum => Any(metric.Sum.DataPoints, Redact),
        Metric.DataOneofCase.Histogram => Any(metric.Histogram.DataPoints,
            p => Redact(p.Attributes) | Any(p.Exemplars, Redact)),
        Metric.DataOneofCase.ExponentialHistogram => Any(metric.ExponentialHistogram.DataPoints,
            p => Redact(p.Attributes) | Any(p.Exemplars, Redact)),
        Metric.DataOneofCase.Summary => Any(metric.Summary.DataPoints, p => Redact(p.Attributes)),
        _ => false,
    };

    private static bool Redact(NumberDataPoint point) => Redact(point.Attributes) | Any(point.Exemplars, Redact);

    private static bool Redact(Exemplar exemplar) => Redact(exemplar.FilteredAttributes);

    private static bool Redact(RepeatedField<KeyValue> attributes)
    {
        var changed = false;
        foreach (var kv in attributes)
        {
            if (!AttributeRedaction.IsSensitive(kv.Key))
            {
                // A non-sensitive key can still hold sensitive ones, in a key-value list value or an array of them.
                changed |= Redact(kv.Value);
                continue;
            }
            if (kv.Value is { ValueCase: AnyValue.ValueOneofCase.StringValue, StringValue: AttributeRedaction.NotCaptured })
                continue;
            // A new value, not an edit of the old one: whatever the old one held, nested lists and any field this
            // schema keeps only as unknown bytes included, goes with it rather than being written back beside the
            // sentinel.
            kv.Value = new AnyValue { StringValue = AttributeRedaction.NotCaptured };
            changed = true;
        }
        return changed;
    }

    private static bool Redact(AnyValue? value) => value switch
    {
        { ValueCase: AnyValue.ValueOneofCase.KvlistValue } => Redact(value.KvlistValue.Values),
        { ValueCase: AnyValue.ValueOneofCase.ArrayValue } => Any(value.ArrayValue.Values, Redact),
        _ => false,
    };

    // Every element is visited (no short circuit): each one has to be redacted, not just the first that needs it.
    private static bool Any<T>(IEnumerable<T> items, Func<T, bool> redact)
    {
        var changed = false;
        foreach (var item in items)
            changed |= redact(item);
        return changed;
    }
}
