using Google.Protobuf;
using Tamp.Observer.Domain;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-213: with the credential scan on, the records the admit path stores and the bytes kept for quarantine have
/// credential-shaped text masked in log bodies and string attribute values, marked with how many substrings were
/// masked; with it off (the default) nothing changes. Fast lane; the stored result is covered by
/// <see cref="CredentialScanIngestTests"/>.
/// </summary>
public sealed class CredentialMaskingTests
{
    private const string M = AttributeRedaction.NotCaptured;
    private const string Jwt =
        "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";

    private static readonly CredentialScan On = new(enabled: true);

    private static ParsedLog Log(string body, Dictionary<string, string>? attributes = null) =>
        new(1, 17, "ERROR", body, null, null, attributes ?? new Dictionary<string, string>(StringComparer.Ordinal));

    [Fact]
    public void With_the_scan_off_every_record_is_returned_as_it_is()
    {
        var log = Log($"login with {Jwt}", new() { ["url"] = "postgres://a:b@h/db" });
        var span = new ParsedSpan("t", "s", null, "op", 1, 1, 2, 2, null, new Dictionary<string, string> { ["note"] = "password=x" });
        var point = new ParsedMetricPoint("m", 1, 1, new Dictionary<string, string> { ["note"] = "password=x" });

        Assert.Same(log, CredentialMasking.Apply(CredentialScan.Off, log));
        Assert.Same(span, CredentialMasking.Apply(CredentialScan.Off, span));
        Assert.Same(point, CredentialMasking.Apply(CredentialScan.Off, point));
    }

    [Fact]
    public void A_log_body_and_its_attribute_values_are_masked_and_marked()
    {
        var log = Log($"login failed with {Jwt} for bob", new()
        {
            ["db.url"] = "postgres://app:s3cr3t@db/app",
            ["db.password"] = "hunter2", // gated whole when stored; not scanned here
            ["user"] = "bob",
        });

        var masked = CredentialMasking.Apply(On, log);

        Assert.Equal($"login failed with {M} for bob", masked.Body);
        Assert.Equal($"postgres://{M}@db/app", masked.Attributes["db.url"]);
        Assert.Equal("hunter2", masked.Attributes["db.password"]);
        Assert.Equal("bob", masked.Attributes["user"]);
        Assert.Equal("2", masked.Attributes[ResourceKeys.MaskedValues]);
        Assert.False(masked.Attributes.ContainsKey(ResourceKeys.UnscannedChars));
        Assert.Equal(("bob", false), (log.Attributes["user"], log.Attributes.ContainsKey(ResourceKeys.MaskedValues)));
    }

    [Fact]
    public void A_record_with_nothing_to_mask_is_returned_as_it_is()
    {
        var log = Log("order 3f2504e0-4f89-11d3-9a0c-0305e82c3301 shipped", new() { ["sha"] = "9f86d081884c7d659a2f" });

        Assert.Same(log, CredentialMasking.Apply(On, log));
    }

    [Fact]
    public void An_error_log_forms_its_issue_from_the_masked_body()
    {
        var masked = CredentialMasking.Apply(On, Log("token refresh failed: refresh_token=r-123abc"));

        var key = IssueGrouping.ForLog(masked);

        Assert.DoesNotContain("r-123abc", key.Title);
        Assert.DoesNotContain("r-123abc", key.GroupingKey);
    }

    [Fact]
    public void A_promoted_exception_message_is_masked_on_the_span()
    {
        var events = new List<IReadOnlyDictionary<string, string>>
        {
            new Dictionary<string, string>
            {
                [ResourceKeys.ExceptionType] = "System.Net.Http.HttpRequestException",
                [ResourceKeys.ExceptionMessage] = $"401 for Authorization: Bearer {Jwt}",
            },
        };
        var span = new ParsedSpan("t", "s", null, "op", 1, 1, 2, 2, null, new Dictionary<string, string>(), events);

        var masked = CredentialMasking.Apply(On, ExceptionEventPromotion.Promote(span));

        Assert.Equal($"401 for Authorization: Bearer {M}", masked.Attributes[ResourceKeys.ExceptionMessage]);
        Assert.Equal("1", masked.Attributes[ResourceKeys.MaskedValues]);
    }

