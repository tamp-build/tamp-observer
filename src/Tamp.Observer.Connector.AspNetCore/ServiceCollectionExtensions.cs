using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Tamp.Observer.Connector.AspNetCore;

/// <summary>
/// The .NET connector (ADR 0018): thin OpenTelemetry wiring that exports OTLP to the tamp-observer collector,
/// maps the trust-root identity onto the resource, and subscribes to the tamp build sources (tamp ADR 0018) so
/// build telemetry flows in for free. Opt-in: the host calls this only when it wants to emit, and with no
/// endpoint or no project key it is a silent no-op (ADR 0018 section 5).
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds the connector, reading the standard OTel environment fallback from
    /// <paramref name="builder"/>'s configuration (which includes environment variables by default).
    /// </summary>
    public static IHostApplicationBuilder AddTampObserver(this IHostApplicationBuilder builder, Action<TampObserverConnectorOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddTampObserver(builder.Configuration, configure);
        return builder;
    }

    /// <summary>
    /// Adds the connector, reading the standard OTel environment fallback from the process environment.
    /// Prefer the <see cref="IHostApplicationBuilder"/> or <see cref="IConfiguration"/> overloads in a host.
    /// </summary>
    public static IServiceCollection AddTampObserver(this IServiceCollection services, Action<TampObserverConnectorOptions>? configure = null) =>
        services.AddTampObserver(new ConfigurationBuilder().AddEnvironmentVariables().Build(), configure);

    /// <summary>
    /// Adds the connector, reading the standard OTel environment fallback (<c>OTEL_EXPORTER_OTLP_*</c>,
    /// <c>OTEL_SERVICE_NAME</c>, <c>OTEL_RESOURCE_ATTRIBUTES</c>) from <paramref name="configuration"/>. Options
    /// set by <paramref name="configure"/> win over it.
    /// </summary>
    public static IServiceCollection AddTampObserver(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<TampObserverConnectorOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = new TampObserverConnectorOptions();
        configure?.Invoke(options);
        var settings = ConnectorSettings.Resolve(options, configuration);

        if (!settings.Enabled)
        {
            // Off when unconfigured: no exporter, no instrumentation, one informational line at startup.
            services.AddLogging();
            services.AddSingleton<IHostedService>(sp =>
                new ConnectorDisabledNotice(sp.GetRequiredService<ILoggerFactory>(), settings.DisabledReason!));
            return services;
        }

        // Ordering: each signal adds the connector's instrumentation, then runs the adopter's hooks, then adds the
        // OTLP exporter LAST. The OpenTelemetry .NET SDK runs trace and log processors in the order they were
        // registered on the builder (the provider stable-sorts them by an internal pipeline weight that
        // AddOtlpExporter leaves at its default), and the exporter is itself a processor. So a processor added in
        // ConfigureTracing / ConfigureLogging (a scrubber, a filter, an enricher) sees every item before it is
        // queued for export. Metric readers have no such ordering (views apply to every reader), but the same
        // shape is kept for symmetry.
        services.AddOpenTelemetry()
            .ConfigureResource(r => ConfigureResource(r, settings))
            .WithTracing(t =>
            {
                t.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    // tamp ADR 0018: subscribe to the build ActivitySources so a tamp build in-process is observed.
                    .AddSource("Tamp.Build*");
                // Before every other processor: it finishes recording an exception that escaped the request
                // pipeline as the span ends (TOBS-121), so the adopter's processors and the exporter see the result.
                if (options.CaptureUnhandledExceptions)
                    t.AddProcessor(new EscapedExceptionProcessor());
                if (options.CaptureSessionId)
                    t.AddProcessor(new SessionIdSpanProcessor());
                foreach (var c in options.TracingConfigurators)
                    c(t);
                t.AddOtlpExporter(e => settings.ApplyTo(e, OtlpSignal.Traces));
            })
            .WithMetrics(m =>
            {
                m.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    // tamp ADR 0018: the single build Meter.
                    .AddMeter("Tamp.Build");
                foreach (var c in options.MetricsConfigurators)
                    c(m);
                m.AddOtlpExporter(e => settings.ApplyTo(e, OtlpSignal.Metrics));
            })
            .WithLogging(
                l =>
                {
                    if (options.CaptureSessionId)
                        l.AddProcessor(new SessionIdLogProcessor());
                    foreach (var c in options.LoggingConfigurators)
                        c(l);
                    l.AddOtlpExporter(e => settings.ApplyTo(e, OtlpSignal.Logs));
                },
                o =>
                {
                    // Privacy defaults (both off): the log body is the message template, e.g.
                    // "Request finished {Method} {Path}", not the rendered text, and logger scopes (which in
                    // ASP.NET Core carry the request path and other request context) are not exported. The
                    // template's arguments still travel as structured attributes, as OpenTelemetry always sends
                    // them; a ConfigureLogging processor is the place to scrub those.
                    o.IncludeFormattedMessage = options.IncludeFormattedMessage;
                    o.IncludeScopes = options.IncludeScopes;
                });

        // Registered before the exception capture so its middleware is the outer one: everything after it, the
        // exception capture included, runs with the request's session as the ambient one.
        if (options.CaptureSessionId)
            services.TryAddEnumerable(ServiceDescriptor.Transient<IStartupFilter, SessionCorrelationStartupFilter>());

        if (options.CaptureUnhandledExceptions)
        {
            services.TryAddEnumerable(ServiceDescriptor.Transient<IStartupFilter, ExceptionCaptureStartupFilter>());
            // The developer exception page runs inside the capture middleware and reports nothing on its own; this
            // filter tells the capture what the page rendered (TOBS-113). Inert unless the page is in the pipeline.
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IDeveloperPageExceptionFilter, DeveloperPageExceptionCapture>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, UnhandledExceptionHooks>());
        }

        return services;
    }

    private static void ConfigureResource(ResourceBuilder r, ConnectorSettings settings)
    {
        r.AddService(
            serviceName: settings.ServiceName,
            serviceNamespace: settings.ServiceNamespace,
            serviceVersion: settings.ServiceVersion,
            // A stable id (e.g. the pod name) makes a restart traceable; without one the SDK generates a random id
            // per process. Passed here because AddService would otherwise overwrite a service.instance.id that
            // the SDK's own environment detector read from OTEL_RESOURCE_ATTRIBUTES.
            autoGenerateServiceInstanceId: settings.ServiceInstanceId is null,
            serviceInstanceId: settings.ServiceInstanceId);

        var attributes = new List<KeyValuePair<string, object>>
        {
            // The trust-root ingestion identity (ADR 0004/0007); absent it, the evaluator quarantines the event.
            new(ConnectorSettings.ProjectKeyAttribute, settings.ProjectKey),
        };
        if (settings.DeploymentEnvironment is not null)
            attributes.Add(new("deployment.environment", settings.DeploymentEnvironment));

        r.AddAttributes(attributes);
    }
}
