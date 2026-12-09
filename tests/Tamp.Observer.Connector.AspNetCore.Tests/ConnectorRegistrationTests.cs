using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// The registration contract (ADR 0018): configured, the OpenTelemetry pipeline registers and resolves and the
/// builder hooks run; unconfigured, the connector is a silent no-op with one informational log line.
/// </summary>
public sealed class ConnectorRegistrationTests
{
    private static void Configured(TampObserverConnectorOptions o)
    {
        o.ProjectKey = "demo";
        o.ServiceName = "svc";
        o.ServiceVersion = "1.0.0";
        o.DeploymentEnvironment = "test";
        o.CollectorEndpoint = "http://127.0.0.1:9";
    }

    [Fact]
    public void Registers_and_resolves_every_provider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, Configured);

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<TracerProvider>());
        Assert.NotNull(provider.GetRequiredService<MeterProvider>());
        Assert.NotNull(provider.GetRequiredService<LoggerProvider>());
        Assert.Contains(provider.GetServices<IStartupFilter>(), f => f is ExceptionCaptureStartupFilter);
        Assert.Contains(provider.GetServices<IDeveloperPageExceptionFilter>(), f => f is DeveloperPageExceptionCapture);
        Assert.Contains(provider.GetServices<IHostedService>(), h => h is UnhandledExceptionHooks);
    }

    [Fact]
    public void Missing_project_key_is_a_no_op_not_an_exception()
    {
        var services = new ServiceCollection();
        services.AddTampObserver(TestConfig.Empty, o => o.CollectorEndpoint = "http://localhost:4317");

        using var provider = services.BuildServiceProvider();
        AssertNothingRegistered(provider);
    }

    [Fact]
    public void Missing_endpoint_is_a_no_op_not_an_exception()
    {
        var services = new ServiceCollection();
        services.AddTampObserver(TestConfig.Empty, o => o.ProjectKey = "demo");

        using var provider = services.BuildServiceProvider();
        AssertNothingRegistered(provider);
    }

    [Theory]
    [InlineData(false, "endpoint")]
    [InlineData(true, "project key")]
    public async Task The_no_op_logs_exactly_one_informational_line_saying_why(bool withEndpoint, string reason)
    {
        var lines = new ListLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(l => l.AddProvider(lines));
        services.AddTampObserver(TestConfig.Empty, o =>
        {
            if (withEndpoint)
                o.CollectorEndpoint = "http://localhost:4317";
        });

        await using var provider = services.BuildServiceProvider();
        foreach (var hosted in provider.GetServices<IHostedService>())
            await hosted.StartAsync(CancellationToken.None);

        var line = Assert.Single(lines.Lines);
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal(ConnectorDisabledNotice.Category, line.Category);
        Assert.Contains(reason, line.Message);
    }

    [Fact]
    public void CaptureUnhandledExceptions_false_registers_no_capture()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, o =>
        {
            Configured(o);
            o.CaptureUnhandledExceptions = false;
        });

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<TracerProvider>());
        Assert.DoesNotContain(provider.GetServices<IStartupFilter>(), f => f is ExceptionCaptureStartupFilter);
        Assert.DoesNotContain(provider.GetServices<IDeveloperPageExceptionFilter>(), f => f is DeveloperPageExceptionCapture);
        Assert.DoesNotContain(provider.GetServices<IHostedService>(), h => h is UnhandledExceptionHooks);
    }

    [Fact]
    public void ConfigureTracing_hook_adds_a_source_whose_spans_are_recorded()
    {
        var capture = new ActivityCapture();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, o =>
        {
            Configured(o);
            o.ConfigureTracing(t => t.AddSource("Adopter.Orders").AddProcessor(capture));
        });

        using var provider = services.BuildServiceProvider();
        _ = provider.GetRequiredService<TracerProvider>();

        using (var source = new ActivitySource("Adopter.Orders"))
        using (source.StartActivity("place-order"))
        {
        }

        Assert.Contains(capture.Ended, a => a.DisplayName == "place-order");
    }

    [Fact]
    public void ConfigureMetrics_and_ConfigureLogging_hooks_run_against_the_providers()
    {
        var metricsCalled = false;
        var loggingCalled = false;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, o =>
        {
            Configured(o);
            o.ConfigureMetrics(m =>
            {
                metricsCalled = true;
                m.AddMeter("Adopter.Orders");
            });
            o.ConfigureLogging(_ => loggingCalled = true);
        });

        using var provider = services.BuildServiceProvider();
        _ = provider.GetRequiredService<MeterProvider>();
        _ = provider.GetRequiredService<LoggerProvider>();

        Assert.True(metricsCalled);
        Assert.True(loggingCalled);
    }

    [Theory]
    [InlineData("explicit")]
    [InlineData("environment")]
    public void Service_instance_id_reaches_the_resource_instead_of_a_random_one(string source)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(
            source == "environment" ? TestConfig.From(("OTEL_RESOURCE_ATTRIBUTES", "service.instance.id=pod-7")) : TestConfig.Empty,
            o =>
            {
                Configured(o);
                if (source == "explicit")
                    o.ServiceInstanceId = "pod-7";
            });

        using var provider = services.BuildServiceProvider();
        var resource = provider.GetRequiredService<TracerProvider>().GetResource();

        Assert.Contains(resource.Attributes, a => a.Key == "service.instance.id" && Equals(a.Value, "pod-7"));
    }

    [Fact]
    public void Without_a_service_instance_id_the_SDK_generates_one()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, Configured);

        using var provider = services.BuildServiceProvider();
        var resource = provider.GetRequiredService<TracerProvider>().GetResource();

        var id = Assert.Single(resource.Attributes, a => a.Key == "service.instance.id").Value as string;
        Assert.False(string.IsNullOrWhiteSpace(id));
    }

    [Fact]
    public void Host_builder_overload_reads_the_environment_fallback_from_builder_configuration()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://127.0.0.1:9",
            ["OTEL_RESOURCE_ATTRIBUTES"] = "tamp.project.key=from-config",
        });

        builder.AddTampObserver();

        using var host = builder.Build();
        Assert.NotNull(host.Services.GetService<TracerProvider>());
    }

    [Fact]
    public void Host_builder_overload_is_a_no_op_with_empty_configuration()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.AddTampObserver();

        using var host = builder.Build();
        AssertNothingRegistered(host.Services);
    }

    private static void AssertNothingRegistered(IServiceProvider provider)
    {
        Assert.Null(provider.GetService<TracerProvider>());
        Assert.Null(provider.GetService<MeterProvider>());
        Assert.Null(provider.GetService<LoggerProvider>());
        Assert.DoesNotContain(provider.GetServices<IStartupFilter>(), f => f is ExceptionCaptureStartupFilter);
        Assert.DoesNotContain(provider.GetServices<IDeveloperPageExceptionFilter>(), f => f is DeveloperPageExceptionCapture);
        Assert.DoesNotContain(provider.GetServices<IHostedService>(), h => h is UnhandledExceptionHooks);
        Assert.Contains(provider.GetServices<IHostedService>(), h => h is ConnectorDisabledNotice);
    }
}
