using Microsoft.Extensions.Configuration;
using OpenTelemetry.Exporter;

namespace Tamp.Observer.Connector.AspNetCore;

/// <summary>The three OTLP signals the connector exports.</summary>
internal enum OtlpSignal
{
    Traces,
    Metrics,
    Logs,
}

/// <summary>
/// The connector configuration after the standard OpenTelemetry environment fallback has been applied to the
/// options (explicit option first, environment second). <see cref="DisabledReason"/> is non-null when the
/// connector must stay off (ADR 0018 section 5).
/// </summary>
internal sealed class ConnectorSettings
{
    internal const string EndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    internal const string HeadersKey = "OTEL_EXPORTER_OTLP_HEADERS";
    internal const string ProtocolKey = "OTEL_EXPORTER_OTLP_PROTOCOL";
    internal const string ServiceNameKey = "OTEL_SERVICE_NAME";
    internal const string ResourceAttributesKey = "OTEL_RESOURCE_ATTRIBUTES";

    internal const string ProjectKeyAttribute = "tamp.project.key";
    internal const string DefaultServiceName = "unknown-service";

    public Uri? Endpoint { get; private init; }
    public OtlpExportProtocol Protocol { get; private init; }
    public IReadOnlyList<KeyValuePair<string, ConnectorSecret>> Headers { get; private init; } = [];
    public string ProjectKey { get; private init; } = "";
    public string ServiceName { get; private init; } = DefaultServiceName;
    public string? ServiceNamespace { get; private init; }
    public string? ServiceVersion { get; private init; }
    public string? ServiceInstanceId { get; private init; }
    public string? DeploymentEnvironment { get; private init; }
    public string? DisabledReason { get; private init; }

    public bool Enabled => DisabledReason is null;

    public static ConnectorSettings Resolve(TampObserverConnectorOptions options, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);

        var resource = ParseKeyValueList(configuration[ResourceAttributesKey]);

        var endpointText = FirstNonBlank(options.CollectorEndpoint, configuration[EndpointKey]);
        var projectKey = FirstNonBlank(options.ProjectKey, Get(resource, ProjectKeyAttribute));

        string? disabled = null;
        if (endpointText is null)
            disabled = $"no collector endpoint is configured (set CollectorEndpoint or {EndpointKey})";
        else if (projectKey is null)
            disabled = $"no project key is configured (set ProjectKey or {ProjectKeyAttribute} in {ResourceAttributesKey})";

