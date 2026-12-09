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
/// Covers every attribute list the evaluator's OTLP schema models: resource, span, span event, log record and number
/// data point attributes. Parts of a payload that schema does not model (instrumentation scope and span link
/// attributes, histogram and summary points, keys nested inside a key-value list value) are kept as sent, as are the
/// bytes of a payload that does not parse.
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
        ResourceSpans rs => Redact(rs.Resource) | Any(rs.ScopeSpans, ss => Any(ss.Spans, Redact)),
        ResourceLogs rl => Redact(rl.Resource) | Any(rl.ScopeLogs, sl => Any(sl.LogRecords, lr => Redact(lr.Attributes))),
        ResourceMetrics rm => Redact(rm.Resource) | Any(rm.ScopeMetrics, sm => Any(sm.Metrics, Redact)),
        _ => false,
    };

    private static bool Redact(Resource? resource) => resource is not null && Redact(resource.Attributes);

    private static bool Redact(Span span) => Redact(span.Attributes) | Any(span.Events, e => Redact(e.Attributes));

    private static bool Redact(Metric metric) => metric.DataCase switch
    {
        Metric.DataOneofCase.Gauge => Any(metric.Gauge.DataPoints, p => Redact(p.Attributes)),
        Metric.DataOneofCase.Sum => Any(metric.Sum.DataPoints, p => Redact(p.Attributes)),
        _ => false,
    };

    private static bool Redact(RepeatedField<KeyValue> attributes)
    {
        var changed = false;
        foreach (var kv in attributes)
        {
            if (!AttributeRedaction.IsSensitive(kv.Key)
                || kv.Value is { ValueCase: AnyValue.ValueOneofCase.StringValue, StringValue: AttributeRedaction.NotCaptured })
                continue;
            // A new value, not an edit of the old one: the old one may hold an array or key-value list this schema
            // keeps only as unknown fields, which would otherwise be written back out beside the sentinel.
            kv.Value = new AnyValue { StringValue = AttributeRedaction.NotCaptured };
            changed = true;
        }
        return changed;
    }

    // Every element is visited (no short circuit): each one has to be redacted, not just the first that needs it.
    private static bool Any<T>(IEnumerable<T> items, Func<T, bool> redact)
    {
        var changed = false;
        foreach (var item in items)
            changed |= redact(item);
        return changed;
    }
}
