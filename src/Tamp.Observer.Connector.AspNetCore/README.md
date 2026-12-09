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
    o.ServiceInstanceId = Environment.GetEnvironmentVariable("POD_NAME"); // see "Service instance id" below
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

Note the `%20` in the `Authorization` header: header values in `OTEL_EXPORTER_OTLP_HEADERS` are percent-decoded,
so a bearer token must be written `Authorization=Bearer%20<token>` there (see "Headers and secrets" below).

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
| `ServiceInstanceId` | OTel `service.instance.id`: which running instance sent the telemetry (see below). | `service.instance.id` in `OTEL_RESOURCE_ATTRIBUTES` | a random id per process |
| `DeploymentEnvironment` | OTel `deployment.environment`. | `deployment.environment` or `deployment.environment.name` in `OTEL_RESOURCE_ATTRIBUTES` | none |
| `CaptureUnhandledExceptions` | Record unhandled exceptions (see below). | none | `true` |
| `CaptureSessionId` | Stamp the browser session id on server spans and logs (see "Session correlation"). | none | `true` |
| `IncludeFormattedMessage` | Export the rendered log message as the log body (see "Log privacy"). | none | `false` |
| `IncludeScopes` | Export logger scopes as log attributes (see "Log privacy"). | none | `false` |

Builder hooks, applied after the connector's instrumentation and before its exporters:

```csharp
builder.AddTampObserver(o => o
    .ConfigureTracing(t => t.AddSource("MyCompany.Orders").AddProcessor(new MySpanScrubber()))
    .ConfigureMetrics(m => m.AddMeter("MyCompany.Orders"))
    .ConfigureLogging(l => l.AddProcessor(new MyLogScrubber())));
```

The connector adds its OTLP exporters last, after running these hooks. OpenTelemetry .NET runs trace and log
processors in the order they were added, and an exporter is itself a processor, so a processor added in
`ConfigureTracing` or `ConfigureLogging` sees every span and log record before it is exported. That makes the hooks
the place to scrub, drop or enrich telemetry before it leaves the process:

```csharp
sealed class MySpanScrubber : BaseProcessor<Activity>
{
    public override void OnEnd(Activity span)
    {
        if (span.GetTagItem("user.email") is not null)
            span.SetTag("user.email", "[redacted]");
    }
}
```

### Service instance id

`service.instance.id` tells instances of the same service apart. Unset, the OpenTelemetry SDK picks a random id
per process, so every restart looks like a brand new instance and nothing ties it to the one that went away. Set
it to something stable that names the instance, such as the pod name. In Kubernetes, expose the pod name through
the downward API:

```yaml
env:
  - name: POD_NAME
    valueFrom:
      fieldRef:
        fieldPath: metadata.name
  # Either let the connector read it from the standard resource attributes...
  - name: OTEL_RESOURCE_ATTRIBUTES
    value: tamp.project.key=my-project,service.instance.id=$(POD_NAME)
```

...or set it in code:

```csharp
builder.AddTampObserver(o => o.ServiceInstanceId = Environment.GetEnvironmentVariable("POD_NAME"));
```

A pod name changes when a Deployment replaces the pod but survives a container restart inside it, so restarts
(including crash loops) stay attributable to one instance. For a StatefulSet the name is stable across
replacement too.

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
exporters alike. Names and values cannot contain a comma: the OTLP exporter's header format has no way to carry
one, so the connector refuses such a header at startup rather than sending a broken one.

**A bearer token needs `%20` in the environment, and a plain space in code.** The OpenTelemetry specification
defines `OTEL_EXPORTER_OTLP_HEADERS` values as percent-encoded, and the connector percent-decodes them, so the
space after `Bearer` is written `%20`:

```sh
OTEL_EXPORTER_OTLP_HEADERS=Authorization=Bearer%20<token>
```

That is the portable form every OpenTelemetry SDK and the Collector accept. Because the value is decoded, a `%`
that belongs to the token itself must be written `%25`, or it is read as the start of an escape. The
`Authorization` and `Headers` options are different: they take the value as-is, because the connector encodes it
for the exporter itself, so there the space is a plain space (a `%20` would be sent literally):

```csharp
o.Authorization = new ConnectorSecret("Bearer " + token);    // not "Bearer%20..."
```

## What it collects

- **Traces**: ASP.NET Core and HttpClient instrumentation, plus the `Tamp.Build*` sources and anything added with
  `ConfigureTracing`.
- **Metrics**: ASP.NET Core, HttpClient and .NET runtime metrics, plus the `Tamp.Build` meter and anything added
  with `ConfigureMetrics`.
- **Logs**: everything written through `ILogger`, with the message template as the body and no scopes by default
  (see "Log privacy").
- **Resource**: `service.name`, `service.namespace`, `service.version`, `service.instance.id`,
  `deployment.environment` and `tamp.project.key`.

## Log privacy

By default the connector exports as little free text from logs as it can:

- **`IncludeFormattedMessage = false`**: the log body is the message template, e.g. `Order {OrderId} placed`, not the
  rendered `Order 4711 placed`. Template arguments are still exported as structured attributes (`OrderId = 4711`),
  which is how OpenTelemetry carries structured logging; they are individually named, so a `ConfigureLogging`
  processor can drop or rewrite the sensitive ones.
