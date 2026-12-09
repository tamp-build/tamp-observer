using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.IO.Compression;
using System.Net;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Tamp.Observer.Evaluator;
using Xunit;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// Runs the real OpenTelemetry .NET SDK and its OTLP exporter (HTTP/protobuf) and returns the request body it sends,
/// so the parser is tested against the bytes an instrumented service actually emits rather than a payload built with
/// the evaluator's own schema (TOBS-138). The exporter's HTTP client is given a handler that records the body and
/// answers 200: nothing leaves the process. Each call uses its own provider and a uniquely named source or meter, so
/// tests running in parallel never see each other's telemetry. The body is an Export*ServiceRequest, which is
/// wire-identical to the TracesData/LogsData/MetricsData the collector lands in the raw bucket.
/// </summary>
internal static class SdkOtlpExport
{
    /// <summary>A resource carrying the attributes the admit path keys on.</summary>
    public static ResourceBuilder Resource(
        string projectKey, string service, string version, string environment, string instance = "instance-1") =>
        ResourceBuilder.CreateEmpty()
            .AddService(service, serviceVersion: version, serviceInstanceId: instance)
            .AddAttributes(new Dictionary<string, object>
            {
                [ResourceKeys.ProjectKey] = projectKey,
                [ResourceKeys.DeploymentEnvironment] = environment,
            });

    /// <summary>Exports what <paramref name="record"/> traces on the given source, and returns the one request body.</summary>
    public static byte[] Traces(ResourceBuilder resource, Action<ActivitySource> record)
    {
        var capture = new CaptureHandler();
        var sourceName = "tobs.sdk.traces." + Guid.NewGuid().ToString("N");
        using (var source = new ActivitySource(sourceName))
        using (Sdk.CreateTracerProviderBuilder()
            .SetResourceBuilder(resource)
            .SetSampler(new AlwaysOnSampler())
            .AddSource(sourceName)
            .AddOtlpExporter(o =>
            {
                Configure(o, capture, "traces");
                // Batched with no timed export, so every span goes out in the one export the shutdown flushes.
                o.ExportProcessorType = ExportProcessorType.Batch;
                o.BatchExportProcessorOptions.ScheduledDelayMilliseconds = NoTimedExport;
            })
            .Build())
        {
            record(source);
        }
        return capture.Single("/v1/traces");
    }

    /// <summary>Exports what <paramref name="record"/> logs, and returns the one request body.</summary>
    public static byte[] Logs(ResourceBuilder resource, Action<ILogger> record)
    {
        var capture = new CaptureHandler();
        using (var factory = LoggerFactory.Create(b => b.AddOpenTelemetry(o =>
        {
            o.SetResourceBuilder(resource);
            o.AddOtlpExporter((e, processor) =>
            {
                Configure(e, capture, "logs");
                // Batched with no timed export, so every record goes out in the one export the shutdown flushes.
                processor.ExportProcessorType = ExportProcessorType.Batch;
                processor.BatchExportProcessorOptions.ScheduledDelayMilliseconds = NoTimedExport;
            });
        })))
        {
            record(factory.CreateLogger("tobs.sdk.logs"));
        }
        return capture.Single("/v1/logs");
    }

    /// <summary>
    /// Exports what <paramref name="record"/> measures on the given meter, collected once when the provider shuts
    /// down, and returns the one request body. Histogram instruments named in <paramref name="exponentialHistograms"/>
    /// are aggregated as base-2 exponential histograms instead of explicit-bucket ones.
    /// </summary>
    public static byte[] Metrics(ResourceBuilder resource, Action<Meter> record, params string[] exponentialHistograms)
    {
        var capture = new CaptureHandler();
        var meterName = "tobs.sdk.metrics." + Guid.NewGuid().ToString("N");
        using (var meter = new Meter(meterName, "1.2.3"))
        {
            var builder = Sdk.CreateMeterProviderBuilder().SetResourceBuilder(resource).AddMeter(meterName);
            foreach (var instrument in exponentialHistograms)
                builder = builder.AddView(instrument, new Base2ExponentialBucketHistogramConfiguration());
            using (builder.AddOtlpExporter((e, reader) =>
                {
                    Configure(e, capture, "metrics");
                    // No timed export during the test: the single collect is the one the shutdown performs.
                    reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = NoTimedExport;
                }).Build())
            {
                record(meter);
            }
        }
        return capture.Single("/v1/metrics");
    }

    // An hour: far longer than any test, so the only export is the one the provider's shutdown performs.
    private const int NoTimedExport = 3_600_000;

    private static void Configure(OtlpExporterOptions options, CaptureHandler capture, string signal)
    {
        options.Protocol = OtlpExportProtocol.HttpProtobuf;
        options.Endpoint = new Uri($"http://otlp-capture.invalid/v1/{signal}");
        options.HttpClientFactory = () => new HttpClient(capture, disposeHandler: false);
    }

    /// <summary>Records every request body the exporter sends and answers 200 with an empty body.</summary>
    private sealed class CaptureHandler : HttpMessageHandler
    {
        private readonly List<(string Path, byte[] Body)> _requests = [];

        public byte[] Single(string path)
        {
            lock (_requests)
            {
                var (actualPath, body) = Assert.Single(_requests);
                Assert.Equal(path, actualPath);
                return body;
            }
        }

        // The exporter sends synchronously where the runtime allows it, so both paths record.
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = new MemoryStream();
            request.Content!.ReadAsStream(cancellationToken).CopyTo(body);
            return Record(request, body.ToArray());
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Record(request, await request.Content!.ReadAsByteArrayAsync(cancellationToken));

        private HttpResponseMessage Record(HttpRequestMessage request, byte[] body)
        {
            if (request.Content!.Headers.ContentEncoding.Contains("gzip"))
            {
                using var gz = new GZipStream(new MemoryStream(body), CompressionMode.Decompress);
                using var plain = new MemoryStream();
                gz.CopyTo(plain);
                body = plain.ToArray();
            }
            lock (_requests)
                _requests.Add((request.RequestUri!.AbsolutePath, body));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
        }
    }
}
