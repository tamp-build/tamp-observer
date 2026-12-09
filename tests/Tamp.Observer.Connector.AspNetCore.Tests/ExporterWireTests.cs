using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// The real OTLP exporters against an in-process receiver: the configured headers reach the trace, metric AND
/// log exporters, over both http/protobuf (with the per-signal paths) and gRPC.
/// </summary>
public sealed class ExporterWireTests
{
    private const string WireSource = "Tamp.Observer.Connector.WireTest";

    [Fact]
    public async Task Http_protobuf_sends_every_signal_to_its_path_with_the_configured_headers()
    {
        await using var receiver = await OtlpReceiver.StartAsync(grpc: false);

        var received = await ExportOneOfEachAsync(receiver, OtlpExportProtocol.HttpProtobuf,
            "/v1/traces", "/v1/metrics", "/v1/logs");

        foreach (var export in received)
            AssertHeaders(export);
    }

    [Fact]
    public async Task Grpc_sends_every_signal_with_the_configured_headers()
    {
        await using var receiver = await OtlpReceiver.StartAsync(grpc: true);

        var received = await ExportOneOfEachAsync(receiver, OtlpExportProtocol.Grpc,
            "/opentelemetry.proto.collector.trace.v1.TraceService/Export",
            "/opentelemetry.proto.collector.metrics.v1.MetricsService/Export",
            "/opentelemetry.proto.collector.logs.v1.LogsService/Export");

        foreach (var export in received)
            AssertHeaders(export);
    }

    [Fact]
    public async Task Environment_headers_reach_the_exporters_when_no_explicit_headers_are_set()
    {
        await using var receiver = await OtlpReceiver.StartAsync(grpc: false);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(
            TestConfig.From(
                ("OTEL_EXPORTER_OTLP_ENDPOINT", receiver.BaseAddress.ToString()),
                ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"),
                ("OTEL_EXPORTER_OTLP_HEADERS", "Authorization=Bearer%20from-env"),
                ("OTEL_RESOURCE_ATTRIBUTES", "tamp.project.key=wire")),
            o => o.ConfigureTracing(t => t.AddSource(WireSource)));

        await using var provider = services.BuildServiceProvider();
        // Resolve the provider before emitting: a span started while no TracerProvider listens is never recorded, and
        // the export would then carry only the receiver's own instrumented request spans.
        var tracer = provider.GetRequiredService<TracerProvider>();
        EmitSpan();
        tracer.ForceFlush(5000);

        var export = (await receiver.WaitForPathsAsync("/v1/traces"))[0];
        Assert.Equal("Bearer from-env", export.Headers["Authorization"]);
    }

    private static async Task<IReadOnlyList<ReceivedExport>> ExportOneOfEachAsync(
        OtlpReceiver receiver, OtlpExportProtocol protocol, params string[] paths)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, o =>
        {
            o.ProjectKey = "wire";
            o.ServiceName = "wire-svc";
            o.CollectorEndpoint = receiver.BaseAddress.ToString();
            o.Protocol = protocol;
            o.Authorization = new ConnectorSecret("Bearer wire-token==");
            o.Headers["X-Scope"] = new ConnectorSecret("tenant 7%");
            o.ConfigureTracing(t => t.AddSource(WireSource));
        });

        await using var provider = services.BuildServiceProvider();
        var tracer = provider.GetRequiredService<TracerProvider>();
        var meter = provider.GetRequiredService<MeterProvider>();
        var logger = provider.GetRequiredService<LoggerProvider>();

        EmitSpan();
        provider.GetRequiredService<ILoggerFactory>().CreateLogger("wire").LogInformation("one log record");

        tracer.ForceFlush(5000);
        meter.ForceFlush(5000);
        logger.ForceFlush(5000);

        return await receiver.WaitForPathsAsync(paths);
    }

    private static void EmitSpan()
    {
        using var source = new ActivitySource(WireSource);
        using var activity = source.StartActivity("wire-span");
    }

    private static void AssertHeaders(ReceivedExport export)
    {
        Assert.True(export.Headers.TryGetValue("Authorization", out var auth), $"{export.Path} had no Authorization header");
        Assert.Equal("Bearer wire-token==", auth);
        Assert.True(export.Headers.TryGetValue("X-Scope", out var scope), $"{export.Path} had no X-Scope header");
        Assert.Equal("tenant 7%", scope);
    }
}
