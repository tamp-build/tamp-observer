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
/// masked; with it off (the default) nothing changes. TOBS-227: span names, span status messages, span event names and
/// resource attribute values are scanned too, except the resource identity keys entities are resolved from. Fast lane; the stored result is covered by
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

    // ----- Span fields and resources (TOBS-227) -----

    private const string OtherJwt =
        "eyJhbGciOiJSUzI1NiIsImtpZCI6IjEifQ.eyJzdWIiOiJhbGljZSJ9.c2lnbmF0dXJlLW9mLWFub3RoZXItdG9rZW4";

    private static ParsedSpan SpanOf(
        string name, string? statusMessage = null, Dictionary<string, string>? attributes = null,
        IReadOnlyList<IReadOnlyDictionary<string, string>>? events = null) =>
        new("t", "s", null, name, 1, 1, 2, 2, statusMessage,
            attributes ?? new Dictionary<string, string>(StringComparer.Ordinal), events);

    private static ParsedResource ResourceOf(
        Dictionary<string, string> attributes, IReadOnlyList<ParsedSpan>? spans = null,
        IReadOnlyList<ParsedLog>? logs = null, IReadOnlyList<ParsedMetricPoint>? metrics = null) =>
        new(new ResourceAttributes(attributes), spans ?? [], logs ?? [], metrics ?? []);

    [Fact]
    public void A_span_name_is_masked_and_marked()
    {
        var masked = CredentialMasking.Apply(On, SpanOf($"GET /reset/{Jwt}"));

        Assert.Equal($"GET /reset/{M}", masked.Name);
        Assert.Equal("1", masked.Attributes[ResourceKeys.MaskedValues]);
    }

    [Fact]
    public void A_span_status_message_is_masked_and_marked()
    {
        var masked = CredentialMasking.Apply(On, SpanOf("GET /login", $"upstream refused Authorization: Bearer {Jwt}"));

        Assert.Equal("GET /login", masked.Name);
        Assert.Equal($"upstream refused Authorization: Bearer {M}", masked.StatusMessage);
        Assert.Equal("1", masked.Attributes[ResourceKeys.MaskedValues]);
    }

    [Fact]
    public void A_span_with_nothing_to_mask_in_its_name_or_status_is_returned_as_it_is()
    {
        var span = SpanOf("GET /orders/{id}", "timeout after 30s");

        Assert.Same(span, CredentialMasking.Apply(On, span));
    }

    [Fact]
    public void Exception_event_values_are_masked_and_a_promoted_one_is_counted_once()
    {
        var events = new List<IReadOnlyDictionary<string, string>>
        {
            new Dictionary<string, string> { [ResourceKeys.ExceptionMessage] = $"first try {Jwt}" },
            new Dictionary<string, string> { [ResourceKeys.ExceptionMessage] = $"retry with {OtherJwt}" },
        };

        var masked = CredentialMasking.Apply(On, ExceptionEventPromotion.Promote(SpanOf("op", events: events)));

        Assert.Equal($"retry with {M}", masked.Attributes[ResourceKeys.ExceptionMessage]);
        Assert.Equal($"first try {M}", masked.ExceptionEvents![0][ResourceKeys.ExceptionMessage]);
        Assert.Equal($"retry with {M}", masked.ExceptionEvents[1][ResourceKeys.ExceptionMessage]);
        // Only what is stored is counted: the promoted message, not the events it came from.
        Assert.Equal("1", masked.Attributes[ResourceKeys.MaskedValues]);
        Assert.Equal($"first try {Jwt}", events[0][ResourceKeys.ExceptionMessage]);
    }

    [Fact]
    public void Exception_events_that_were_not_promoted_are_masked_without_marking_the_span()
    {
        var events = new List<IReadOnlyDictionary<string, string>>
        {
            new Dictionary<string, string> { [ResourceKeys.ExceptionMessage] = $"denied {Jwt}" },
        };
        // The span's own exception attributes win, so the event is not promoted and is not stored.
        var span = SpanOf("op", attributes: new() { [ResourceKeys.ExceptionType] = "System.TimeoutException" }, events: events);

        var masked = CredentialMasking.Apply(On, ExceptionEventPromotion.Promote(span));

        Assert.Equal($"denied {M}", masked.ExceptionEvents!.Single()[ResourceKeys.ExceptionMessage]);
        Assert.False(masked.Attributes.ContainsKey(ResourceKeys.MaskedValues));
    }

    [Fact]
    public void A_span_issue_is_titled_and_grouped_without_the_token_in_its_name_status_or_exception_message()
    {
        ParsedSpan Failing(string jwt) => ExceptionEventPromotion.Promote(SpanOf(
            $"POST /token/{jwt}",
            $"upstream rejected Bearer {jwt}",
            events: [new Dictionary<string, string> { [ResourceKeys.ExceptionMessage] = $"401 for {jwt}" }]));

        var first = CredentialMasking.Apply(On, Failing(Jwt));
        var second = CredentialMasking.Apply(On, Failing(OtherJwt));
        var a = IssueGrouping.ForSpan(first);
        var b = IssueGrouping.ForSpan(second);

        Assert.DoesNotContain(Jwt, a.Title);
        Assert.DoesNotContain(Jwt, a.GroupingKey);
        Assert.DoesNotContain(Jwt, first.Attributes[ResourceKeys.ExceptionMessage]);
        Assert.Equal(a.GroupingKey, b.GroupingKey);
        Assert.Equal(a.Fingerprint(Guid.Empty), b.Fingerprint(Guid.Empty));
        // Unmasked, the two occurrences are two Issues: the fingerprint depended on the token.
        Assert.NotEqual(IssueGrouping.ForSpan(Failing(Jwt)).GroupingKey, IssueGrouping.ForSpan(Failing(OtherJwt)).GroupingKey);
    }

    [Fact]
    public void Resource_values_are_masked_except_the_identity_keys_and_every_record_is_marked()
    {
        var identity = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ResourceKeys.ProjectKey] = $"acme-{Jwt}",
            [ResourceKeys.ServiceName] = $"api-{Jwt}",
            [ResourceKeys.ServiceNamespace] = "AKIAIOSFODNN7EXAMPLE",
            [ResourceKeys.ServiceVersion] = "1.0.0-AKIAIOSFODNN7EXAMPLE",
            [ResourceKeys.DeploymentEnvironment] = "password=prod",
            [ResourceKeys.ServiceInstanceId] = "redis://u:p@host",
        };
        var attributes = new Dictionary<string, string>(identity, StringComparer.Ordinal)
        {
            ["process.command_line"] = "app --password=hunter2",
            ["host.name"] = "web-1",
        };
        var log = Log("plain");
        var span = SpanOf("op", attributes: new() { ["note"] = $"with {Jwt}" });
        var point = new ParsedMetricPoint("m", 1, 1, new Dictionary<string, string>());

        var masked = CredentialMasking.Apply(On, ResourceOf(attributes, [span], [log], [point]));

        foreach (var (key, value) in identity)
            Assert.Equal(value, masked.Attributes.Get(key));
        Assert.Equal($"app --password={M}", masked.Attributes.Get("process.command_line"));
        Assert.Equal("web-1", masked.Attributes.Get("host.name"));
        // The resource's one mask counts on every record under it, beside the record's own.
        Assert.Equal("2", masked.Spans.Single().Attributes[ResourceKeys.MaskedValues]);
        Assert.Equal("1", masked.Logs.Single().Attributes[ResourceKeys.MaskedValues]);
        Assert.Equal("1", masked.Metrics.Single().Attributes[ResourceKeys.MaskedValues]);
        Assert.Equal("plain", masked.Logs.Single().Body);
    }

    [Fact]
    public void A_resource_with_nothing_to_mask_keeps_its_records()
    {
        var log = Log("plain");
        var resource = ResourceOf(new() { [ResourceKeys.ServiceName] = "api", ["host.name"] = "web-1" }, logs: [log]);

        var masked = CredentialMasking.Apply(On, resource);

        Assert.Same(resource.Attributes, masked.Attributes);
        Assert.Same(log, masked.Logs.Single());
    }

    [Fact]
    public void With_the_scan_off_a_resource_is_returned_as_it_is()
    {
        var span = SpanOf($"GET /reset/{Jwt}", $"denied {Jwt}");
        var resource = ResourceOf(new() { ["process.command_line"] = "app --password=hunter2" }, [span]);

        Assert.Same(resource, CredentialMasking.Apply(CredentialScan.Off, resource));
        Assert.Same(span, CredentialMasking.Apply(CredentialScan.Off, span));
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

    [Fact]
    public void A_quarantined_trace_has_its_span_name_status_message_and_event_name_masked()
    {
        var kept = TracesData.Parser.ParseFrom(OtlpRedaction.RedactPayload("traces", Traces(), On));

        var span = kept.ResourceSpans.Single().ScopeSpans.Single().Spans.Single();
        Assert.Equal($"GET /reset/{M}", span.Name);
        Assert.Equal($"denied Bearer {M}", span.Status.Message);
        Assert.Equal(Status.Types.StatusCode.Error, span.Status.Code);
        Assert.Equal($"retry {M}", span.Events.Single().Name);
        Assert.DoesNotContain(Jwt, System.Text.Encoding.UTF8.GetString(OtlpRedaction.RedactPayload("traces", Traces(), On)));
    }

    [Fact]
    public void A_quarantined_resource_keeps_its_identity_values_and_masks_the_rest()
    {
        var kept = TracesData.Parser.ParseFrom(OtlpRedaction.RedactPayload("traces", Traces(), On));

        var attributes = kept.ResourceSpans.Single().Resource.Attributes.ToDictionary(a => a.Key, a => a.Value.StringValue);
        Assert.Equal($"acme-{OtherJwt}", attributes[ResourceKeys.ProjectKey]);
        Assert.Equal("1.0.0-AKIAIOSFODNN7EXAMPLE", attributes[ResourceKeys.ServiceVersion]);
        Assert.Equal($"app --password={M}", attributes["process.command_line"]);
    }

    [Fact]
    public void A_quarantined_trace_keeps_its_bytes_with_the_scan_off()
    {
        var payload = Traces();

        Assert.Same(payload, OtlpRedaction.RedactPayload("traces", payload));
        Assert.Same(payload, OtlpRedaction.RedactPayload("traces", payload, CredentialScan.Off));
    }

    private static byte[] Traces()
    {
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = $"GET /reset/{Jwt}",
            Status = new Status { Code = Status.Types.StatusCode.Error, Message = $"denied Bearer {Jwt}" },
        };
        span.Events.Add(new Span.Types.Event { Name = $"retry {Jwt}" });
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, $"acme-{OtherJwt}"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "1.0.0-AKIAIOSFODNN7EXAMPLE"));
        resource.Attributes.Add(Attr("process.command_line", "app --password=hunter2"));
        return new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        }.ToByteArray();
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
