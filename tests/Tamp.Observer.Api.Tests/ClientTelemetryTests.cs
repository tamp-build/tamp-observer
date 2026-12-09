using System.Text.Json;
using Tamp.Observer.Api;
using Tamp.Observer.Domain;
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
    private static readonly ClientIdentity Defaults = new("web-svc", "staging", null);

    private static JsonElement Build(ClientTelemetryRequest body, ClientIdentity? identity = null) =>
        JsonDocument.Parse(ClientTelemetry.BuildOtlpLogs("proj-key", identity ?? Defaults, body)).RootElement;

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
            ["exception.message"] = "GET /api failed",
            ["exception.stacktrace"] = "Error: x\n    at f (https://app/a.js:1:2)",
            ["user_agent.original"] = "UA/1.0",
        }, Attrs(record));
    }

    [Fact]
    public void Absent_optional_fields_produce_no_attribute_at_all()
    {
        // An empty-string attribute would still be stored and indexed; it must be omitted instead.
        var body = new ClientTelemetryRequest("", null, [new ClientEvent(null, null, "", "", null, null, 1, "")]);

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
    // TOBS-104: the batch is filed under the identity the resolver settled on, and an error carries the exception
    // attributes a server error does.

    private static Dictionary<string, string> Resource(ClientIdentity identity) =>
        Attrs(Build(new ClientTelemetryRequest(null, null, []), identity).GetProperty("resourceLogs")[0].GetProperty("resource"));

    [Fact]
    public void The_resource_states_the_resolved_service_version_and_environment()
    {
        Assert.Equal(new Dictionary<string, string>
        {
            ["tamp.project.key"] = "proj-key",
            ["service.name"] = "shop-web",
            ["service.version"] = "1.4.2+abc",
            ["deployment.environment"] = "production",
        }, Resource(new ClientIdentity("shop-web", "production", "1.4.2+abc")));
    }

    [Fact]
    public void Without_a_version_the_resource_states_none()
    {
        Assert.False(Resource(Defaults).ContainsKey("service.version"));
    }

    [Fact]
    public void A_JavaScript_error_keeps_the_fingerprint_inputs_it_had_before()
    {
        // The evaluator fingerprints an error log by exception.type, else by LogGrouping.Key(body, log.category)
        // (IngestEvaluator), and never reads exception.message. A JavaScript error sends no type, so its inputs must be
        // exactly what they were before TOBS-104: the same body, no exception.type, no log.category, and every other
        // attribute unchanged. exception.message is the one addition, and nothing in grouping reads it.
        const string message = "Cannot read properties of undefined (reading 'id') at row 42";
        var body = new ClientTelemetryRequest("sess-1", "UA/1.0",
            [new ClientEvent("script", "error", message, "https://app/x", null, "TypeError: boom\n    at f (https://app/a.js:1:2)", 1)]);

        var record = Records(Build(body))[0];
        var attrs = Attrs(record);
        var recordBody = record.GetProperty("body").GetProperty("stringValue").GetString();

        Assert.False(attrs.ContainsKey("exception.type"));
        Assert.False(attrs.ContainsKey("log.category"));
        Assert.Equal(message, recordBody);
        Assert.Equal(LogGrouping.Key(message, null), LogGrouping.Key(recordBody, attrs.GetValueOrDefault("log.category")));
        // The attributes the relay sent before TOBS-104, unchanged.
        attrs.Remove("exception.message");
        Assert.Equal(new Dictionary<string, string>
        {
            ["tamp.session.id"] = "sess-1",
            ["client.kind"] = "script",
            ["url.full"] = "https://app/x",
            ["exception.stacktrace"] = "TypeError: boom\n    at f (https://app/a.js:1:2)",
            ["user_agent.original"] = "UA/1.0",
        }, attrs);
    }

    /// <summary>A catalog that knows what it is told and records every lookup.</summary>
    private sealed class FakeCatalog(bool service = false, bool environment = false, bool version = false) : IClientIdentityCatalog
    {
        public List<(Guid Project, string? Service, string? Environment, string? Version)> Calls { get; } = [];

        public Task<KnownClientIdentity> FindAsync(Guid projectId, string? serviceName, string? env, string? ver, CancellationToken ct)
        {
            Calls.Add((projectId, serviceName, env, ver));
            return Task.FromResult(new KnownClientIdentity(serviceName is not null && service, env is not null && environment, ver is not null && version));
        }
    }

    private static readonly Guid ProjectId = Guid.NewGuid();

    private static Task<ClientIdentity> Resolve(FakeCatalog catalog, string? service, string? version, string? environment) =>
        ClientIdentityResolver.ResolveAsync(catalog, ProjectId,
            new ClientTelemetryRequest(null, null, [], service, version, environment), "web-svc", "staging", CancellationToken.None);

    [Fact]
    public async Task A_service_environment_and_version_the_project_has_are_used()
    {
        var catalog = new FakeCatalog(service: true, environment: true, version: true);

        var identity = await Resolve(catalog, " shop-web ", " 1.4.2 ", " production ");

        Assert.Equal(new ClientIdentity("shop-web", "production", "1.4.2"), identity);
        Assert.Equal([(ProjectId, "shop-web", "production", "1.4.2")], catalog.Calls);
    }

    [Fact]
    public async Task Nothing_stated_files_under_the_defaults_without_a_lookup()
    {
        // The observer's own UI states nothing, so it files exactly as before and costs no query.
        var catalog = new FakeCatalog(true, true, true);

        Assert.Equal(new ClientIdentity("web-svc", "staging", null), await Resolve(catalog, null, null, null));
        Assert.Empty(catalog.Calls);
    }

    [Fact]
    public async Task A_service_the_project_does_not_have_falls_back_and_takes_its_version_with_it()
    {
        // The browser key is public: it can attribute to a known service but never mint one.
        var catalog = new FakeCatalog(service: false, environment: true, version: true);

        Assert.Equal(new ClientIdentity("web-svc", "production", null), await Resolve(catalog, "made-up", "1.0", "production"));
    }

    [Fact]
    public async Task An_environment_the_project_does_not_have_falls_back()
    {
        var catalog = new FakeCatalog(service: true, environment: false, version: true);

        Assert.Equal(new ClientIdentity("shop-web", "staging", "1.0"), await Resolve(catalog, "shop-web", "1.0", "made-up"));
    }

    [Fact]
    public async Task A_version_the_known_service_does_not_have_is_omitted()
    {
        var catalog = new FakeCatalog(service: true, environment: true, version: false);

        Assert.Equal(new ClientIdentity("shop-web", "production", null), await Resolve(catalog, "shop-web", "9.9.9", "production"));
    }

    [Fact]
    public async Task A_version_without_a_service_is_never_looked_up()
    {
        var catalog = new FakeCatalog(true, true, true);

        Assert.Equal(new ClientIdentity("web-svc", "production", null), await Resolve(catalog, null, "1.0", "production"));
        Assert.Equal([(ProjectId, (string?)null, "production", (string?)null)], catalog.Calls);
    }

    [Fact]
    public async Task Malformed_values_are_never_looked_up_and_fall_back()
    {
        var catalog = new FakeCatalog(true, true, true);

        Assert.Equal(new ClientIdentity("web-svc", "staging", null), await Resolve(catalog, "<script>", "1.0", "bad;env"));
        Assert.Empty(catalog.Calls);

        Assert.Equal(new ClientIdentity("shop-web", "staging", null), await Resolve(catalog, "shop-web", "v1;drop", "  "));
        Assert.Equal((ProjectId, "shop-web", (string?)null, (string?)null), catalog.Calls.Single());
    }

    [Fact]
    public void A_dotnet_exception_carries_its_full_type_name_and_message_as_exception_attributes()
    {
        // The Blazor connector forwards WebAssembly exceptions with the full type name, the spelling the ASP.NET Core
        // connector uses on the server, so the same exception class groups the same way on both sides.
        var body = new ClientTelemetryRequest(null, null,
            [new ClientEvent("dotnet", "error", "System.InvalidOperationException: bad", null, null, "trace", 1, "System.InvalidOperationException")]);

        var attrs = Attrs(Records(Build(body))[0]);

        Assert.Equal("System.InvalidOperationException", attrs["exception.type"]);
        Assert.Equal("System.InvalidOperationException: bad", attrs["exception.message"]);
        Assert.Equal("trace", attrs["exception.stacktrace"]);
    }

    [Fact]
    public void A_warn_event_carries_no_exception_type_or_message()
    {
        // A warning is app code choosing to log, not a failure; it must not look like an exception.
        var body = new ClientTelemetryRequest(null, null,
            [new ClientEvent("console", "warn", "noisy", null, null, null, 1, "Error")]);

        var attrs = Attrs(Records(Build(body))[0]);

        Assert.False(attrs.ContainsKey("exception.type"));
        Assert.False(attrs.ContainsKey("exception.message"));
    }

    [Fact]
    public void An_error_event_without_a_type_still_carries_its_message()
    {
        var body = new ClientTelemetryRequest(null, null, [new ClientEvent("server", "error", "503 Service Unavailable", null, 503, null, 1)]);

        var attrs = Attrs(Records(Build(body))[0]);

        Assert.False(attrs.ContainsKey("exception.type"));
        Assert.Equal("503 Service Unavailable", attrs["exception.message"]);
    }

    [Fact]
    public void A_malformed_exception_type_is_dropped_so_the_event_groups_by_message()
    {
        var body = new ClientTelemetryRequest(null, null, [new ClientEvent("script", "error", "m", null, null, null, 1, "Type Error<b>")]);

        Assert.False(Attrs(Records(Build(body))[0]).ContainsKey("exception.type"));
    }

    [Theory]
    [InlineData("shop-web")]
    [InlineData("shop.web_2")]
    [InlineData("team/checkout")]
    [InlineData("app@edge:eu")]
    [InlineData("A")]
    public void Service_names_of_plain_characters_are_kept(string name) =>
        Assert.Equal(name, ClientAttribution.ServiceName(name));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("-leading-dash")]
    [InlineData("has space")]
    [InlineData("tab\there")]
    [InlineData("new\nline")]
    [InlineData("<script>")]
    [InlineData("caf\u00e9")]
    [InlineData("a,b")]
    public void Service_names_with_anything_else_are_dropped(string? name) =>
        Assert.Null(ClientAttribution.ServiceName(name));

    [Fact]
    public void Service_names_are_capped_in_length()
    {
        Assert.NotNull(ClientAttribution.ServiceName(new string('a', ClientAttribution.MaxServiceNameLength)));
        Assert.Null(ClientAttribution.ServiceName(new string('a', ClientAttribution.MaxServiceNameLength + 1)));
    }

    [Theory]
    [InlineData("1.4.2")]
    [InlineData("1.0.0-beta.1+sha.abc")]
    [InlineData("production")]
    [InlineData("eu-west/blue")]
    public void Labels_follow_the_replay_front_door_rule(string label) =>
        Assert.Equal(label, ClientAttribution.Label(label));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".hidden")]
    [InlineData("v1;drop")]
    [InlineData("<b>")]
    public void Malformed_labels_are_dropped(string? label) =>
        Assert.Null(ClientAttribution.Label(label));

    [Fact]
    public void Labels_are_capped_at_the_replay_label_length()
    {
        Assert.NotNull(ClientAttribution.Label(new string('a', ReplaySessionAttributes.MaxLabelLength)));
        Assert.Null(ClientAttribution.Label(new string('a', ReplaySessionAttributes.MaxLabelLength + 1)));
    }

    [Theory]
    [InlineData("TypeError")]
    [InlineData("$Custom_Error")]
    [InlineData("_private")]
    [InlineData("System.InvalidOperationException")]
    [InlineData("App.Outer+Inner")]
    [InlineData("App.Failure`1")]
    [InlineData("chunk-load-error")]
    public void Exception_types_that_are_identifier_paths_are_kept(string type) =>
        Assert.Equal(type, ClientAttribution.ExceptionType(type));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1Error")]
    [InlineData("Type Error")]
    [InlineData("Error: boom")]
    [InlineData("App.Failure[[System.String]]")]
    [InlineData("App.Failure`1[[System.String]")]
    [InlineData("[[System.String]]")]
    public void Other_exception_types_are_dropped(string? type) =>
        Assert.Null(ClientAttribution.ExceptionType(type));

    [Fact]
    public void Exception_types_are_capped_in_length()
    {
        Assert.NotNull(ClientAttribution.ExceptionType(new string('E', ClientAttribution.MaxExceptionTypeLength)));
        Assert.Null(ClientAttribution.ExceptionType(new string('E', ClientAttribution.MaxExceptionTypeLength + 1)));
    }

    [Theory]
    [InlineData("System.Collections.Generic.List`1[[System.String, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]",
        "System.Collections.Generic.List`1")]
    [InlineData("App.Failure`2[[System.String, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e],[System.Collections.Generic.List`1[[System.Int32, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]], System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]",
        "App.Failure`2")]
    [InlineData("App.Outer+Failure`1[[App.Order, App, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null]]", "App.Outer+Failure`1")]
    public void A_closed_generic_type_is_kept_as_its_open_generic_name(string fullName, string expected)
    {
        // A .NET generic exception's FullName carries its assembly-qualified arguments, often past the length cap.
        Assert.Equal(expected, ClientAttribution.ExceptionType(fullName));
    }

    [Fact]
    public void The_real_full_name_of_a_generic_exception_is_kept_as_its_open_generic_name()
    {
        var fullName = typeof(GenericFailure<string>).FullName!;
        Assert.Contains("[[", fullName);

        Assert.Equal(typeof(GenericFailure<>).FullName, ClientAttribution.ExceptionType(fullName));
    }

    private sealed class GenericFailure<T> : Exception;
}
