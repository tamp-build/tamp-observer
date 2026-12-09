using Google.Protobuf;
using Tamp.Observer.Evaluator;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// Pure unit tests for OTLP parsing (no containers): resource-attribute and span extraction, and signal routing.
/// Payloads are built with the official OTLP types (vendored opentelemetry-proto), never the evaluator's own trimmed
/// schema, so a field the trimmed schema gets wrong cannot hide (TOBS-138). Runs in the fast unit lane.
/// </summary>
public sealed class OtlpParserTests
{
    [Fact]
    public void Parses_resource_attributes_and_spans_from_traces()
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, "acme"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "checkout-api"));

        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "GET /checkout",
            Kind = Span.Types.SpanKind.Server,
            StartTimeUnixNano = 100,
            EndTimeUnixNano = 250,
            Status = new Status { Code = Status.Types.StatusCode.Ok },
        };
        var data = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        };

        var resources = OtlpParser.Parse("traces", data.ToByteArray());

        Assert.Single(resources);
        Assert.Equal("acme", resources[0].Attributes.Get(ResourceKeys.ProjectKey));
        Assert.Equal("checkout-api", resources[0].Attributes.Get(ResourceKeys.ServiceName));
        Assert.Single(resources[0].Spans);
        Assert.Equal("GET /checkout", resources[0].Spans[0].Name);
        Assert.Equal(1, resources[0].Spans[0].StatusCode);
        Assert.Empty(resources[0].Logs);
    }

    /// <summary>TOBS-189: a span with no end time, or one that ends before it starts, lasted 0, never a negative
    /// duration; a well-formed span keeps its own.</summary>
    [Theory]
    [InlineData(1_000UL, 1_250UL, 250L)]
    [InlineData(1_000UL, 0UL, 0L)]
    [InlineData(1_000UL, 900UL, 0L)]
    [InlineData(1_000UL, 1_000UL, 0L)]
    public void Span_duration_is_never_negative(ulong start, ulong end, long expected)
    {
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "op",
            StartTimeUnixNano = start,
            EndTimeUnixNano = end,
        };
        var data = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = new Resource(), ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        };

        var parsed = OtlpParser.Parse("traces", data.ToByteArray()).Single().Spans.Single();

        Assert.Equal(expected, parsed.DurationNano);
        Assert.Equal((long)end, parsed.EndUnixNano); // the end time itself is stored as sent
    }

    /// <summary>TOBS-175: a log record's time is <c>time_unix_nano</c> when set, otherwise
    /// <c>observed_time_unix_nano</c> (OTLP), which the trimmed schema used to drop, so a record carrying only its
    /// observed time parsed as Unix time 0. A record with neither has no time (0), for the admit path to fill.</summary>
    [Theory]
    [InlineData(500UL, 700UL, 500L)] // both: the event's own time wins
    [InlineData(0UL, 700UL, 700L)]   // only observed: a log read from a file or stream
    [InlineData(500UL, 0UL, 500L)]   // only time
    [InlineData(0UL, 0UL, 0L)]       // neither: unknown
    public void A_log_record_takes_its_observed_time_when_it_has_no_time(ulong time, ulong observed, long expected)
    {
        var record = new LogRecord
        {
            TimeUnixNano = time, ObservedTimeUnixNano = observed, SeverityNumber = SeverityNumber.Error,
            Body = new AnyValue { StringValue = "boom" },
        };
        var data = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = new Resource(), ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        };

        var log = Assert.Single(Assert.Single(OtlpParser.Parse("logs", data.ToByteArray())).Logs);

        Assert.Equal((long)time, log.TimeUnixNano);
        Assert.Equal((long)observed, log.ObservedTimeUnixNano);
        Assert.Equal(expected, log.EventTimeUnixNano);
    }

    /// <summary>TOBS-193: OTLP times are unsigned 64-bit. A span time past <see cref="long.MaxValue"/> is no real time
    /// and used to turn negative; it reads as 0, unset, like a time never sent, so a span keeps no negative end and
    /// one with no valid start is placed at its received time (TOBS-175).</summary>
    [Theory]
    [InlineData(1_000UL, 9_223_372_036_854_775_808UL, 1_000L, 0L)]
    [InlineData(1_000UL, ulong.MaxValue, 1_000L, 0L)]
    [InlineData(ulong.MaxValue, 2_000UL, 0L, 2_000L)]
    [InlineData(9_223_372_036_854_775_807UL, 9_223_372_036_854_775_807UL, long.MaxValue, long.MaxValue)]
    public void A_span_time_past_the_signed_range_reads_as_unset(ulong start, ulong end, long expectedStart, long expectedEnd)
    {
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "op",
            StartTimeUnixNano = start,
            EndTimeUnixNano = end,
        };
        var data = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = new Resource(), ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        };

        var parsed = OtlpParser.Parse("traces", data.ToByteArray()).Single().Spans.Single();

        Assert.Equal((expectedStart, expectedEnd), (parsed.StartUnixNano, parsed.EndUnixNano));
        Assert.True(parsed.DurationNano >= 0);
    }

    /// <summary>TOBS-193: a log time or observed time past <see cref="long.MaxValue"/> reads as 0, unset, so the
    /// record falls back to its other time, or to its received time when it has neither (TOBS-175).</summary>
    [Theory]
    [InlineData(ulong.MaxValue, 700UL, 0L, 700L, 700L)]
    [InlineData(500UL, 9_223_372_036_854_775_808UL, 500L, 0L, 500L)]
    [InlineData(ulong.MaxValue, ulong.MaxValue, 0L, 0L, 0L)]
    public void A_log_time_past_the_signed_range_reads_as_unset(
        ulong time, ulong observed, long expectedTime, long expectedObserved, long expectedEvent)
    {
        var record = new LogRecord { TimeUnixNano = time, ObservedTimeUnixNano = observed, Body = new AnyValue { StringValue = "x" } };
        var data = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = new Resource(), ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        };

        var log = Assert.Single(Assert.Single(OtlpParser.Parse("logs", data.ToByteArray())).Logs);

        Assert.Equal((expectedTime, expectedObserved, expectedEvent), (log.TimeUnixNano, log.ObservedTimeUnixNano, log.EventTimeUnixNano));
    }

    [Theory]
    [InlineData(0UL, 0L)]
    [InlineData(1UL, 1L)]
    [InlineData(9_223_372_036_854_775_807UL, long.MaxValue)]
    [InlineData(9_223_372_036_854_775_808UL, 0L)]
    [InlineData(ulong.MaxValue, 0L)]
    public void An_otlp_time_maps_to_signed_nanoseconds_or_unset(ulong sent, long expected) =>
        Assert.Equal(expected, OtlpParser.UnixNano(sent));

    /// <summary>TOBS-195: the admit path keeps a log body only when it is a string, and attributes only with string
    /// values. A structured body, and a key-value list attribute, are not carried into what is admitted, so a
    /// sensitive key nested in either never reaches stored telemetry; only the quarantine payload keeps them, and
    /// that is gated (<see cref="OtlpRedaction"/>).</summary>
    [Fact]
    public void A_structured_log_body_and_a_key_value_list_attribute_are_not_admitted()
    {
        var nested = new KeyValueList { Values = { Attr("authorization", "Bearer secret"), Attr("accept", "json") } };
        var record = new LogRecord { TimeUnixNano = 1, Body = new AnyValue { KvlistValue = nested } };
        record.Attributes.Add(new KeyValue { Key = "http.request", Value = new AnyValue { KvlistValue = nested } });
        record.Attributes.Add(Attr("user.tier", "gold"));
        var data = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = new Resource(), ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        };

        var log = Assert.Single(Assert.Single(OtlpParser.Parse("logs", data.ToByteArray())).Logs);

        Assert.Null(log.Body);
        Assert.Equal(new Dictionary<string, string> { ["user.tier"] = "gold" }, log.Attributes);
    }

    [Fact]
    public void Unknown_signal_returns_empty()
    {
        Assert.Empty(OtlpParser.Parse("something-else", [1, 2, 3]));
    }

    private static KeyValue Attr(string key, string value) =>
        new() { Key = key, Value = new AnyValue { StringValue = value } };
}
