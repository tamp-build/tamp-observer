using Google.Protobuf;
using Tamp.Observer.Evaluator;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-91: an exception recorded the OTel way, as a span event named <c>exception</c>, is read off the OTLP bytes
/// and promoted onto the span's <c>exception.*</c> attributes, so it reaches the admit path in exactly the shape of
/// the attribute form. Pure unit tests over real OTLP bytes (no containers).
/// </summary>
public sealed class ExceptionEventPromotionTests
{
    private const string Type = "System.InvalidOperationException";
    private const string Message = "the cart is empty";
    private const string Stack = "System.InvalidOperationException: the cart is empty\n   at Shop.Cart.Checkout() in Cart.cs:line 42";

    [Fact]
    public void Exception_events_are_parsed_and_other_events_are_not()
    {
        var span = ErrorSpan();
        span.Events.Add(Event("retry", ("attempt", "1")));
        span.Events.Add(Event("exception", ("exception.type", Type), ("exception.message", Message)));

        var parsed = ParseSingle(span);

        var only = Assert.Single(parsed.ExceptionEvents!);
        Assert.Equal(Type, only["exception.type"]);
        Assert.Equal(Message, only["exception.message"]);
    }

    [Fact]
    public void A_span_without_events_parses_with_no_exception_events_and_promotes_to_itself()
    {
        var parsed = ParseSingle(ErrorSpan());

        Assert.Null(parsed.ExceptionEvents);
        Assert.Same(parsed, ExceptionEventPromotion.Promote(parsed));
    }

    [Fact]
    public void An_event_only_exception_is_promoted_to_the_same_attributes_as_the_attribute_form()
    {
        var eventForm = ErrorSpan();
        eventForm.Events.Add(Event("exception",
            ("exception.type", Type), ("exception.message", Message), ("exception.stacktrace", Stack)));
        eventForm.Attributes.Add(Attr("http.route", "/checkout"));

        var attributeForm = ErrorSpan();
        attributeForm.Attributes.Add(Attr("exception.type", Type));
        attributeForm.Attributes.Add(Attr("exception.message", Message));
        attributeForm.Attributes.Add(Attr("exception.stacktrace", Stack));
        attributeForm.Attributes.Add(Attr("http.route", "/checkout"));

        var promoted = ExceptionEventPromotion.Promote(ParseSingle(eventForm));
        var plain = ExceptionEventPromotion.Promote(ParseSingle(attributeForm));

        Assert.Equal(Type, promoted.Attributes["exception.type"]);
        Assert.Equal(Message, promoted.Attributes["exception.message"]);
        Assert.Equal(Stack, promoted.Attributes["exception.stacktrace"]);
        // The span's own attributes are kept alongside the promoted ones.
        Assert.Equal("/checkout", promoted.Attributes["http.route"]);
        Assert.Equal(
            plain.Attributes.OrderBy(kv => kv.Key, StringComparer.Ordinal),
            promoted.Attributes.OrderBy(kv => kv.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void Attributes_on_the_span_win_over_an_exception_event()
    {
        var span = ErrorSpan();
        span.Attributes.Add(Attr("exception.type", "AttributeError"));
        span.Attributes.Add(Attr("exception.message", "from the attribute"));
        span.Events.Add(Event("exception",
            ("exception.type", "EventError"), ("exception.message", "from the event"), ("exception.stacktrace", "at Event()")));

        var parsed = ParseSingle(span);
        var promoted = ExceptionEventPromotion.Promote(parsed);

        Assert.Same(parsed, promoted);
        Assert.Equal("AttributeError", promoted.Attributes["exception.type"]);
        Assert.Equal("from the attribute", promoted.Attributes["exception.message"]);
        // The event's stack is never stitched onto the attribute form's exception.
        Assert.False(promoted.Attributes.ContainsKey("exception.stacktrace"));
    }

    [Theory]
    [InlineData("exception.type")]
    [InlineData("exception.message")]
    [InlineData("exception.stacktrace")]
    public void Any_one_exception_attribute_on_the_span_blocks_promotion(string key)
    {
        var span = ErrorSpan();
        span.Attributes.Add(Attr(key, "from the attribute"));
        span.Events.Add(Event("exception", ("exception.type", "EventError"), ("exception.message", "from the event")));

        var parsed = ParseSingle(span);

        Assert.Same(parsed, ExceptionEventPromotion.Promote(parsed));
    }

    [Fact]
    public void The_last_exception_event_is_the_one_promoted()
    {
        var span = ErrorSpan();
        span.Events.Add(Event("exception",
            ("exception.type", "System.TimeoutException"), ("exception.message", "first attempt"), ("exception.stacktrace", "at First()")));
        span.Events.Add(Event("exception",
            ("exception.type", Type), ("exception.message", Message), ("exception.stacktrace", Stack)));

        var promoted = ExceptionEventPromotion.Promote(ParseSingle(span));

        Assert.Equal(Type, promoted.Attributes["exception.type"]);
        Assert.Equal(Message, promoted.Attributes["exception.message"]);
        Assert.Equal(Stack, promoted.Attributes["exception.stacktrace"]);
    }

    [Fact]
    public void An_exception_event_naming_neither_type_nor_message_is_skipped()
    {
        var span = ErrorSpan();
        span.Events.Add(Event("exception", ("exception.type", Type), ("exception.message", Message)));
        span.Events.Add(Event("exception", ("exception.stacktrace", "at Orphan()")));

        var promoted = ExceptionEventPromotion.Promote(ParseSingle(span));

        Assert.Equal(Type, promoted.Attributes["exception.type"]);
        Assert.Equal(Message, promoted.Attributes["exception.message"]);
        Assert.False(promoted.Attributes.ContainsKey("exception.stacktrace"));
    }

    [Fact]
    public void A_message_only_event_promotes_the_message_and_leaves_the_type_absent()
    {
        var span = ErrorSpan();
        span.Events.Add(Event("exception", ("exception.message", Message)));

        var promoted = ExceptionEventPromotion.Promote(ParseSingle(span));

        Assert.Equal(Message, promoted.Attributes["exception.message"]);
        Assert.False(promoted.Attributes.ContainsKey("exception.type"));
    }

    private static Span ErrorSpan() => new()
    {
        TraceId = ByteString.CopyFrom(new byte[16]),
        SpanId = ByteString.CopyFrom(new byte[8]),
        Name = "POST /checkout",
        Kind = Span.Types.SpanKind.Server,
        StartTimeUnixNano = 1000,
        EndTimeUnixNano = 1100,
        Status = new Status { Code = Status.Types.StatusCode.Error, Message = Message },
    };

    private static ParsedSpan ParseSingle(Span span)
    {
        var data = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = new Resource(), ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        };
        return Assert.Single(Assert.Single(OtlpParser.Parse("traces", data.ToByteArray())).Spans);
    }

    private static Span.Types.Event Event(string name, params (string Key, string Value)[] attributes)
    {
        var e = new Span.Types.Event { Name = name, TimeUnixNano = 1050 };
        foreach (var (key, value) in attributes)
            e.Attributes.Add(Attr(key, value));
        return e;
    }

    private static KeyValue Attr(string key, string value) =>
        new() { Key = key, Value = new AnyValue { StringValue = value } };
}
