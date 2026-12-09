using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// A processor added through ConfigureTracing or ConfigureLogging runs BEFORE the connector's OTLP exporter
/// (TOBS-96), so it can scrub what leaves the process. Asserted against the real OTLP exporter and an in-process
/// receiver: the exported payload carries the rewritten attribute and never the original.
/// </summary>
/// <remarks>
/// The exporters batch, so a processor that ran AFTER the exporter would usually still win the race against the
/// background export and the bug would hide. The scrubbers here flush the provider before they rewrite: if the
/// exporter has already taken the item, that flush puts the original on the wire and the test fails
/// deterministically; if the scrubber runs first, the flush has nothing of ours to send.
/// </remarks>
public sealed class ProcessorOrderTests
{
    private const string Source = "Tamp.Observer.Connector.OrderTest";
    private const string Original = "alice@example.com";
    private const string Scrubbed = "scrubbed-value";

    [Fact]
    public async Task A_ConfigureTracing_processor_rewrites_a_span_attribute_before_export()
    {
        await using var receiver = await OtlpReceiver.StartAsync(grpc: false);
        await using var provider = Build(receiver, o =>
            o.ConfigureTracing(t => t.AddSource(Source).AddProcessor(new FlushThenScrubSpan())));

        var tracer = provider.GetRequiredService<TracerProvider>(); // built on first resolve; spans before it are not seen

        using (var source = new ActivitySource(Source))
        using (var activity = source.StartActivity("signup"))
            activity?.SetTag("user.email", Original);
        tracer.ForceFlush(5000);

        await AssertScrubbedOnTheWireAsync(receiver, "/v1/traces");
    }

    [Fact]
    public async Task A_ConfigureLogging_processor_rewrites_a_log_attribute_before_export()
    {
        await using var receiver = await OtlpReceiver.StartAsync(grpc: false);
        await using var provider = Build(receiver, o =>
            o.ConfigureLogging(l => l.AddProcessor(new FlushThenScrubLog())));

        provider.GetRequiredService<ILoggerFactory>().CreateLogger("order-test")
            .LogInformation("Signup by {UserEmail}", Original);
        provider.GetRequiredService<LoggerProvider>().ForceFlush(5000);

        await AssertScrubbedOnTheWireAsync(receiver, "/v1/logs");
    }

    private static ServiceProvider Build(OtlpReceiver receiver, Action<TampObserverConnectorOptions> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, o =>
        {
            o.ProjectKey = "order";
            o.CollectorEndpoint = receiver.BaseAddress.ToString();
            o.Protocol = OtlpExportProtocol.HttpProtobuf;
            configure(o);
        });
        return services.BuildServiceProvider();
    }

    private static async Task AssertScrubbedOnTheWireAsync(OtlpReceiver receiver, string path)
    {
        await receiver.WaitForPathsAsync(path);
        // Protobuf stores strings as raw UTF-8, so a decoded body contains every attribute value verbatim.
        var bodies = receiver.Received.Where(r => r.Path == path).Select(r => Encoding.UTF8.GetString(r.Body)).ToList();

        Assert.DoesNotContain(bodies, b => b.Contains(Original, StringComparison.Ordinal));
        Assert.Contains(bodies, b => b.Contains(Scrubbed, StringComparison.Ordinal));
    }

    private sealed class FlushThenScrubSpan : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data)
        {
            if (data.Source.Name != Source)
                return;
            ((TracerProvider)ParentProvider!).ForceFlush(5000);
            data.SetTag("user.email", Scrubbed);
        }
    }

    private sealed class FlushThenScrubLog : BaseProcessor<LogRecord>
    {
        public override void OnEnd(LogRecord data)
        {
            if (data.CategoryName != "order-test")
                return;
            ((LoggerProvider)ParentProvider!).ForceFlush(5000);
            data.Attributes = data.Attributes?
                .Select(a => a.Key == "UserEmail" ? new KeyValuePair<string, object?>(a.Key, Scrubbed) : a)
                .ToList();
        }
    }
}
