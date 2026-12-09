using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Tamp.Observer.Connector.Blazor;

/// <summary>
/// Registration for the Blazor connector (TOBS-22). Call it in every project that renders
/// <see cref="TampObserverCapture"/>: the server project of a Blazor Web App, and the client project when components
/// run in WebAssembly. Unconfigured (no project key or no ingest endpoint after the environment fallback) it is a
/// silent no-op: the component renders nothing and nothing runs in the browser.
/// </summary>
public static class TampObserverBlazorServiceCollectionExtensions
{
    /// <summary>
    /// Adds the connector, reading the environment fallback from <paramref name="builder"/>'s configuration (which
    /// includes environment variables by default).
    /// </summary>
    public static IHostApplicationBuilder AddTampObserverBlazor(this IHostApplicationBuilder builder, Action<TampObserverBlazorOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddTampObserverBlazor(builder.Configuration, configure);
        return builder;
    }

    /// <summary>
    /// Adds the connector, reading the environment fallback from the process environment. In WebAssembly prefer the
    /// <see cref="IConfiguration"/> overload with <c>builder.Configuration</c> (wwwroot/appsettings.json).
    /// </summary>
    public static IServiceCollection AddTampObserverBlazor(this IServiceCollection services, Action<TampObserverBlazorOptions>? configure = null) =>
        services.AddTampObserverBlazor(new ConfigurationBuilder().AddEnvironmentVariables().Build(), configure);

    /// <summary>
    /// Adds the connector, reading the environment fallback (<c>TAMP_OBSERVER_INGEST_ENDPOINT</c>,
    /// <c>OTEL_RESOURCE_ATTRIBUTES</c>) from <paramref name="configuration"/>. Options set by
    /// <paramref name="configure"/> win over it.
    /// </summary>
    public static IServiceCollection AddTampObserverBlazor(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<TampObserverBlazorOptions>? configure = null) =>
        AddCore(services, configuration, configure, OperatingSystem.IsBrowser());

    /// <summary>
    /// Sends the browser session id in the <c>X-Tamp-Session-Id</c> header on every request this client makes (see
    /// <see cref="TampObserverSessionHandler"/>), so the API it calls can link its spans and errors to the replay.
    /// Works whether or not <see cref="AddTampObserverBlazor(IServiceCollection, IConfiguration, Action{TampObserverBlazorOptions}?)"/>
    /// was called; with no session running it adds nothing.
    /// </summary>
    public static IHttpClientBuilder AddTampObserverSession(this IHttpClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        AddSessionServices(builder.Services);
        return builder.AddHttpMessageHandler<TampObserverSessionHandler>();
    }

    internal static IServiceCollection AddCore(
        IServiceCollection services,
        IConfiguration configuration,
        Action<TampObserverBlazorOptions>? configure,
        bool inBrowser)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = new TampObserverBlazorOptions();
        configure?.Invoke(options);
        var settings = BlazorConnectorSettings.Resolve(options, configuration);

        // Registered even when off: the component reads it to know it must render nothing.
        services.TryAddSingleton(settings);
        AddSessionServices(services);

        // .NET exceptions only need forwarding where .NET runs in the browser; on the server they are OTLP.
        if (settings.Enabled && settings.CaptureErrors && inBrowser)
            services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, BrowserErrorLoggerProvider>());

        return services;
    }

    private static void AddSessionServices(IServiceCollection services)
    {
        services.TryAddScoped<TampObserverSession>();
        services.TryAddTransient<TampObserverSessionHandler>();
    }
}
