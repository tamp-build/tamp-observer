using System.Text.Json;
using Tamp.Observer.Api;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// ClientTelemetry re-shapes a browser telemetry batch into OTLP/JSON logs so it rides the normal
/// collector, evaluator and store path. If the shape drifts the collector rejects or silently drops the batch,
/// and browser errors simply stop arriving. These pin the OTLP fields the pipeline keys on: resource attributes
/// (project, service, environment), severity, timestamps in nanoseconds, and the per-event attributes.
/// </summary>
public sealed class ClientTelemetryTests
{
    private static JsonElement Build(ClientTelemetryRequest body) =>
        JsonDocument.Parse(ClientTelemetry.BuildOtlpLogs("proj-key", "web-svc", "staging", body)).RootElement;

    private static JsonElement Records(JsonElement doc) =>
        doc.GetProperty("resourceLogs")[0].GetProperty("scopeLogs")[0].GetProperty("logRecords");

    private static Dictionary<string, string> Attrs(JsonElement withAttributes) =>
        withAttributes.GetProperty("attributes").EnumerateArray().ToDictionary(
            a => a.GetProperty("key").GetString()!,
            a => a.GetProperty("value").GetProperty("stringValue").GetString()!);

    [Fact]
    public void Resource_carries_project_service_and_environment_and_scope_names_the_web_sdk()
    {
        var doc = Build(new ClientTelemetryRequest(null, null, []));
        var resourceLogs = doc.GetProperty("resourceLogs")[0];

        Assert.Equal(new Dictionary<string, string>
        {
            ["tamp.project.key"] = "proj-key",
            ["service.name"] = "web-svc",
            ["deployment.environment"] = "staging",
        }, Attrs(resourceLogs.GetProperty("resource")));
        Assert.Equal("tamp-observer-web", resourceLogs.GetProperty("scopeLogs")[0].GetProperty("scope").GetProperty("name").GetString());
        Assert.Equal(0, Records(doc).GetArrayLength());
    }

    [Fact]
    public void Each_event_becomes_a_log_record_with_every_present_attribute()
    {
        var body = new ClientTelemetryRequest(
            SessionId: "sess-1",
            UserAgent: "UA/1.0",
            Events:
            [
                new ClientEvent("fetch", "error", "GET /api failed", "https://app/x", 503, "Error: x\n    at f (https://app/a.js:1:2)", 1_700_000_000_123),
            ]);

        var record = Records(Build(body))[0];

        Assert.Equal("GET /api failed", record.GetProperty("body").GetProperty("stringValue").GetString());
        Assert.Equal(new Dictionary<string, string>
        {
            ["tamp.session.id"] = "sess-1",
            ["client.kind"] = "fetch",
            ["url.full"] = "https://app/x",
            ["http.response.status_code"] = "503",
            ["exception.stacktrace"] = "Error: x\n    at f (https://app/a.js:1:2)",
            ["user_agent.original"] = "UA/1.0",
        }, Attrs(record));
    }

    [Fact]
    public void Absent_optional_fields_produce_no_attribute_at_all()
    {
        // An empty-string attribute would still be stored and indexed; it must be omitted instead.
        var body = new ClientTelemetryRequest("", null, [new ClientEvent(null, null, "m", "", null, null, 1)]);

        Assert.Empty(Attrs(Records(Build(body))[0]));
    }

    [Fact]
    public void Timestamp_is_milliseconds_scaled_to_nanoseconds_as_a_string()
    {
        // OTLP/JSON carries int64 as a string; a number would lose precision past 2^53 in some parsers.
        var body = new ClientTelemetryRequest(null, null, [new ClientEvent(null, null, "m", null, null, null, 1_700_000_000_123)]);

        var ts = Records(Build(body))[0].GetProperty("timeUnixNano");

        Assert.Equal(JsonValueKind.String, ts.ValueKind);
        Assert.Equal("1700000000123000000", ts.GetString());
    }

    [Fact]
    public void A_missing_timestamp_falls_back_to_now()
    {
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        var body = new ClientTelemetryRequest(null, null, [new ClientEvent(null, null, "m", null, null, null, null)]);

        var ts = long.Parse(Records(Build(body))[0].GetProperty("timeUnixNano").GetString()!, System.Globalization.CultureInfo.InvariantCulture);

        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        Assert.InRange(ts, before, after);
    }

    [Theory]
    [InlineData("warn", 13, "WARN")]
    [InlineData("WARN", 13, "WARN")]
    [InlineData("error", 17, "ERROR")]
    [InlineData(null, 17, "ERROR")]
    [InlineData("info", 17, "ERROR")]
    public void Warn_maps_to_OTLP_WARN_and_everything_else_to_ERROR(string? level, int number, string text)
    {
        var body = new ClientTelemetryRequest(null, null, [new ClientEvent(null, level, "m", null, null, null, 1)]);

        var record = Records(Build(body))[0];

        Assert.Equal(number, record.GetProperty("severityNumber").GetInt32());
        Assert.Equal(text, record.GetProperty("severityText").GetString());
    }

    [Fact]
    public void A_null_event_list_or_message_from_a_sloppy_client_does_not_throw()
    {
        // The request binds from browser JSON, so nullability annotations are not a guarantee.
        var noEvents = Build(new ClientTelemetryRequest(null, null, null!));
        var noMessage = Build(new ClientTelemetryRequest(null, null, [new ClientEvent(null, null, null!, null, null, null, 1)]));

        Assert.Equal(0, Records(noEvents).GetArrayLength());
        Assert.Equal("", Records(noMessage)[0].GetProperty("body").GetProperty("stringValue").GetString());
    }
}
