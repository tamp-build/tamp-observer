using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Xunit;

namespace Tamp.Observer.Connector.Blazor.Tests;

/// <summary>
/// The registration contract: configured, the settings and session services register, and in WebAssembly the .NET
/// exception forwarder joins logging; unconfigured, nothing runs (the settings say "off").
/// </summary>
public sealed class RegistrationTests
{
    private static void Configured(TampObserverBlazorOptions o)
    {
        o.ProjectKey = "blazor";
        o.IngestEndpoint = "https://observer.example";
    }

    private static bool HasForwarder(IServiceCollection services) =>
        services.Any(d => d.ServiceType == typeof(ILoggerProvider) && d.ImplementationType == typeof(BrowserErrorLoggerProvider));

    [Fact]
    public void Configured_registers_settings_and_session_services()
    {
        var services = new ServiceCollection();
        services.AddTampObserverBlazor(TestConfig.Empty, Configured);

        using var provider = services.BuildServiceProvider();
        Assert.True(provider.GetRequiredService<BlazorConnectorSettings>().Enabled);
        using var scope = provider.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<TampObserverSession>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<TampObserverSessionHandler>());
        // Not in a browser here: .NET exceptions on a server go out as OTLP, not through the browser.
        Assert.False(HasForwarder(services));
    }

    [Fact]
    public void Unconfigured_is_a_silent_no_op()
    {
        var services = new ServiceCollection();
        TampObserverBlazorServiceCollectionExtensions.AddCore(services, TestConfig.Empty, null, inBrowser: true);

        using var provider = services.BuildServiceProvider();
        var settings = provider.GetRequiredService<BlazorConnectorSettings>();
        Assert.False(settings.Enabled);
        Assert.False(HasForwarder(services));
    }

    [Fact]
    public void In_the_browser_the_exception_forwarder_joins_logging()
    {
        var services = new ServiceCollection();
        TampObserverBlazorServiceCollectionExtensions.AddCore(services, TestConfig.Empty, Configured, inBrowser: true);
        TampObserverBlazorServiceCollectionExtensions.AddCore(services, TestConfig.Empty, Configured, inBrowser: true);

        Assert.Single(services, d => d.ImplementationType == typeof(BrowserErrorLoggerProvider));
        services.AddLogging();
        using var provider = services.BuildServiceProvider();
        Assert.Contains(provider.GetServices<ILoggerProvider>(), p => p is BrowserErrorLoggerProvider);
    }

    [Fact]
    public void CaptureErrors_off_keeps_the_forwarder_out()
    {
        var services = new ServiceCollection();
        TampObserverBlazorServiceCollectionExtensions.AddCore(services, TestConfig.Empty, o =>
        {
            Configured(o);
            o.CaptureErrors = false;
        }, inBrowser: true);

        Assert.False(HasForwarder(services));
    }

    [Fact]
    public void The_configuration_overload_reads_the_environment_fallback()
    {
        var services = new ServiceCollection();
        services.AddTampObserverBlazor(TestConfig.From(
            ("TAMP_OBSERVER_INGEST_ENDPOINT", "/observer"),
            ("OTEL_RESOURCE_ATTRIBUTES", "tamp.project.key=from-config")));

        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<BlazorConnectorSettings>().Client;
        Assert.Equal("from-config", client!.ProjectKey);
        Assert.Equal("/observer", client.Endpoint);
    }

    [Fact]
    public void The_host_builder_overload_reads_the_builder_configuration()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration["TAMP_OBSERVER_INGEST_ENDPOINT"] = "https://observer.example";
        builder.Configuration["OTEL_RESOURCE_ATTRIBUTES"] = "tamp.project.key=host-key";

        Assert.Same(builder, builder.AddTampObserverBlazor(o => o.ServiceVersion = "3.0.0"));

        using var host = builder.Build();
        var client = host.Services.GetRequiredService<BlazorConnectorSettings>().Client;
        Assert.Equal("host-key", client!.ProjectKey);
        Assert.Equal("3.0.0", client.Version);
    }

    [Fact]
    public void The_environment_overload_lets_explicit_options_win()
    {
        var services = new ServiceCollection();
        services.AddTampObserverBlazor(o =>
        {
            Configured(o);
            o.DeploymentEnvironment = "explicit";
        });

        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<BlazorConnectorSettings>().Client;
        Assert.Equal("blazor", client!.ProjectKey);
        Assert.Equal("explicit", client.Environment);
    }

    [Fact]
    public void Null_arguments_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddTampObserverBlazor(TestConfig.Empty));
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddTampObserverBlazor(null!, Configured));
        Assert.Throws<ArgumentNullException>(() => ((IHostApplicationBuilder)null!).AddTampObserverBlazor());
        Assert.Throws<ArgumentNullException>(() => ((IHttpClientBuilder)null!).AddTampObserverSession());
    }

    [Fact]
    public async Task AddTampObserverSession_sends_the_session_header_through_the_client_factory()
    {
        var js = new FakeJsRuntime { Respond = (_, _) => "6f1c2a0e-1111-4c4c-9a9a-0123456789ab" };
        var inner = new RecordingHandler();
        var services = new ServiceCollection();
        services.AddSingleton<IJSRuntime>(js);
        services.AddHttpClient("api", c => c.BaseAddress = new Uri("https://api.example/"))
            .AddTampObserverSession()
            .ConfigurePrimaryHttpMessageHandler(() => inner);

        await using var provider = services.BuildServiceProvider();
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("api");
        using var response = await client.GetAsync("orders");

        var request = Assert.Single(inner.Requests);
        Assert.Equal("6f1c2a0e-1111-4c4c-9a9a-0123456789ab", Assert.Single(request.Headers.GetValues("X-Tamp-Session-Id")));
    }
}
