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
/// <para>With the credential scan on (<see cref="CredentialScan"/>, TOBS-213) the kept bytes are scanned as admitted
/// telemetry is: a string log body, a span's name and status message, a span event's name (TOBS-227), and every string
/// value under a key that is not sensitive, in every attribute list above and at any depth inside key-value lists and
/// arrays, has its credential-shaped substrings masked. A resource's identity values (<see cref="ResourceKeys.IsIdentity"/>)
/// are left as sent, as the admit path leaves them, so a replay resolves the same Project, Service, Environment and
/// Version the original would have. A replay then admits the masked text, as the original would have stored it.</para>
/// </remarks>
public static class OtlpRedaction
{
    /// <summary>The payload of <paramref name="signal"/> with its sensitive attributes gated, and with credential-shaped
    /// text masked when <paramref name="scan"/> is on: the same array when nothing in it changed, or when it does not
    /// parse as that signal.</summary>
    public static byte[] RedactPayload(string signal, byte[] payload, CredentialScan? scan = null)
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
        return message is not null && Redact(message, scan) ? message.ToByteArray() : payload;
    }

    /// <summary>Gate the sensitive attributes of an OTLP payload or resource block in place, and mask credential-shaped
    /// text when <paramref name="scan"/> is on. True when anything changed.</summary>
    public static bool Redact(IMessage message, CredentialScan? scan = null) =>
        new Walker(scan is { Enabled: true } ? scan : null).Redact(message);

    // One pass over a payload, carrying the scan (null when off).
    private sealed class Walker(CredentialScan? scan)
    {
        public bool Redact(IMessage message) => message switch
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

        private bool Redact(Resource? resource) => resource is not null && Redact(resource.Attributes, resource: true);

        private bool Redact(InstrumentationScope? scope) => scope is not null && Redact(scope.Attributes);

        // A span's name, status message and event names are free text the scan reads, as the admit path does.
        private bool Redact(Span span) =>
            Mask(span.Name, v => span.Name = v)
            | (span.Status is { } status && Mask(status.Message, v => status.Message = v))
            | Redact(span.Attributes)
            | Any(span.Events, e => Mask(e.Name, v => e.Name = v) | Redact(e.Attributes))
            | Any(span.Links, l => Redact(l.Attributes));

        // The body is an AnyValue, not an attribute list, but a structured one is a key-value list like any attribute
        // value, and a string one is free text the scan reads.
        private bool Redact(LogRecord record) => Redact(record.Attributes) | Redact(record.Body);

        private bool Redact(Metric metric) => Redact(metric.Metadata) | metric.DataCase switch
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

        private bool Redact(NumberDataPoint point) => Redact(point.Attributes) | Any(point.Exemplars, Redact);

        private bool Redact(Exemplar exemplar) => Redact(exemplar.FilteredAttributes);

        // A resource's identity values are not scanned: entities are resolved from them (TOBS-227). Only a top-level
        // string value is one; a key-value list under an identity key is not read by the admit path and is walked.
        private bool Redact(RepeatedField<KeyValue> attributes, bool resource = false)
        {
            var changed = false;
            foreach (var kv in attributes)
            {
                if (resource && ResourceKeys.IsIdentity(kv.Key) && kv.Value is { ValueCase: AnyValue.ValueOneofCase.StringValue })
                    continue;
                if (!AttributeRedaction.IsSensitive(kv.Key))
                {
                    // A non-sensitive key can still hold sensitive ones, in a key-value list value or an array of them,
                    // and a string value can hold credential-shaped text.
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

        private bool Redact(AnyValue? value) => value switch
        {
            { ValueCase: AnyValue.ValueOneofCase.KvlistValue } => Redact(value.KvlistValue.Values),
            { ValueCase: AnyValue.ValueOneofCase.ArrayValue } => Any(value.ArrayValue.Values, Redact),
            { ValueCase: AnyValue.ValueOneofCase.StringValue } => Mask(value.StringValue, v => value.StringValue = v),
            _ => false,
        };

        // Scan one string field, writing the masked text back through set. False when the scan is off or nothing
        // matched.
        private bool Mask(string value, Action<string> set)
        {
            if (scan is null)
                return false;
            int masked = 0, unscanned = 0;
            var after = scan.Mask(value, ref masked, ref unscanned);
            if (ReferenceEquals(after, value))
                return false;
            set(after);
            return true;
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
}
