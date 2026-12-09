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

        services.AddOpenTelemetry()
            .ConfigureResource(r => ConfigureResource(r, settings))
            .WithTracing(t =>
            {
                t.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    // tamp ADR 0018: subscribe to the build ActivitySources so a tamp build in-process is observed.
                    .AddSource("Tamp.Build*")
                    .AddOtlpExporter(e => settings.ApplyTo(e, OtlpSignal.Traces));
                foreach (var c in options.TracingConfigurators)
                    c(t);
            })
            .WithMetrics(m =>
            {
                m.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    // tamp ADR 0018: the single build Meter.
                    .AddMeter("Tamp.Build")
                    .AddOtlpExporter(e => settings.ApplyTo(e, OtlpSignal.Metrics));
                foreach (var c in options.MetricsConfigurators)
                    c(m);
            })
            // IncludeFormattedMessage renders the message template into the log body (otherwise the body is the
            // raw template, e.g. "Request finished {Method} {Path}"); scopes carry request context.
            .WithLogging(
                l =>
                {
                    l.AddOtlpExporter(e => settings.ApplyTo(e, OtlpSignal.Logs));
                    foreach (var c in options.LoggingConfigurators)
                        c(l);
                },
                o =>
                {
                    o.IncludeFormattedMessage = true;
                    o.IncludeScopes = true;
                });

        if (options.CaptureUnhandledExceptions)
        {
            services.TryAddEnumerable(ServiceDescriptor.Transient<IStartupFilter, ExceptionCaptureStartupFilter>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, UnhandledExceptionHooks>());
        }

        return services;
    }

    private static void ConfigureResource(ResourceBuilder r, ConnectorSettings settings)
    {
        r.AddService(
            serviceName: settings.ServiceName,
            serviceNamespace: settings.ServiceNamespace,
            serviceVersion: settings.ServiceVersion);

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
