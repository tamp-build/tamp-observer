using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Google.Protobuf;
using Npgsql;
using Tamp.Observer.Evaluator.Otlp;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-133, the pure halves: strings no store can hold are replaced while parsing and counted per record, a rejected
/// resource can be cut out of its item as a standalone payload, and write failures are told apart into transient ones
/// (retried for as long as they last) and the rest (counted towards quarantine).
/// </summary>
public sealed class SanitizeAndClassifyTests
{
    // Attribute arguments are stored as UTF-8, which cannot carry an unpaired surrogate, so the cases spell them as
    // {H} (a high surrogate) and {L} (a low surrogate) and the test builds the strings.
    [Theory]
    [InlineData("a\0b", "a\uFFFDb", 1)]
    [InlineData("\0\0", "\uFFFD\uFFFD", 2)]
    [InlineData("x{H}y", "x\uFFFDy", 1)]             // a lone high surrogate
    [InlineData("x{L}", "x\uFFFD", 1)]               // a lone low surrogate
    [InlineData("{L}{H}", "\uFFFD\uFFFD", 2)]       // a pair in the wrong order is two lone halves
    [InlineData("end{H}", "end\uFFFD", 1)]           // a high surrogate cut off at the end
    [InlineData("ok{H}{L}\0", "ok{H}{L}\uFFFD", 1)] // a valid pair is kept
    public void Unstorable_characters_become_the_replacement_character_and_are_counted(string input, string expected, int count)
    {
        var replaced = 0;
        Assert.Equal(Surrogates(expected), TextSanitizer.Clean(Surrogates(input), ref replaced));
        Assert.Equal(count, replaced);
    }

    private static string Surrogates(string s) => s.Replace("{H}", "\uD83D").Replace("{L}", "\uDE00");

    [Theory]
    [InlineData("plain ascii")]
    [InlineData("emoji {H}{L} kept")] // a valid surrogate pair
    [InlineData("")]
    public void A_storable_string_is_returned_as_is(string input)
    {
        var replaced = 0;
        var value = Surrogates(input);
        Assert.Same(value, TextSanitizer.Clean(value, ref replaced));
        Assert.Equal(0, replaced);
    }

