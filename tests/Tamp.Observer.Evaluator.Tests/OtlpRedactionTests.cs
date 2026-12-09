using Google.Protobuf;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Metrics.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-181: a payload kept for quarantine has its credential-bearing attributes gated as admitted telemetry's are.
/// Payloads are built and read back with the official OTLP types, never the evaluator's trimmed schema. Fast lane.
/// </summary>
public sealed class OtlpRedactionTests
{
    private const string Secret = "Bearer quarantined-secret-value";

    [Fact]
    public void Trace_payload_gates_resource_span_and_event_attributes_and_keeps_the_rest()
    {
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "GET /orders",
            StartTimeUnixNano = 100,
            EndTimeUnixNano = 200,
        };
        span.Attributes.Add(Attr("http.request.header.authorization", Secret));
        span.Attributes.Add(Attr("http.route", "/orders/{id}"));
        span.Attributes.Add(Attr("gen_ai.usage.input_tokens", "120"));
        var evt = new Span.Types.Event { Name = "login", TimeUnixNano = 150 };
        evt.Attributes.Add(Attr("db.password", Secret));
        span.Events.Add(evt);
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, "ghost"));
        resource.Attributes.Add(Attr("deploy.api_key", Secret));
        var payload = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        }.ToByteArray();

        var redacted = TracesData.Parser.ParseFrom(OtlpRedaction.RedactPayload("traces", payload));

        var rs = redacted.ResourceSpans.Single();
        Assert.Equal(AttributeRedaction.NotCaptured, Value(rs.Resource.Attributes, "deploy.api_key"));
        Assert.Equal("ghost", Value(rs.Resource.Attributes, ResourceKeys.ProjectKey));
        var stored = rs.ScopeSpans.Single().Spans.Single();
        Assert.Equal(AttributeRedaction.NotCaptured, Value(stored.Attributes, "http.request.header.authorization"));
        Assert.Equal("/orders/{id}", Value(stored.Attributes, "http.route"));
        Assert.Equal("120", Value(stored.Attributes, "gen_ai.usage.input_tokens"));
        Assert.Equal(AttributeRedaction.NotCaptured, Value(stored.Events.Single().Attributes, "db.password"));
        // Everything else survives for replay: the span is the one sent, but for the gated values.
        Assert.Equal(("GET /orders", 100UL, 200UL, "login"), (stored.Name, stored.StartTimeUnixNano, stored.EndTimeUnixNano, stored.Events.Single().Name));
    }

    [Fact]
    public void Log_and_metric_payloads_gate_record_and_point_attributes()
    {
        var record = new LogRecord { TimeUnixNano = 1, Body = new AnyValue { StringValue = "hello" } };
        record.Attributes.Add(Attr("oauth.refresh_token", Secret));
        record.Attributes.Add(Attr("user.tier", "gold"));
        var logs = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = new Resource(), ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        }.ToByteArray();

        var point = new NumberDataPoint { TimeUnixNano = 1, AsDouble = 4 };
        point.Attributes.Add(Attr("set-cookie", Secret));
        point.Attributes.Add(Attr("queue", "orders"));
        var metrics = new MetricsData
        {
            ResourceMetrics =
            {
                new ResourceMetrics
                {
                    Resource = new Resource(),
                    ScopeMetrics = { new ScopeMetrics { Metrics = { new Metric { Name = "depth", Gauge = new Gauge { DataPoints = { point } } } } } },
                },
            },
        }.ToByteArray();

        var log = LogsData.Parser.ParseFrom(OtlpRedaction.RedactPayload("logs", logs)).ResourceLogs.Single().ScopeLogs.Single().LogRecords.Single();
        Assert.Equal(AttributeRedaction.NotCaptured, Value(log.Attributes, "oauth.refresh_token"));
        Assert.Equal("gold", Value(log.Attributes, "user.tier"));
        Assert.Equal("hello", log.Body.StringValue);

        var dp = MetricsData.Parser.ParseFrom(OtlpRedaction.RedactPayload("metrics", metrics))
            .ResourceMetrics.Single().ScopeMetrics.Single().Metrics.Single().Gauge.DataPoints.Single();
        Assert.Equal(AttributeRedaction.NotCaptured, Value(dp.Attributes, "set-cookie"));
        Assert.Equal("orders", Value(dp.Attributes, "queue"));
        Assert.Equal(4, dp.AsDouble);
    }

    [Fact]
    public void A_sensitive_value_of_any_type_is_replaced_whole()
    {
        var list = new KeyValueList();
        list.Values.Add(Attr("inner", Secret));
        var record = new LogRecord { TimeUnixNano = 1 };
        record.Attributes.Add(new KeyValue { Key = "client_secret", Value = new AnyValue { KvlistValue = list } });
        record.Attributes.Add(new KeyValue { Key = "session.token", Value = new AnyValue { BytesValue = ByteString.CopyFromUtf8(Secret) } });
        var payload = new LogsData
        {
            ResourceLogs = { new ResourceLogs { ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        }.ToByteArray();

        var redacted = OtlpRedaction.RedactPayload("logs", payload);

        Assert.DoesNotContain(Secret, System.Text.Encoding.UTF8.GetString(redacted));
        var attrs = LogsData.Parser.ParseFrom(redacted).ResourceLogs.Single().ScopeLogs.Single().LogRecords.Single().Attributes;
        Assert.Equal(AttributeRedaction.NotCaptured, Value(attrs, "client_secret"));
        Assert.Equal(AttributeRedaction.NotCaptured, Value(attrs, "session.token"));
    }

    [Fact]
    public void A_payload_with_nothing_sensitive_is_kept_byte_for_byte()
    {
        var record = new LogRecord { TimeUnixNano = 1, Body = new AnyValue { StringValue = "hello" } };
        record.Attributes.Add(Attr("gen_ai.usage.output_tokens", "48"));
        var payload = new LogsData
        {
            ResourceLogs = { new ResourceLogs { ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        }.ToByteArray();

        Assert.Same(payload, OtlpRedaction.RedactPayload("logs", payload));
    }

    [Theory]
    [InlineData("traces")]
    [InlineData("profiles")]
    public void A_payload_that_does_not_parse_or_has_no_known_signal_is_kept_as_it_landed(string signal)
    {
        byte[] payload = signal == "traces" ? [0xFF, 0xFF, 0xFF, 0x01] : [0x0A, 0x00];

        Assert.Same(payload, OtlpRedaction.RedactPayload(signal, payload));
    }

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };

    private static string Value(IEnumerable<KeyValue> attrs, string key) => attrs.Single(a => a.Key == key).Value.StringValue;
}
