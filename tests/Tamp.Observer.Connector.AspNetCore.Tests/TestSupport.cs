using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// Configuration built only from the given pairs. Tests never read the process environment: CI itself exports
/// OTEL_EXPORTER_OTLP_* for the build's own telemetry, and that must not leak into connector assertions.
/// </summary>
internal static class TestConfig
{
    public static IConfiguration From(params (string Key, string Value)[] pairs) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(pairs.Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)))
            .Build();

    public static IConfiguration Empty => From();
}

/// <summary>The exception-related state of a span as a processor saw it in OnEnd.</summary>
internal sealed record SpanAtEnd(ActivityStatusCode Status, string? StatusDescription, string? ErrorType, int ExceptionEvents);

/// <summary>Collects finished spans in process.</summary>
internal sealed class ActivityCapture : BaseProcessor<Activity>
{
    public ConcurrentQueue<Activity> Ended { get; } = new();

    /// <summary>
    /// Each span's state at the moment this processor's OnEnd ran. <see cref="Ended"/> holds the live Activity, which
    /// a processor running later could still change; this is what an adopter's processor (and the exporter after it)
    /// actually saw.
    /// </summary>
    public ConcurrentDictionary<Activity, SpanAtEnd> AtEnd { get; } = new();

    public override void OnEnd(Activity data)
    {
        AtEnd[data] = new SpanAtEnd(
            data.Status,
            data.StatusDescription,
            data.GetTagItem("error.type") as string,
            data.Events.Count(e => e.Name == "exception"));
        Ended.Enqueue(data);
    }

    public async Task<Activity> WaitForAsync(Func<Activity, bool> match, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < deadline)
        {
            var hit = Ended.FirstOrDefault(match);
            if (hit is not null)
                return hit;
            await Task.Delay(20);
        }

        throw new TimeoutException("No matching span ended in time.");
    }
}

/// <summary>A copy of a log record taken at emit time (the SDK pools and reuses LogRecord instances).</summary>
internal sealed record CapturedLog(string? Category, LogLevel Level, string? Body, IReadOnlyDictionary<string, object?> Attributes, Exception? Exception = null);

/// <summary>Collects emitted log records in process.</summary>
internal sealed class LogCapture : BaseProcessor<LogRecord>
{
    public ConcurrentQueue<CapturedLog> Records { get; } = new();

    public override void OnEnd(LogRecord data)
    {
        var attributes = new Dictionary<string, object?>();
        foreach (var kv in data.Attributes ?? [])
            attributes[kv.Key] = kv.Value;
#pragma warning disable CS0618 // LogLevel is the simplest severity view for assertions.
        Records.Enqueue(new CapturedLog(data.CategoryName, data.LogLevel, data.FormattedMessage ?? data.Body, attributes, data.Exception));
#pragma warning restore CS0618
    }
}

/// <summary>A plain ILogger provider that keeps every line, for asserting the connector's own log output.</summary>
internal sealed class ListLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<(string Category, LogLevel Level, string Message)> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new ListLogger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class ListLogger(ListLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner.Lines.Enqueue((category, logLevel, formatter(state, exception)));
    }
}

/// <summary>One request an <see cref="OtlpReceiver"/> received.</summary>
internal sealed record ReceivedExport(string Path, IReadOnlyDictionary<string, string> Headers, byte[] Body);

/// <summary>
/// A tiny in-process OTLP receiver on a loopback port: HTTP/1.1 for http/protobuf, cleartext HTTP/2 for gRPC.
/// It accepts every export with an empty success response and records path, headers and body.
/// </summary>
internal sealed class OtlpReceiver : IAsyncDisposable
{
    private readonly WebApplication _app;

    public ConcurrentQueue<ReceivedExport> Received { get; } = new();

    public Uri BaseAddress { get; }

    private OtlpReceiver(WebApplication app, Uri baseAddress)
    {
        _app = app;
        BaseAddress = baseAddress;
    }

    public static async Task<OtlpReceiver> StartAsync(bool grpc)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
            k.Listen(IPAddress.Loopback, 0, l => l.Protocols = grpc ? HttpProtocols.Http2 : HttpProtocols.Http1));
        var app = builder.Build();

        OtlpReceiver? receiver = null;
        app.Run(async context =>
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body);
            var headers = context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            receiver!.Received.Enqueue(new ReceivedExport(context.Request.Path.Value ?? "", headers, body.ToArray()));

            if (grpc)
            {
                // An empty Export*ServiceResponse: one uncompressed gRPC frame of length 0, then grpc-status 0.
                context.Response.ContentType = "application/grpc";
                await context.Response.Body.WriteAsync(new byte[5]);
                context.Response.AppendTrailer("grpc-status", "0");
            }
            else
            {
                context.Response.ContentType = "application/x-protobuf";
            }
        });

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        receiver = new OtlpReceiver(app, new Uri(address));
        return receiver;
    }

    public async Task<IReadOnlyList<ReceivedExport>> WaitForPathsAsync(params string[] paths)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var hits = paths.Select(p => Received.FirstOrDefault(r => r.Path == p)).ToList();
            if (hits.All(h => h is not null))
                return hits!;
            await Task.Delay(50);
        }

        var seen = string.Join(", ", Received.Select(r => r.Path).Distinct());
        throw new TimeoutException($"Expected exports on [{string.Join(", ", paths)}]; saw [{seen}].");
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>A minimal ASP.NET Core app on a loopback Kestrel port, for exercising real request handling.</summary>
internal sealed class TestApp : IAsyncDisposable
{
    private readonly WebApplication _app;

    public HttpClient Client { get; }

    public IServiceProvider Services => _app.Services;

    private TestApp(WebApplication app, Uri baseAddress)
    {
        _app = app;
        Client = new HttpClient { BaseAddress = baseAddress };
    }

    /// <param name="environment">The host environment. In Development, <c>WebApplication</c> adds the developer
    /// exception page to the pipeline itself, exactly as it does in a real app.</param>
    public static async Task<TestApp> StartAsync(Action<WebApplicationBuilder> configureServices, Action<WebApplication> configureApp, string environment = "Production")
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        configureServices(builder);
        var app = builder.Build();
        configureApp(app);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TestApp(app, new Uri(address));
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