        Uri? endpoint = null;
        if (endpointText is not null
            && (!Uri.TryCreate(endpointText, UriKind.Absolute, out endpoint)
                || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps)))
        {
            throw new InvalidOperationException(
                $"TampObserver connector: the collector endpoint '{endpointText}' is not an absolute http(s) URL.");
        }

        return new ConnectorSettings
        {
            Endpoint = endpoint,
            Protocol = options.Protocol ?? ParseProtocol(configuration[ProtocolKey]),
            Headers = MergeHeaders(options, configuration[HeadersKey]),
            ProjectKey = projectKey ?? "",
            ServiceName = FirstNonBlank(options.ServiceName, configuration[ServiceNameKey], Get(resource, "service.name"))
                ?? DefaultServiceName,
            ServiceNamespace = FirstNonBlank(options.ServiceNamespace, Get(resource, "service.namespace")),
            ServiceVersion = FirstNonBlank(options.ServiceVersion, Get(resource, "service.version")),
            ServiceInstanceId = FirstNonBlank(options.ServiceInstanceId, Get(resource, "service.instance.id")),
            DeploymentEnvironment = FirstNonBlank(
                options.DeploymentEnvironment,
                Get(resource, "deployment.environment"),
                Get(resource, "deployment.environment.name")),
            DisabledReason = disabled,
        };
    }

    /// <summary>
    /// The endpoint one signal's exporter posts to. gRPC takes the base endpoint as-is; http/protobuf needs the
    /// full signal path, because the OTel exporter does not append it to an explicitly set endpoint.
    /// </summary>
    public Uri SignalEndpoint(OtlpSignal signal)
    {
        var endpoint = Endpoint ?? throw new InvalidOperationException("The connector is disabled; there is no endpoint.");
        if (Protocol != OtlpExportProtocol.HttpProtobuf)
            return endpoint;

        var path = signal switch
        {
            OtlpSignal.Traces => "v1/traces",
            OtlpSignal.Metrics => "v1/metrics",
            OtlpSignal.Logs => "v1/logs",
            _ => throw new ArgumentOutOfRangeException(nameof(signal)),
        };
        var builder = new UriBuilder(endpoint) { Path = endpoint.AbsolutePath.TrimEnd('/') + "/" + path };
        return builder.Uri;
    }

    /// <summary>
    /// The headers in the OTLP exporter's <c>Headers</c> format. The exporter URL-decodes the whole string before
    /// splitting it on commas and on the first '=', so each name and value is percent-encoded here (a value
    /// containing '%', '=' or a space survives intact) and commas are rejected at resolve time.
    /// </summary>
    public string ExporterHeaders() =>
        string.Join(",", Headers.Select(h => Uri.EscapeDataString(h.Key) + "=" + Uri.EscapeDataString(h.Value.Reveal())));

    /// <summary>Applies endpoint, protocol and headers to one signal's exporter options, overriding its own env read.</summary>
    public void ApplyTo(OtlpExporterOptions exporter, OtlpSignal signal)
    {
        exporter.Protocol = Protocol;
        exporter.Endpoint = SignalEndpoint(signal);
        // Always set, even when empty: otherwise the exporter re-reads OTEL_EXPORTER_OTLP_HEADERS on its own and an
        // explicit configuration would silently pick up the environment's headers.
        exporter.Headers = ExporterHeaders();
    }

    private static OtlpExportProtocol ParseProtocol(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return OtlpExportProtocol.Grpc;
        return value.Trim().ToLowerInvariant() switch
        {
            "grpc" => OtlpExportProtocol.Grpc,
            "http/protobuf" => OtlpExportProtocol.HttpProtobuf,
            _ => throw new InvalidOperationException(
                $"TampObserver connector: {ProtocolKey} '{value}' is not supported; use 'grpc' or 'http/protobuf'."),
        };
    }

    private static List<KeyValuePair<string, ConnectorSecret>> MergeHeaders(TampObserverConnectorOptions options, string? environment)
    {
        var merged = new Dictionary<string, ConnectorSecret>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        void Put(string name, ConnectorSecret value)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("TampObserver connector: an exporter header has an empty name.");
            if (name.Contains(','))
                throw new InvalidOperationException(
                    "TampObserver connector: an exporter header name contains a comma, which the OTLP header format cannot carry.");
            if (value.Reveal().Contains(','))
                throw new InvalidOperationException(
                    $"TampObserver connector: the value of exporter header '{name.Trim()}' contains a comma, which the OTLP header format cannot carry.");
            name = name.Trim();
            var existing = order.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0)
                order[existing] = name;
            else
                order.Add(name);
            merged[name] = value;
        }

        // Environment first (OTEL_EXPORTER_OTLP_HEADERS values are percent-decoded per the OTel spec)...
        foreach (var (name, value) in ParseKeyValueList(environment))
        {
            if (value.Length > 0)
                Put(name, new ConnectorSecret(value));
        }

        // ...then explicit headers, then the explicit Authorization shortcut: explicit wins by name.
        foreach (var (name, value) in options.Headers)
            Put(name, value ?? throw new InvalidOperationException($"TampObserver connector: exporter header '{name}' is null."));
        if (options.Authorization is not null)
            Put("Authorization", options.Authorization);

        return order.Select(n => new KeyValuePair<string, ConnectorSecret>(n, merged[n])).ToList();
    }

    /// <summary>
    /// Parses the OTel environment list format <c>key1=value1,key2=value2</c> (OTEL_RESOURCE_ATTRIBUTES and
    /// OTEL_EXPORTER_OTLP_HEADERS). Keys and values are trimmed and percent-decoded; the first '=' splits a pair.
    /// An entry with no key is skipped, as the OTel SDK's own parsers do.
    /// </summary>
    internal static List<KeyValuePair<string, string>> ParseKeyValueList(string? value)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(value))
            return result;

        foreach (var pair in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = Uri.UnescapeDataString(pair[..eq].Trim());
            var val = Uri.UnescapeDataString(pair[(eq + 1)..].Trim());
            result.Add(new(key, val));
        }

        return result;
    }

    private static string? Get(List<KeyValuePair<string, string>> pairs, string key)
    {
        // Last one wins, as for repeated keys in the OTel SDK's own resource detector.
        string? found = null;
        foreach (var (k, v) in pairs)
        {
            if (k == key)
                found = v;
        }

        return found;
    }

    private static string? FirstNonBlank(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
                return v.Trim();
        }

        return null;
    }
}
