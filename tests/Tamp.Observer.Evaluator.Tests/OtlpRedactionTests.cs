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
/// TOBS-181: a payload kept for quarantine has its credential-bearing attributes gated as admitted telemetry's are,
/// in every attribute list of the payload and in key-value lists nested in an attribute value (TOBS-191) or in a
/// structured log body (TOBS-195).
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

    // ---- TOBS-191: every attribute list, and keys nested in key-value list values ----
    // Each case builds the payload with the official types, gates the expected copy by hand and compares whole
    // messages, so a field the evaluator's trimmed schema does not model (scope name, link ids, bucket counts) is
    // proven to round-trip unchanged beside the gated value.

    [Fact]
    public void Trace_payload_gates_instrumentation_scope_attributes()
    {
        var scope = Scope();
        var payload = new TracesData
        {
            ResourceSpans = { new ResourceSpans { ScopeSpans = { new ScopeSpans { Scope = scope, Spans = { MinimalSpan() } } } } },
        };

        AssertRedactsTo("traces", payload, d => Gate(d.ResourceSpans[0].ScopeSpans[0].Scope.Attributes, "scope.api_key"));
    }

    [Fact]
    public void Log_payload_gates_instrumentation_scope_attributes()
    {
        var payload = new LogsData
        {
            ResourceLogs = { new ResourceLogs { ScopeLogs = { new ScopeLogs { Scope = Scope(), LogRecords = { new LogRecord { TimeUnixNano = 1 } } } } } },
        };

        AssertRedactsTo("logs", payload, d => Gate(d.ResourceLogs[0].ScopeLogs[0].Scope.Attributes, "scope.api_key"));
    }

    [Fact]
    public void Metric_payload_gates_instrumentation_scope_attributes()
    {
        var payload = MetricsPayload(new Metric { Name = "depth", Gauge = new Gauge { DataPoints = { new NumberDataPoint { TimeUnixNano = 1, AsInt = 3 } } } });
        payload.ResourceMetrics[0].ScopeMetrics[0].Scope = Scope();

        AssertRedactsTo("metrics", payload, d => Gate(d.ResourceMetrics[0].ScopeMetrics[0].Scope.Attributes, "scope.api_key"));
    }

    [Fact]
    public void Trace_payload_gates_span_link_attributes()
    {
        var span = MinimalSpan();
        var link = new Span.Types.Link
        {
            TraceId = ByteString.CopyFrom(Enumerable.Repeat((byte)7, 16).ToArray()),
            SpanId = ByteString.CopyFrom(Enumerable.Repeat((byte)9, 8).ToArray()),
            TraceState = "vendor=1",
            Flags = 0x301,
            DroppedAttributesCount = 2,
        };
        link.Attributes.Add(Attr("messaging.password", Secret));
        link.Attributes.Add(Attr("messaging.system", "queue"));
        span.Links.Add(link);
        var payload = new TracesData { ResourceSpans = { new ResourceSpans { ScopeSpans = { new ScopeSpans { Spans = { span } } } } } };

        AssertRedactsTo("traces", payload, d => Gate(d.ResourceSpans[0].ScopeSpans[0].Spans[0].Links[0].Attributes, "messaging.password"));
    }

    [Fact]
    public void Trace_payload_gates_every_span_event_attribute_list()
    {
        var span = MinimalSpan();
        foreach (var name in new[] { "first", "second" })
        {
            var evt = new Span.Types.Event { Name = name, TimeUnixNano = 150, DroppedAttributesCount = 1 };
            evt.Attributes.Add(Attr("auth.token", Secret));
            evt.Attributes.Add(Attr("step", name));
            span.Events.Add(evt);
        }
        var payload = new TracesData { ResourceSpans = { new ResourceSpans { ScopeSpans = { new ScopeSpans { Spans = { span } } } } } };

        AssertRedactsTo("traces", payload, d =>
        {
            foreach (var e in d.ResourceSpans[0].ScopeSpans[0].Spans[0].Events)
                Gate(e.Attributes, "auth.token");
        });
    }

    [Fact]
    public void Metric_payload_gates_histogram_point_and_exemplar_attributes()
    {
        var point = new HistogramDataPoint
        {
            StartTimeUnixNano = 1, TimeUnixNano = 2, Count = 3, Sum = 4.5, Min = 1, Max = 2,
            BucketCounts = { 1, 2, 0 }, ExplicitBounds = { 1.0, 2.0 },
        };
        point.Attributes.Add(Attr("db.password", Secret));
        point.Attributes.Add(Attr("db.system", "postgresql"));
        point.Exemplars.Add(NewExemplar());
        var payload = MetricsPayload(new Metric
        {
            Name = "latency",
            Histogram = new Histogram { AggregationTemporality = AggregationTemporality.Cumulative, DataPoints = { point } },
        });

        AssertRedactsTo("metrics", payload, d =>
        {
            var p = d.ResourceMetrics[0].ScopeMetrics[0].Metrics[0].Histogram.DataPoints[0];
            Gate(p.Attributes, "db.password");
            Gate(p.Exemplars[0].FilteredAttributes, "http.request.header.cookie");
        });
    }

    [Fact]
    public void Metric_payload_gates_exponential_histogram_point_and_exemplar_attributes()
    {
        var point = new ExponentialHistogramDataPoint
        {
            TimeUnixNano = 2, Count = 3, Sum = 4.5, Scale = 2, ZeroCount = 1,
            Positive = new ExponentialHistogramDataPoint.Types.Buckets { Offset = 1, BucketCounts = { 1, 1 } },
        };
        point.Attributes.Add(Attr("x-api-key", Secret));
        point.Attributes.Add(Attr("route", "/a"));
        point.Exemplars.Add(NewExemplar());
        var payload = MetricsPayload(new Metric
        {
            Name = "latency",
            ExponentialHistogram = new ExponentialHistogram { AggregationTemporality = AggregationTemporality.Delta, DataPoints = { point } },
        });

        AssertRedactsTo("metrics", payload, d =>
        {
            var p = d.ResourceMetrics[0].ScopeMetrics[0].Metrics[0].ExponentialHistogram.DataPoints[0];
            Gate(p.Attributes, "x-api-key");
            Gate(p.Exemplars[0].FilteredAttributes, "http.request.header.cookie");
        });
    }

    [Fact]
    public void Metric_payload_gates_summary_point_attributes()
    {
        var point = new SummaryDataPoint
        {
            TimeUnixNano = 2, Count = 3, Sum = 4.5,
            QuantileValues = { new SummaryDataPoint.Types.ValueAtQuantile { Quantile = 0.99, Value = 1.5 } },
        };
        point.Attributes.Add(Attr("client_secret", Secret));
        point.Attributes.Add(Attr("route", "/a"));
        var payload = MetricsPayload(new Metric { Name = "latency", Summary = new Summary { DataPoints = { point } } });

        AssertRedactsTo("metrics", payload, d =>
            Gate(d.ResourceMetrics[0].ScopeMetrics[0].Metrics[0].Summary.DataPoints[0].Attributes, "client_secret"));
    }

    [Fact]
    public void Metric_payload_gates_number_point_exemplars_and_metric_metadata()
    {
        var point = new NumberDataPoint { TimeUnixNano = 2, AsDouble = 1.5 };
        point.Exemplars.Add(NewExemplar());
        var metric = new Metric { Name = "requests", Description = "count", Unit = "1", Sum = new Sum { IsMonotonic = true, DataPoints = { point } } };
        metric.Metadata.Add(Attr("exporter.credential", Secret));
        metric.Metadata.Add(Attr("exporter.name", "otlp"));
        var payload = MetricsPayload(metric);

        AssertRedactsTo("metrics", payload, d =>
        {
            var m = d.ResourceMetrics[0].ScopeMetrics[0].Metrics[0];
            Gate(m.Metadata, "exporter.credential");
            Gate(m.Sum.DataPoints[0].Exemplars[0].FilteredAttributes, "http.request.header.cookie");
        });
    }

    [Fact]
    public void A_sensitive_key_nested_under_a_non_sensitive_one_is_gated_at_any_depth()
    {
        // http.request = { headers = { authorization = secret, accept = json }, retries = [ { password = secret }, 3 ] }
        var headers = new KeyValueList { Values = { Attr("authorization", Secret), Attr("accept", "application/json") } };
        var retry = new KeyValueList { Values = { Attr("password", Secret), Attr("attempt", "1") } };
        var request = new KeyValueList
        {
            Values =
            {
                new KeyValue { Key = "headers", Value = new AnyValue { KvlistValue = headers } },
                new KeyValue
                {
                    Key = "retries",
                    Value = new AnyValue { ArrayValue = new ArrayValue { Values = { new AnyValue { KvlistValue = retry }, new AnyValue { IntValue = 3 } } } },
                },
            },
        };
        var record = new LogRecord { TimeUnixNano = 1 };
        record.Attributes.Add(new KeyValue { Key = "http.request", Value = new AnyValue { KvlistValue = request } });
        var payload = new LogsData { ResourceLogs = { new ResourceLogs { ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } } };

        AssertRedactsTo("logs", payload, d =>
        {
            var gated = d.ResourceLogs[0].ScopeLogs[0].LogRecords[0].Attributes[0].Value.KvlistValue.Values;
            Gate(gated[0].Value.KvlistValue.Values, "authorization");
            Gate(gated[1].Value.ArrayValue.Values[0].KvlistValue.Values, "password");
        });
    }

    [Fact]
    public void A_nested_key_value_list_with_nothing_sensitive_is_kept_byte_for_byte()
    {
        var inner = new KeyValueList { Values = { Attr("accept", "application/json"), Attr("gen_ai.usage.input_tokens", "12") } };
        var record = new LogRecord { TimeUnixNano = 1 };
        record.Attributes.Add(new KeyValue
        {
            Key = "http.request",
            Value = new AnyValue { ArrayValue = new ArrayValue { Values = { new AnyValue { KvlistValue = inner } } } },
        });
        var payload = new LogsData
        {
            ResourceLogs = { new ResourceLogs { ScopeLogs = { new ScopeLogs { Scope = new InstrumentationScope { Name = "lib" }, LogRecords = { record } } } } },
        }.ToByteArray();

        Assert.Same(payload, OtlpRedaction.RedactPayload("logs", payload));
    }

    // ---- TOBS-195: a structured log body ----

    [Fact]
    public void A_key_value_list_log_body_has_its_sensitive_keys_gated_at_any_depth()
    {
        // body = { message = "login", password = secret, request = { headers = [ { cookie = secret, accept = json } ] } }
        var headers = new KeyValueList { Values = { Attr("cookie", Secret), Attr("accept", "application/json") } };
        var request = new KeyValueList
        {
            Values =
            {
                new KeyValue
                {
                    Key = "headers",
                    Value = new AnyValue { ArrayValue = new ArrayValue { Values = { new AnyValue { KvlistValue = headers }, new AnyValue { StringValue = "raw" } } } },
                },
            },
        };
        var body = new KeyValueList
        {
            Values =
            {
                Attr("message", "login"),
                Attr("password", Secret),
                new KeyValue { Key = "request", Value = new AnyValue { KvlistValue = request } },
            },
        };
        var record = new LogRecord
        {
            TimeUnixNano = 1, ObservedTimeUnixNano = 2, SeverityNumber = SeverityNumber.Warn, SeverityText = "WARN",
            Body = new AnyValue { KvlistValue = body }, Flags = 1,
            TraceId = ByteString.CopyFrom(new byte[16]), SpanId = ByteString.CopyFrom(new byte[8]),
        };
        record.Attributes.Add(Attr("user.tier", "gold"));
        var payload = new LogsData { ResourceLogs = { new ResourceLogs { ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } } };

        AssertRedactsTo("logs", payload, d =>
        {
            var gated = d.ResourceLogs[0].ScopeLogs[0].LogRecords[0].Body.KvlistValue.Values;
            Gate(gated, "password");
            Gate(gated[2].Value.KvlistValue.Values[0].Value.ArrayValue.Values[0].KvlistValue.Values, "cookie");
        });
    }

    [Fact]
    public void An_array_log_body_has_the_sensitive_keys_of_its_key_value_lists_gated()
    {
        var first = new KeyValueList { Values = { Attr("api_key", Secret), Attr("step", "1") } };
        var second = new KeyValueList { Values = { Attr("step", "2") } };
        var record = new LogRecord
        {
            TimeUnixNano = 1,
            Body = new AnyValue
            {
                ArrayValue = new ArrayValue
                {
                    Values = { new AnyValue { KvlistValue = first }, new AnyValue { KvlistValue = second }, new AnyValue { IntValue = 7 } },
                },
            },
        };
        var payload = new LogsData { ResourceLogs = { new ResourceLogs { ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } } };

        AssertRedactsTo("logs", payload, d =>
            Gate(d.ResourceLogs[0].ScopeLogs[0].LogRecords[0].Body.ArrayValue.Values[0].KvlistValue.Values, "api_key"));
    }

    [Fact]
    public void A_log_body_with_nothing_sensitive_or_of_another_type_is_kept_byte_for_byte()
    {
        var body = new KeyValueList { Values = { Attr("message", "ok"), Attr("gen_ai.usage.output_tokens", "48") } };
        var structured = new LogRecord { TimeUnixNano = 1, Body = new AnyValue { KvlistValue = body } };
        // A string body is a message, not a key: even one that mentions a credential names nothing to gate.
        var text = new LogRecord { TimeUnixNano = 2, Body = new AnyValue { StringValue = "password reset requested" } };
        var bytes = new LogRecord { TimeUnixNano = 3, Body = new AnyValue { BytesValue = ByteString.CopyFromUtf8("blob") } };
        var payload = new LogsData
        {
            ResourceLogs = { new ResourceLogs { ScopeLogs = { new ScopeLogs { LogRecords = { structured, text, bytes } } } } },
        }.ToByteArray();

        Assert.Same(payload, OtlpRedaction.RedactPayload("logs", payload));
    }

    private static void AssertRedactsTo<T>(string signal, T sent, Action<T> gate) where T : IMessage<T>, new()
    {
        var expected = sent.Clone();
        gate(expected);
        Assert.NotEqual(sent, expected); // the case does gate something

        var redacted = OtlpRedaction.RedactPayload(signal, sent.ToByteArray());

        Assert.DoesNotContain(Secret, System.Text.Encoding.UTF8.GetString(redacted));
        Assert.Equal(expected, new MessageParser<T>(() => new T()).ParseFrom(redacted));
    }

    private static void Gate(IEnumerable<KeyValue> attrs, string key) =>
        attrs.Single(a => a.Key == key).Value = new AnyValue { StringValue = AttributeRedaction.NotCaptured };

    private static InstrumentationScope Scope()
    {
        var scope = new InstrumentationScope { Name = "instrumentation.lib", Version = "1.2.3", DroppedAttributesCount = 1 };
        scope.Attributes.Add(Attr("scope.api_key", Secret));
        scope.Attributes.Add(Attr("scope.owner", "team"));
        return scope;
    }

    private static Span MinimalSpan() => new()
    {
        TraceId = ByteString.CopyFrom(new byte[16]),
        SpanId = ByteString.CopyFrom(new byte[8]),
        Name = "op",
        StartTimeUnixNano = 100,
        EndTimeUnixNano = 200,
    };

    private static Exemplar NewExemplar()
    {
        var exemplar = new Exemplar
        {
            TimeUnixNano = 2, AsDouble = 1.25,
            TraceId = ByteString.CopyFrom(new byte[16]), SpanId = ByteString.CopyFrom(new byte[8]),
        };
        exemplar.FilteredAttributes.Add(Attr("http.request.header.cookie", Secret));
        exemplar.FilteredAttributes.Add(Attr("user.tier", "gold"));
        return exemplar;
    }

    private static MetricsData MetricsPayload(Metric metric) => new()
    {
        ResourceMetrics = { new ResourceMetrics { Resource = new Resource(), ScopeMetrics = { new ScopeMetrics { Metrics = { metric } } } } },
    };

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };

    private static string Value(IEnumerable<KeyValue> attrs, string key) => attrs.Single(a => a.Key == key).Value.StringValue;
}
