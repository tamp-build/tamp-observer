using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Exporter;
using OpenTelemetry.Trace;
using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// Unhandled request exceptions land on the request span as an OTel exception event (exception.type,
/// exception.message, exception.stacktrace) with Error status, while the application's own error response is
/// exactly what it would have been without the connector.
/// </summary>
public sealed class ExceptionCaptureTests
{
    private sealed class BoomException(string message) : InvalidOperationException(message);

    private static void MapEndpoints(WebApplication app)
    {
        app.MapGet("/ok", () => "fine");
        app.MapGet("/boom", string () => throw new BoomException("kaboom from the endpoint"));
    }

    private static Task<TestApp> StartAsync(bool withConnector, ActivityCapture? capture, Action<WebApplication>? pipeline = null, Action<IServiceCollection>? services = null) =>
        TestApp.StartAsync(
            b =>
            {
                services?.Invoke(b.Services);
                if (withConnector)
                {
                    b.Services.AddTampObserver(TestConfig.Empty, o =>
                    {
                        o.ProjectKey = "exc";
                        o.ServiceName = "exc-svc";
                        o.CollectorEndpoint = "http://127.0.0.1:9";
                        if (capture is not null)
                            o.ConfigureTracing(t => t.AddProcessor(capture));
                    });
                }
            },
            app =>
            {
                pipeline?.Invoke(app);
                MapEndpoints(app);
            });