    [Fact]
    public void A_metric_point_attribute_is_masked_and_a_value_past_the_cap_is_counted()
    {
        var scan = new CredentialScan(enabled: true, maxChars: CredentialScan.MinMaxChars);
        var longValue = new string('x', CredentialScan.MinMaxChars + 10);
        var point = new ParsedMetricPoint("m", 1, 1, new Dictionary<string, string>
        {
            ["peer"] = "AKIAIOSFODNN7EXAMPLE",
            ["blob"] = longValue,
        });

        var masked = CredentialMasking.Apply(scan, point);

        Assert.Equal(M, masked.Attributes["peer"]);
        Assert.Same(longValue, masked.Attributes["blob"]);
        Assert.Equal("1", masked.Attributes[ResourceKeys.MaskedValues]);
        Assert.Equal("10", masked.Attributes[ResourceKeys.UnscannedChars]);
    }

    // ----- The bytes kept for quarantine -----

    [Fact]
    public void A_quarantined_payload_has_its_string_body_and_string_values_masked_at_any_depth()
    {
        var nested = new KeyValueList();
        nested.Values.Add(Attr("dsn", "redis://:pw@cache:6379"));
        var array = new ArrayValue();
        array.Values.Add(new AnyValue { StringValue = $"jwt {Jwt}" });
        var record = new LogRecord { TimeUnixNano = 1, Body = new AnyValue { StringValue = $"sent password=hunter2 to {Jwt}" } };
        record.Attributes.Add(new KeyValue { Key = "config", Value = new AnyValue { KvlistValue = nested } });
        record.Attributes.Add(new KeyValue { Key = "tokens.seen", Value = new AnyValue { ArrayValue = array } });
        record.Attributes.Add(Attr("db.password", "hunter2"));
        var resource = new Resource();
        resource.Attributes.Add(Attr("host.note", "key AKIAIOSFODNN7EXAMPLE"));
        var payload = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = resource, ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        }.ToByteArray();

        var redacted = OtlpRedaction.RedactPayload("logs", payload, On);

        var rl = LogsData.Parser.ParseFrom(redacted).ResourceLogs.Single();
        var kept = rl.ScopeLogs.Single().LogRecords.Single();
        Assert.Equal($"sent password={M} to {M}", kept.Body.StringValue);
        Assert.Equal($"redis://{M}@cache:6379", kept.Attributes.Single(a => a.Key == "config").Value.KvlistValue.Values.Single().Value.StringValue);
        Assert.Equal($"jwt {M}", kept.Attributes.Single(a => a.Key == "tokens.seen").Value.ArrayValue.Values.Single().StringValue);
        Assert.Equal(M, kept.Attributes.Single(a => a.Key == "db.password").Value.StringValue);
        Assert.Equal($"key {M}", rl.Resource.Attributes.Single().Value.StringValue);
        var text = System.Text.Encoding.UTF8.GetString(redacted);
        Assert.DoesNotContain(Jwt, text);
        Assert.DoesNotContain("hunter2", text);
    }

    [Fact]
    public void A_quarantined_payload_keeps_its_bytes_with_the_scan_off_or_nothing_to_mask()
    {
        var withCredential = Logs($"sent {Jwt}");
        var ordinary = Logs("order shipped");

        Assert.Same(withCredential, OtlpRedaction.RedactPayload("logs", withCredential));
        Assert.Same(withCredential, OtlpRedaction.RedactPayload("logs", withCredential, CredentialScan.Off));
        Assert.Same(ordinary, OtlpRedaction.RedactPayload("logs", ordinary, On));
    }

    [Fact]
    public void A_quarantined_trace_has_its_span_event_values_masked()
    {
        var span = new Span { TraceId = ByteString.CopyFrom(new byte[16]), SpanId = ByteString.CopyFrom(new byte[8]), Name = "GET" };
        var evt = new Span.Types.Event { Name = "exception" };
        evt.Attributes.Add(Attr("exception.message", $"denied: Bearer {Jwt}"));
        span.Events.Add(evt);
        var payload = new TracesData
        {
            ResourceSpans = { new ResourceSpans { ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        }.ToByteArray();

        var kept = TracesData.Parser.ParseFrom(OtlpRedaction.RedactPayload("traces", payload, On));

        Assert.Equal($"denied: Bearer {M}",
            kept.ResourceSpans.Single().ScopeSpans.Single().Spans.Single().Events.Single().Attributes.Single().Value.StringValue);
    }

    private static byte[] Logs(string body) => new LogsData
    {
        ResourceLogs =
        {
            new ResourceLogs
            {
                ScopeLogs = { new ScopeLogs { LogRecords = { new LogRecord { TimeUnixNano = 1, Body = new AnyValue { StringValue = body } } } } },
            },
        },
    }.ToByteArray();

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };
}
