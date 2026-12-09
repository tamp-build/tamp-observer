# Tamp.Observer.Connector.AspNetCore

The tamp-observer connector for ASP.NET Core. It is thin OpenTelemetry wiring: it exports traces, metrics and
logs over OTLP to a tamp-observer collector, stamps the `tamp.project.key` ingestion identity on the resource,
records unhandled exceptions, and subscribes to the tamp build sources (`Tamp.Build*`). There is no custom wire
format; anything that speaks OTLP can sit in front of the collector.

## Quick start

```csharp
using Tamp.Observer.Connector.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddTampObserver(o =>
{
    o.ProjectKey = "my-project";                    // required (or tamp.project.key in OTEL_RESOURCE_ATTRIBUTES)
    o.CollectorEndpoint = "https://collector:4317";  // required (or OTEL_EXPORTER_OTLP_ENDPOINT)
    o.ServiceName = "orders-api";
    o.ServiceVersion = "1.4.2";
    o.DeploymentEnvironment = "production";
    o.Authorization = new ConnectorSecret(builder.Configuration["Observer:Token"]!);
});

var app = builder.Build();
app.MapGet("/", () => "hello");
app.Run();
```

Or configure it entirely from the standard OpenTelemetry environment and call `builder.AddTampObserver()` with no
options:

```sh
OTEL_EXPORTER_OTLP_ENDPOINT=https://collector:4318
OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf
OTEL_EXPORTER_OTLP_HEADERS=Authorization=Bearer%20<token>
OTEL_SERVICE_NAME=orders-api
OTEL_RESOURCE_ATTRIBUTES=tamp.project.key=my-project,service.version=1.4.2,deployment.environment=production
```

### Off when unconfigured

With no collector endpoint or no project key (after the environment fallback), the connector is a silent no-op:
it registers no exporter and no instrumentation, does not throw, and logs one informational line at startup
saying which value is missing. So it is safe to call unconditionally and switch on by configuration.

## Registration overloads

| Call | Environment fallback is read from |
|---|---|
| `builder.AddTampObserver(configure?)` on an `IHostApplicationBuilder` (e.g. `WebApplicationBuilder`) | `builder.Configuration` (which includes environment variables by default) |
| `services.AddTampObserver(configuration, configure?)` | the `IConfiguration` you pass |
| `services.AddTampObserver(configure?)` | the process environment |

## Options

Every option is optional in code; the environment fills what is unset, and a value set in code always wins.

| Option | Meaning | Environment fallback | Default |
|---|---|---|---|
| `ProjectKey` | The `tamp.project.key` resource attribute: the ingestion identity. Without it, telemetry is quarantined, so the connector stays off. | `tamp.project.key` in `OTEL_RESOURCE_ATTRIBUTES` | none (connector off) |
| `CollectorEndpoint` | Base OTLP endpoint of the collector. | `OTEL_EXPORTER_OTLP_ENDPOINT` | none (connector off) |
| `Protocol` | `OtlpExportProtocol.Grpc` (port 4317) or `OtlpExportProtocol.HttpProtobuf` (port 4318). | `OTEL_EXPORTER_OTLP_PROTOCOL` (`grpc` or `http/protobuf`) | gRPC |
| `Authorization` | `Authorization` header sent with every export, as a `ConnectorSecret`. Wins over any other `Authorization` source. | `Authorization` in `OTEL_EXPORTER_OTLP_HEADERS` | none |
| `Headers` | Extra headers sent with every export (`IDictionary<string, ConnectorSecret>`). Merged by name over the environment headers; a name set here replaces the same name from the environment. | `OTEL_EXPORTER_OTLP_HEADERS` | none |
| `ServiceName` | OTel `service.name`. | `OTEL_SERVICE_NAME`, then `service.name` in `OTEL_RESOURCE_ATTRIBUTES` | `unknown-service` |
| `ServiceNamespace` | OTel `service.namespace` (the area or component). | `service.namespace` in `OTEL_RESOURCE_ATTRIBUTES` | none |
| `ServiceVersion` | OTel `service.version`. | `service.version` in `OTEL_RESOURCE_ATTRIBUTES` | none |
| `DeploymentEnvironment` | OTel `deployment.environment`. | `deployment.environment` or `deployment.environment.name` in `OTEL_RESOURCE_ATTRIBUTES` | none |
| `CaptureUnhandledExceptions` | Record unhandled exceptions (see below). | none | `true` |