- **`IncludeScopes = false`**: logger scopes are not exported. In ASP.NET Core the request scope carries the
  request path (and the request and connection ids), and a path such as `/customers/9001/orders` can carry
  identifiers. Any scope the application opens itself (`logger.BeginScope(...)`) is dropped as well.

The trade-off: with both off, a log line in the backend shows the template rather than readable text, and the
request path is not on log records (it is still on the request span as `url.path`, where the span scrubbing hook
applies). Turn either back on when the data is known to be safe:

```csharp
builder.AddTampObserver(o =>
{
    o.IncludeFormattedMessage = true;   // rendered message as the body
    o.IncludeScopes = true;             // scopes, including the ASP.NET Core request scope
});
```

The connector reads these only from code, not from the environment; there is no standard OpenTelemetry variable
for them. To drive them from configuration, bind them yourself, e.g.
`o.IncludeScopes = builder.Configuration.GetValue<bool>("Observer:IncludeScopes")`.

Versions before this change exported both by default; upgrading drops them unless re-enabled as above.

## Unhandled exceptions

With `CaptureUnhandledExceptions` on (the default), the connector records the exception attributes tamp-observer
builds Issues from, using the OpenTelemetry exception semantic conventions:

| Attribute | Value |
|---|---|
| `exception.type` | The exception's full type name, e.g. `System.InvalidOperationException`; a generic exception uses its open definition, e.g. `App.Failure`1`, so the name carries no type-argument assembly versions |
| `exception.message` | `Exception.Message` |
| `exception.stacktrace` | `Exception.ToString()` (type, message, stack trace and inner exceptions) |

Where they appear:

- **Request exceptions**: a middleware installed automatically as the outermost layer adds an `exception` event
  carrying those three attributes to the request span, sets `error.type`, and sets the span status to Error with the
  exception message as its description. It only observes: an exception that escapes the pipeline is rethrown
  untouched, and one a handler inside the pipeline turned into a response is read back after that response has been
  written. The application's error response is never changed. When the exception is recorded depends on where it
  ends up:
  - **No exception handler** (Production without `UseExceptionHandler`): the exception escapes the pipeline and the
    server answers 500. Hosting reports it only after it has left every middleware, and the ASP.NET Core
    instrumentation then sets the status to Error without a description. So the middleware only notes the exception
    on the span, and a span processor the connector registers records it when the span ends: after the
    instrumentation, and before any processor added through `ConfigureTracing` and the exporter. Spans with no
    escaped exception pass through that processor untouched.
  - **`UseExceptionHandler` / `IExceptionHandler`** (the usual Production setup): read back through
    `IExceptionHandlerFeature` once the handler's response is written.
  - **The developer exception page** (Development). `WebApplication` adds the page to the pipeline itself, inside
    the connector's middleware, and the page sets no `IExceptionHandlerFeature`. The connector registers an
    `IDeveloperPageExceptionFilter` that notes the exception and always passes it on, so the page renders exactly as
    it would without the connector, and the span is recorded the same way it is in Production.

  Whichever the path, each exception is recorded once per span: an `exception` event that is already there for the
  same exception (for example from the ASP.NET Core instrumentation with `RecordException` on) is not added again,
  and the span keeps the exception message as its status description and the connector's `error.type`. The
  connector writes no log record of its own for a request exception; the one the framework writes
  (`DeveloperExceptionPageMiddleware`, `ExceptionHandlerMiddleware` or the server) is exported as it is.
- **`AppDomain.UnhandledException`**: one Critical log record (Error if the runtime is not terminating) with the
  three attributes plus `exception.source`, followed by a flush of buffered telemetry when the process is about to
  exit.
- **`TaskScheduler.UnobservedTaskException`**: one Error log record with the same attributes (for a single inner
  exception, the inner exception). The task exception is not marked observed, so the runtime's own handling is
  unchanged.

The connector's span event and its crash-hook log records use the same `exception.type` spelling (the full type
name; a generic exception by its open definition). The framework's own exception logs, exported by the OTel log
exporter, carry only the short type name; tamp-observer recovers the full name from the stack trace when grouping,
so a request exception's span and its framework log still land in one Issue.

## Session correlation

A browser running a tamp-observer session (an app using the Blazor connector,
`Tamp.Observer.Connector.Blazor`, or the tamp-observer UI itself) sends
its opaque session id with its requests: in the `X-Tamp-Session-Id` header where the calling code sets it, and in the
`tamp_session_id` cookie on every same-origin request. With `CaptureSessionId` on (the default), the connector reads
the header first, then the cookie, and while that request runs stamps the id as `tamp.session.id` on:

- the request span;
- every span started inside the request (your own `ActivitySource` spans, outgoing `HttpClient` calls);
- every log record written inside the request, including the exception logs of a Blazor Server circuit, whose work
  runs inside its connection request.

tamp-observer links any span or log carrying `tamp.session.id` to that session's replay, so a server error opens the
exact replay of the user who hit it. A value that is not a well-formed session id (8 to 128 letters, digits, `.`, `_`
or `-`) is ignored. The attribute is added before your `ConfigureTracing` / `ConfigureLogging` processors run, so a
scrubber there can drop it.

For a Blazor app, install both connectors in the server project: this one for server telemetry and the server half of
the correlation, the Blazor one for replay, browser errors and the browser half. See the Blazor connector's README for
both render modes.