    private static async Task<(HttpStatusCode Status, string Body, string? ContentType)> GetAsync(TestApp app, string path)
    {
        using var response = await app.Client.GetAsync(path);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Content.Headers.ContentType?.ToString());
    }

    private static Dictionary<string, object?> SingleExceptionEvent(Activity span)
    {
        var ev = Assert.Single(span.Events, e => e.Name == "exception");
        return ev.Tags.ToDictionary(t => t.Key, t => t.Value);
    }

    // ActivityListeners are process-wide, so a capture also sees the spans of every other app alive in the test
    // process (the baseline app, other test classes). Match on this app's own port.
    private static Task<Activity> RequestSpan(ActivityCapture capture, TestApp app, string path) =>
        capture.WaitForAsync(a =>
            a.Kind == ActivityKind.Server
            && (a.GetTagItem("url.path") as string) == path
            && Equals(a.GetTagItem("server.port"), app.Client.BaseAddress!.Port));

    [Fact]
    public async Task An_exception_escaping_the_pipeline_becomes_an_exception_event_with_error_status()
    {
        var capture = new ActivityCapture();
        await using var app = await StartAsync(withConnector: true, capture);

        var (status, _, _) = await GetAsync(app, "/boom");
        Assert.Equal(HttpStatusCode.InternalServerError, status);

        var span = await RequestSpan(capture, app, "/boom");
        Assert.Equal(ActivityStatusCode.Error, span.Status);

        var attrs = SingleExceptionEvent(span);
        Assert.Equal(typeof(BoomException).FullName, attrs["exception.type"]);
        Assert.Equal("kaboom from the endpoint", attrs["exception.message"]);
        var stack = Assert.IsType<string>(attrs["exception.stacktrace"]);
        Assert.Contains(nameof(BoomException), stack);
        Assert.Contains(nameof(MapEndpoints), stack);
    }

    [Fact]
    public async Task The_unhandled_error_response_is_unchanged_by_the_connector()
    {
        await using var without = await StartAsync(withConnector: false, capture: null);
        await using var with = await StartAsync(withConnector: true, capture: new ActivityCapture());

        Assert.Equal(await GetAsync(without, "/boom"), await GetAsync(with, "/boom"));
        Assert.Equal(await GetAsync(without, "/ok"), await GetAsync(with, "/ok"));
    }

    private sealed class TeapotHandler : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
        {
            httpContext.Response.StatusCode = StatusCodes.Status418ImATeapot;
            httpContext.Response.ContentType = "text/plain";
            await httpContext.Response.WriteAsync("handled by the app: " + exception.GetType().Name, Encoding.UTF8, cancellationToken);
            return true;
        }
    }

    private static void AppHandlesExceptions(IServiceCollection services) => services.AddExceptionHandler<TeapotHandler>();

    private static void UseAppHandler(WebApplication app) => app.UseExceptionHandler(_ => { });

    [Fact]
    public async Task An_exception_the_app_handles_itself_is_still_recorded_and_its_response_is_untouched()
    {
        var capture = new ActivityCapture();
        await using var without = await StartAsync(false, null, UseAppHandler, AppHandlesExceptions);
        await using var with = await StartAsync(true, capture, UseAppHandler, AppHandlesExceptions);

        var expected = await GetAsync(without, "/boom");
        Assert.Equal((HttpStatusCode)StatusCodes.Status418ImATeapot, expected.Status);
        Assert.Equal("handled by the app: " + nameof(BoomException), expected.Body);
        Assert.Equal(expected, await GetAsync(with, "/boom"));

        var span = await RequestSpan(capture, with, "/boom");
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        var attrs = SingleExceptionEvent(span);
        Assert.Equal(typeof(BoomException).FullName, attrs["exception.type"]);
        Assert.Equal("kaboom from the endpoint", attrs["exception.message"]);
        Assert.NotNull(attrs["exception.stacktrace"]);
    }

    [Fact]
    public async Task A_successful_request_gets_no_exception_event()
    {
        var capture = new ActivityCapture();
        await using var app = await StartAsync(withConnector: true, capture);

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/ok")).Status);
        var span = await RequestSpan(capture, app, "/ok");
        Assert.DoesNotContain(span.Events, e => e.Name == "exception");
        Assert.NotEqual(ActivityStatusCode.Error, span.Status);
    }

    [Fact]
    public void Recording_the_same_exception_twice_adds_one_event()
    {
        using var activity = new Activity("op");
        activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        activity.IsAllDataRequested = true;
        activity.Start();
        var ex = new BoomException("once");

        ExceptionAttributes.Record(activity, ex);
        ExceptionAttributes.Record(activity, ex);

        Assert.Single(activity.Events, e => e.Name == "exception");
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Equal(typeof(BoomException).FullName, activity.GetTagItem("error.type"));
    }

    [Fact]
    public async Task End_to_end_an_unhandled_exception_arrives_at_an_OTLP_receiver_as_an_exception_event()
    {
        await using var receiver = await OtlpReceiver.StartAsync(grpc: false);
        var marker = "tobs87-" + Guid.NewGuid().ToString("N");

        await using var app = await TestApp.StartAsync(
            b => b.Services.AddTampObserver(TestConfig.Empty, o =>
            {
                o.ProjectKey = "e2e";
                o.ServiceName = "e2e-svc";
                o.CollectorEndpoint = receiver.BaseAddress.ToString();
                o.Protocol = OtlpExportProtocol.HttpProtobuf;
            }),
            a => a.MapGet("/fail", string () => throw new BoomException(marker)));

        Assert.Equal(HttpStatusCode.InternalServerError, (await app.Client.GetAsync("/fail")).StatusCode);

        // The server span ends just after the response; flush until it has been exported.
        var tracer = app.Services.GetRequiredService<TracerProvider>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        byte[]? payload = null;
        while (payload is null && DateTime.UtcNow < deadline)
        {
            tracer.ForceFlush(2000);
            payload = receiver.Received
                .Where(r => r.Path == "/v1/traces")
                .Select(r => r.Body)
                .FirstOrDefault(b => Contains(b, marker));
            if (payload is null)
                await Task.Delay(100);
        }

        Assert.NotNull(payload);
        // Protobuf carries strings as raw UTF-8, so the OTLP span event's name, attribute keys and values are
        // visible in the wire payload without a decoder.
        Assert.True(Contains(payload!, "exception.type"));
        Assert.True(Contains(payload!, "exception.message"));
        Assert.True(Contains(payload!, "exception.stacktrace"));
        Assert.True(Contains(payload!, typeof(BoomException).FullName!));
        Assert.True(Contains(payload!, "tamp.project.key"));
    }

    private static bool Contains(byte[] haystack, string needle) =>
        haystack.AsSpan().IndexOf(Encoding.UTF8.GetBytes(needle)) >= 0;
}