Builder hooks, applied after the connector's own defaults:

```csharp
builder.AddTampObserver(o => o
    .ConfigureTracing(t => t.AddSource("MyCompany.Orders"))
    .ConfigureMetrics(m => m.AddMeter("MyCompany.Orders"))
    .ConfigureLogging(l => l.AddProcessor(new MyLogProcessor())));
```

### Endpoints and protocols

- **gRPC**: the endpoint is used as-is for all three signals, e.g. `http://collector:4317`.
- **http/protobuf**: the endpoint is a base URL. The connector appends `/v1/traces`, `/v1/metrics` and
  `/v1/logs` per signal (the OpenTelemetry .NET exporter does not do that for an explicitly set endpoint, so the
  connector does it for you). A base path is kept: `https://gateway/otlp` becomes `https://gateway/otlp/v1/traces`.
- The signal-specific variables (`OTEL_EXPORTER_OTLP_TRACES_ENDPOINT` and friends) are not read; the connector
  sets one base endpoint for all signals.

### Headers and secrets

Header values are `ConnectorSecret`s: `ToString()` always returns `[redacted]`, so a value that ends up in a log
line, an exception message or string interpolation does not leak. Headers apply to the trace, metric and log
exporters alike. Values from `OTEL_EXPORTER_OTLP_HEADERS` are percent-decoded, as the OpenTelemetry
specification requires (write a space as `%20`). Names and values cannot contain a comma: the OTLP exporter's
header format has no way to carry one, so the connector refuses such a header at startup rather than sending a
broken one.

## What it collects

- **Traces**: ASP.NET Core and HttpClient instrumentation, plus the `Tamp.Build*` sources and anything added with
  `ConfigureTracing`.
- **Metrics**: ASP.NET Core, HttpClient and .NET runtime metrics, plus the `Tamp.Build` meter and anything added
  with `ConfigureMetrics`.
- **Logs**: everything written through `ILogger`, with the formatted message as the body and scopes included.
- **Resource**: `service.name`, `service.namespace`, `service.version`, `deployment.environment` and
  `tamp.project.key`.

## Unhandled exceptions

With `CaptureUnhandledExceptions` on (the default), the connector records the exception attributes tamp-observer
builds Issues from, using the OpenTelemetry exception semantic conventions:

| Attribute | Value |
|---|---|
| `exception.type` | The exception's full type name, e.g. `System.InvalidOperationException` |
| `exception.message` | `Exception.Message` |
| `exception.stacktrace` | `Exception.ToString()` (type, message, stack trace and inner exceptions) |

Where they appear:

- **Request exceptions**: a middleware installed automatically as the outermost layer adds an `exception` event
  carrying those three attributes to the request span, sets `error.type`, and sets the span status to Error. It
  only observes: an exception that escapes the pipeline is rethrown untouched, and one the application handles
  itself (`UseExceptionHandler` / `IExceptionHandler`) is read back after the application has written its
  response. The application's error response is never changed.
- **`AppDomain.UnhandledException`**: one Critical log record (Error if the runtime is not terminating) with the
  three attributes plus `exception.source`, followed by a flush of buffered telemetry when the process is about to
  exit.
- **`TaskScheduler.UnobservedTaskException`**: one Error log record with the same attributes (for a single inner
  exception, the inner exception). The task exception is not marked observed, so the runtime's own handling is
  unchanged.

The span event and the log record use the same `exception.type` spelling (the full type name), so the same
exception groups the same way whichever signal it arrives on.
