using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Tamp.Observer.Connector.AspNetCore;

/// <summary>
/// Configuration for the ASP.NET Core connector (ADR 0018). These values become the OpenTelemetry resource the
/// evaluator keys on: <see cref="ProjectKey"/> is the trust-root ingestion identity (ADR 0007), without which
/// telemetry is quarantined, and the service/version/environment fields are the discovered entity axes.
/// </summary>
/// <remarks>
/// Every value left unset falls back to the standard OpenTelemetry environment configuration
/// (<c>OTEL_EXPORTER_OTLP_ENDPOINT</c>, <c>OTEL_EXPORTER_OTLP_HEADERS</c>, <c>OTEL_EXPORTER_OTLP_PROTOCOL</c>,
/// <c>OTEL_SERVICE_NAME</c>, <c>OTEL_RESOURCE_ATTRIBUTES</c>). A value set here always wins. With no endpoint or
/// no project key after that fallback, the connector is off (ADR 0018 section 5): it registers nothing and logs
/// one informational line.
/// </remarks>
public sealed class TampObserverConnectorOptions
{
    private readonly List<Action<TracerProviderBuilder>> _tracing = [];
    private readonly List<Action<MeterProviderBuilder>> _metrics = [];
    private readonly List<Action<LoggerProviderBuilder>> _logging = [];

    /// <summary>
    /// The Project key, emitted as the <c>tamp.project.key</c> resource attribute. Falls back to
    /// <c>tamp.project.key</c> in <c>OTEL_RESOURCE_ATTRIBUTES</c>. Without one the connector is off.
    /// </summary>
    public string? ProjectKey { get; set; }

    /// <summary>
    /// The logical service (OTel <c>service.name</c>). Falls back to <c>OTEL_SERVICE_NAME</c>, then
    /// <c>service.name</c> in <c>OTEL_RESOURCE_ATTRIBUTES</c>, then <c>unknown-service</c>.
    /// </summary>
    public string? ServiceName { get; set; }

    /// <summary>
    /// The area/component (OTel <c>service.namespace</c>), mirroring tamp ADR 0018's Area facet. Falls back to
    /// <c>service.namespace</c> in <c>OTEL_RESOURCE_ATTRIBUTES</c>.
    /// </summary>
    public string? ServiceNamespace { get; set; }

    /// <summary>
    /// The service version (OTel <c>service.version</c>); the correctness/partition axis (ADR 0007). Falls back
    /// to <c>service.version</c> in <c>OTEL_RESOURCE_ATTRIBUTES</c>.
    /// </summary>
    public string? ServiceVersion { get; set; }

    /// <summary>
    /// Deployment environment (OTel <c>deployment.environment</c>); the capture-policy scope (ADR 0007). Falls
    /// back to <c>deployment.environment</c> (or <c>deployment.environment.name</c>) in
    /// <c>OTEL_RESOURCE_ATTRIBUTES</c>.
    /// </summary>
    public string? DeploymentEnvironment { get; set; }

    /// <summary>
    /// Base OTLP endpoint of the tamp-observer collector, e.g. <c>http://collector:4317</c> for gRPC or
    /// <c>https://collector:4318</c> for http/protobuf. For http/protobuf this is the base URL: the connector
    /// appends <c>/v1/traces</c>, <c>/v1/metrics</c> and <c>/v1/logs</c> per signal. Falls back to
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>. Without one the connector is off.
    /// </summary>
    public string? CollectorEndpoint { get; set; }

    /// <summary>
    /// The OTLP transport: <see cref="OtlpExportProtocol.Grpc"/> (port 4317, the default) or
    /// <see cref="OtlpExportProtocol.HttpProtobuf"/> (port 4318). Falls back to
    /// <c>OTEL_EXPORTER_OTLP_PROTOCOL</c> (<c>grpc</c> or <c>http/protobuf</c>).
    /// </summary>
    public OtlpExportProtocol? Protocol { get; set; }

    /// <summary>
    /// The <c>Authorization</c> header sent with every export (traces, metrics and logs), e.g.
    /// <c>new ConnectorSecret("Bearer ...")</c>. Wins over an <c>Authorization</c> entry in
    /// <see cref="Headers"/> or <c>OTEL_EXPORTER_OTLP_HEADERS</c>.
    /// </summary>
    public ConnectorSecret? Authorization { get; set; }

    /// <summary>
    /// Extra headers sent with every export (traces, metrics and logs). Merged by name over
    /// <c>OTEL_EXPORTER_OTLP_HEADERS</c>: a header set here replaces the same name from the environment. Names
    /// and values must not contain a comma (the OTLP exporter's header format cannot carry one).
    /// </summary>
    public IDictionary<string, ConnectorSecret> Headers { get; } =
        new Dictionary<string, ConnectorSecret>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Record unhandled request exceptions on the request span and log unhandled AppDomain / unobserved task
    /// exceptions (exception.type, exception.message, exception.stacktrace). On by default.
    /// </summary>
    public bool CaptureUnhandledExceptions { get; set; } = true;

    /// <summary>Extra tracing configuration (e.g. <c>AddSource</c>), applied after the connector's defaults.</summary>
    public TampObserverConnectorOptions ConfigureTracing(Action<TracerProviderBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _tracing.Add(configure);
        return this;
    }

    /// <summary>Extra metrics configuration (e.g. <c>AddMeter</c>), applied after the connector's defaults.</summary>
    public TampObserverConnectorOptions ConfigureMetrics(Action<MeterProviderBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _metrics.Add(configure);
        return this;
    }

    /// <summary>Extra logging configuration (e.g. a processor), applied after the connector's defaults.</summary>
    public TampObserverConnectorOptions ConfigureLogging(Action<LoggerProviderBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _logging.Add(configure);
        return this;
    }

    internal IReadOnlyList<Action<TracerProviderBuilder>> TracingConfigurators => _tracing;
    internal IReadOnlyList<Action<MeterProviderBuilder>> MetricsConfigurators => _metrics;
    internal IReadOnlyList<Action<LoggerProviderBuilder>> LoggingConfigurators => _logging;
}