    [Fact]
    public void Parsing_sanitizes_every_string_and_counts_per_record()
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr("tamp.project.key", "acme"));
        resource.Attributes.Add(Attr("service.name", "api\0"));
        var dirty = new LogRecord
        {
            TimeUnixNano = 1, SeverityNumber = 9, SeverityText = "IN\0FO",
            Body = new AnyValue { StringValue = "user\0name" },
        };
        dirty.Attributes.Add(Attr("k\0", "v\0\0"));
        var clean = new LogRecord { TimeUnixNano = 2, Body = new AnyValue { StringValue = "fine" } };
        var data = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = resource, ScopeLogs = { new ScopeLogs { LogRecords = { dirty, clean } } } } },
        };

        var parsed = Assert.Single(OtlpParser.Parse("logs", data.ToByteArray()));

        Assert.Equal("api�", parsed.Attributes.Get("service.name"));
        Assert.Equal(1, parsed.SanitizedChars);
        var (first, second) = (parsed.Logs[0], parsed.Logs[1]);
        Assert.Equal(("IN�FO", "user�name"), (first.SeverityText, first.Body));
        Assert.Equal("v��", first.Attributes["k�"]);
        Assert.Equal(5, first.SanitizedChars);
        Assert.Equal(0, second.SanitizedChars);
    }

    [Fact]
    public void Span_and_metric_strings_are_sanitized_too()
    {
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]), SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "GET /\0", Status = new Status { Code = 2, Message = "bo\0om" },
        };
        span.Events.Add(new Span.Types.Event { Name = "exception", Attributes = { Attr("exception.message", "x\0") } });
        var traces = new TracesData { ResourceSpans = { new ResourceSpans { ScopeSpans = { new ScopeSpans { Spans = { span } } } } } };
        var parsedSpan = Assert.Single(Assert.Single(OtlpParser.Parse("traces", traces.ToByteArray())).Spans);
        Assert.Equal(("GET /�", "bo�om", 3), (parsedSpan.Name, parsedSpan.StatusMessage, parsedSpan.SanitizedChars));
        Assert.Equal("x�", Assert.Single(parsedSpan.ExceptionEvents!)["exception.message"]);

        var point = new NumberDataPoint { AsDouble = 1, Attributes = { Attr("q", "\0") } };
        var metrics = new MetricsData
        {
            ResourceMetrics = { new ResourceMetrics { ScopeMetrics = { new ScopeMetrics { Metrics = { new Metric { Name = "m\0", Gauge = new Gauge { DataPoints = { point } } } } } } } },
        };
        var parsedPoint = Assert.Single(Assert.Single(OtlpParser.Parse("metrics", metrics.ToByteArray())).Metrics);
        Assert.Equal(("m�", "�", 2), (parsedPoint.Name, parsedPoint.Attributes["q"], parsedPoint.SanitizedChars));
    }

    [Fact]
    public void A_resource_is_cut_out_as_a_standalone_payload_with_its_original_text_and_unmodelled_fields()
    {
        // schema_url (field 3) is not in the trimmed schema: it travels as an unknown field and must survive.
        var ghost = new ResourceLogs
        {
            Resource = Res("ghost"),
            ScopeLogs = { new ScopeLogs { LogRecords = { new LogRecord { Body = new AnyValue { StringValue = "lost\0?" } } } } },
        };
        var schemaUrl = "https://opentelemetry.io/schemas/1.26.0";
        var withSchema = ResourceLogs.Parser.ParseFrom([.. ghost.ToByteArray(), .. FieldBytes(3, schemaUrl)]);
        var acme = new ResourceLogs
        {
            Resource = Res("acme"),
            ScopeLogs = { new ScopeLogs { LogRecords = { new LogRecord { Body = new AnyValue { StringValue = "kept" } } } } },
        };
        var payload = new LogsData { ResourceLogs = { withSchema, acme } }.ToByteArray();

        var resources = OtlpParser.Parse("logs", payload);
        var standalone = OtlpParser.Standalone("logs", resources[0]);

        Assert.NotNull(standalone);
        var back = LogsData.Parser.ParseFrom(standalone);
        var only = Assert.Single(back.ResourceLogs);
        Assert.Equal("ghost", only.Resource.Attributes.Single(a => a.Key == "tamp.project.key").Value.StringValue);
        // The bytes are what the sender sent, not the sanitized text.
        Assert.Equal("lost\0?", only.ScopeLogs[0].LogRecords[0].Body.StringValue);
        Assert.True(ContainsSequence(standalone, Encoding.UTF8.GetBytes(schemaUrl)));
        Assert.Null(OtlpParser.Standalone("traces", resources[0])); // never under another signal
        Assert.True(OtlpParser.EncodedSize(resources[1]) > 0);
    }

    [Fact]
    public void Transient_failures_are_told_apart_from_ones_the_same_write_hits_again()
    {
        var refused = new NpgsqlException("Failed to connect to 127.0.0.1:1", new SocketException((int)SocketError.ConnectionRefused));
        Assert.True(IngestFailures.IsTransient(refused));
        Assert.True(IngestFailures.IsTransient(new InvalidOperationException("wrapped", refused))); // as an ORM wraps it
        Assert.True(IngestFailures.IsTransient(new TimeoutException()));
        Assert.True(IngestFailures.IsTransient(new HttpRequestException("connection refused")));
        Assert.True(IngestFailures.IsTransient(new TaskCanceledException("the request timed out")));
        Assert.True(IngestFailures.IsTransient(new TransientStoreException("too many parts", new Exception())));
        Assert.True(IngestFailures.IsTransient(new PostgresException("the database system is shutting down", "FATAL", "FATAL", "57P01")));

        // The server answered about the data: the same write fails the same way every time.
        var nul = new PostgresException("unsupported Unicode escape sequence", "ERROR", "ERROR", "22P05");
        Assert.False(IngestFailures.IsTransient(nul));
        Assert.False(IngestFailures.IsTransient(new InvalidOperationException("wrapped", nul)));
        Assert.False(IngestFailures.IsTransient(new InvalidOperationException("a bug")));
        Assert.False(IngestFailures.IsTransient(new IssueWriteConflictException("conflict", new Exception())));

        // The drain itself stopping is not a timeout.
        using var stopping = new CancellationTokenSource();
        stopping.Cancel();
        Assert.False(IngestFailures.IsTransient(new OperationCanceledException(stopping.Token), stopping.Token));
    }

    private static Resource Res(string projectKey)
    {
        var r = new Resource();
        r.Attributes.Add(Attr("tamp.project.key", projectKey));
        r.Attributes.Add(Attr("service.name", "api"));
        return r;
    }

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };

    private static byte[] FieldBytes(int field, string value)
    {
        using var ms = new MemoryStream();
        var output = new CodedOutputStream(ms);
        output.WriteTag(field, WireFormat.WireType.LengthDelimited);
        output.WriteString(value);
        output.Flush();
        return ms.ToArray();
    }

    private static bool ContainsSequence(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;
}
