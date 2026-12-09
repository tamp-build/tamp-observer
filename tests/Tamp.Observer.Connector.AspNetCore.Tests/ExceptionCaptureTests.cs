using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Exporter;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Logs;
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
        app.MapGet("/boom-generic", string () => throw new GenericBoom<int>("generic kaboom"));
    }

    private static Task<TestApp> StartAsync(
        bool withConnector,
        ActivityCapture? capture,
        Action<WebApplication>? pipeline = null,
        Action<IServiceCollection>? services = null,
        string environment = "Production",
        LogCapture? logs = null) =>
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
                        if (logs is not null)
                            o.ConfigureLogging(l => l.AddProcessor(logs));
                    });
                }
            },
            app =>
            {
                pipeline?.Invoke(app);
                MapEndpoints(app);
            },
            environment);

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

    private sealed class GenericBoom<T>(string message) : Exception(message);

    [Fact]
    public void A_generic_exception_already_recorded_by_its_closed_name_is_not_recorded_again()
    {
        using var activity = new Activity("op");
        activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        activity.IsAllDataRequested = true;
        activity.Start();
        var ex = new GenericBoom<int>("generic");
        // What the OTel instrumentation's RecordException writes: the closed generic FullName.
        activity.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
        {
            ["exception.type"] = ex.GetType().FullName,
            ["exception.message"] = ex.Message,
        }));

        ExceptionAttributes.Record(activity, ex);

        Assert.Single(activity.Events, e => e.Name == "exception");
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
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

    // ----- TOBS-113: the developer exception page (Development) and UseExceptionHandler (Production) -----

    private const string Development = "Development";
    private const string Production = "Production";
    private const string HandlerBody = "handled by the app's exception handler";

    // A plain UseExceptionHandler with a handler pipeline, the shape most apps use in Production.
    private static void UseHandlerPipeline(WebApplication app) =>
        app.UseExceptionHandler(e => e.Run(c => c.Response.WriteAsync(HandlerBody)));

    private static void InstrumentationRecordsExceptions(IServiceCollection services) =>
        services.Configure<AspNetCoreTraceInstrumentationOptions>(o => o.RecordException = true);

    /// <summary>
    /// In Development the developer exception page catches the exception inside the connector's capture middleware,
    /// writes its page and returns, and sets no IExceptionHandlerFeature. In Production UseExceptionHandler does the
    /// same but sets the feature. Either way the request span carries exactly one exception event, Error status with
    /// the exception message as its description, and error.type, so it groups by exception type like every other
    /// occurrence. Exactly one log record carries the exception: the framework's own, with nothing added by the
    /// connector. With the instrumentation's own RecordException on, its event and the connector's are not doubled.
    /// </summary>
    [Theory]
    [InlineData(Development, false)]
    [InlineData(Development, true)]
    [InlineData(Production, false)]
    [InlineData(Production, true)]
    public async Task A_handled_request_exception_is_recorded_once_with_a_status_message(string environment, bool instrumentationRecords)
    {
        var capture = new ActivityCapture();
        var logs = new LogCapture();
        await using var app = await StartAsync(
            withConnector: true,
            capture,
            pipeline: environment == Production ? UseHandlerPipeline : null,
            services: instrumentationRecords ? InstrumentationRecordsExceptions : null,
            environment,
            logs);

        var (status, body, contentType) = await GetAsync(app, "/boom");
        Assert.Equal(HttpStatusCode.InternalServerError, status);
        if (environment == Development)
        {
            // The developer exception page's plain-text form (the client does not ask for HTML).
            Assert.StartsWith("text/plain", contentType);
            Assert.StartsWith(typeof(BoomException).FullName + ": kaboom from the endpoint", body);
        }
        else
        {
            Assert.Equal(HandlerBody, body);
        }

        var span = await RequestSpan(capture, app, "/boom");
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal("kaboom from the endpoint", span.StatusDescription);
        Assert.Equal(typeof(BoomException).FullName, span.GetTagItem("error.type"));
        var attrs = SingleExceptionEvent(span);
        Assert.Equal(typeof(BoomException).FullName, attrs["exception.type"]);
        Assert.Equal("kaboom from the endpoint", attrs["exception.message"]);
        Assert.Contains(nameof(BoomException), Assert.IsType<string>(attrs["exception.stacktrace"]));

        var exceptionLog = Assert.Single(logs.Records, r => r.Exception is not null || r.Attributes.ContainsKey("exception.type"));
        Assert.IsType<BoomException>(exceptionLog.Exception);
        Assert.Equal(LogLevel.Error, exceptionLog.Level);
        Assert.Equal(
            environment == Development
                ? "Microsoft.AspNetCore.Diagnostics.DeveloperExceptionPageMiddleware"
                : "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware",
            exceptionLog.Category);
    }

    [Fact]
    public async Task The_developer_exception_page_is_unchanged_by_the_connector()
    {
        await using var without = await StartAsync(withConnector: false, capture: null, environment: Development);
        await using var with = await StartAsync(withConnector: true, capture: new ActivityCapture(), environment: Development);

        var expected = await GetAsync(without, "/boom");
        var actual = await GetAsync(with, "/boom");
        Assert.Equal(expected.Status, actual.Status);
        Assert.Equal(expected.ContentType, actual.ContentType);
        // The page's text form opens with the exception's own "Type: message" line. The rest varies between any two
        // apps whatever the connector does: the stack trace's framework frames depend on whether a diagnostic
        // listener is active anywhere in the process, and the header list carries each app's port and trace context.
        Assert.Equal(FirstLine(expected.Body), FirstLine(actual.Body));
        Assert.Equal(typeof(BoomException).FullName + ": kaboom from the endpoint", FirstLine(actual.Body));
        Assert.Contains(nameof(MapEndpoints), actual.Body);
        Assert.Contains("HEADERS", actual.Body);
        Assert.Equal(await GetAsync(without, "/ok"), await GetAsync(with, "/ok"));
    }

    [Fact]
    public async Task A_successful_request_in_Development_gets_no_exception_event()
    {
        var capture = new ActivityCapture();
        await using var app = await StartAsync(withConnector: true, capture, environment: Development);

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/ok")).Status);
        var span = await RequestSpan(capture, app, "/ok");
        Assert.DoesNotContain(span.Events, e => e.Name == "exception");
        Assert.NotEqual(ActivityStatusCode.Error, span.Status);
    }

    [Fact]
    public async Task The_developer_page_filter_only_notes_the_exception_and_always_renders_the_page()
    {
        var context = new DefaultHttpContext();
        var ex = new BoomException("noted");
        var calls = 0;

        await new DeveloperPageExceptionCapture().HandleExceptionAsync(
            new ErrorContext(context, ex),
            e =>
            {
                calls++;
                Assert.Same(context, e.HttpContext);
                Assert.Same(ex, e.Exception);
                return Task.CompletedTask;
            });

        Assert.Equal(1, calls);
        Assert.Same(ex, context.Features.Get<DeveloperPageExceptionFeature>()?.Error);
    }

    // ----- TOBS-121: an exception that escapes the pipeline (Production, no exception handler) -----

    /// <summary>
    /// With no exception handler, the exception leaves the connector's middleware and hosting reports it afterwards;
    /// the ASP.NET Core instrumentation reacts by clearing the status description and, with RecordException on, by
    /// adding a second exception event. The connector records the escaped exception as the span ends instead, so the
    /// span carries Error status with the exception message as its description, the open-generic error.type and
    /// exactly one exception event, and so does what a processor added through ConfigureTracing sees in OnEnd.
    /// </summary>
    [Theory]
    [InlineData("/boom", false)]
    [InlineData("/boom", true)]
    [InlineData("/boom-generic", false)]
    [InlineData("/boom-generic", true)]
    public async Task An_escaping_exception_keeps_its_status_message_and_is_recorded_once(string path, bool instrumentationRecords)
    {
        var (type, message) = path == "/boom"
            ? (typeof(BoomException).FullName!, "kaboom from the endpoint")
            : (typeof(GenericBoom<>).FullName!, "generic kaboom");
        var capture = new ActivityCapture();
        await using var app = await StartAsync(
            withConnector: true,
            capture,
            services: instrumentationRecords ? InstrumentationRecordsExceptions : null,
            environment: Production);

        Assert.Equal(HttpStatusCode.InternalServerError, (await GetAsync(app, path)).Status);

        var span = await RequestSpan(capture, app, path);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(message, span.StatusDescription);
        Assert.Equal(type, span.GetTagItem("error.type"));
        var attrs = SingleExceptionEvent(span);
        Assert.Equal(message, attrs["exception.message"]);
        if (!instrumentationRecords)
            Assert.Equal(type, attrs["exception.type"]);

        // The adopter's processor runs after the connector's, so it already saw the finished span.
        Assert.Equal(new SpanAtEnd(ActivityStatusCode.Error, message, type, 1), capture.AtEnd[span]);
    }

    [Fact]
    public void The_escaped_exception_processor_leaves_a_span_with_no_noted_exception_alone()
    {
        using var activity = new Activity("op");
        activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        activity.IsAllDataRequested = true;
        activity.Start();
        activity.SetStatus(ActivityStatusCode.Error, "set by someone else");
        activity.SetTag("error.type", "500");
        activity.Stop();

        using var processor = new EscapedExceptionProcessor();
        processor.OnEnd(activity);

        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Equal("set by someone else", activity.StatusDescription);
        Assert.Equal("500", activity.GetTagItem("error.type"));
        Assert.Empty(activity.Events);
    }

    [Fact]
    public void The_escaped_exception_processor_records_a_noted_exception_once()
    {
        using var activity = new Activity("op");
        activity.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        activity.IsAllDataRequested = true;
        activity.Start();
        var ex = new BoomException("noted on the span");
        EscapedExceptionProcessor.Note(activity, ex);
        // What the instrumentation does when hosting reports the escaped exception.
        activity.AddException(ex);
        activity.SetStatus(ActivityStatusCode.Error);
        activity.Stop();

        using var processor = new EscapedExceptionProcessor();
        processor.OnEnd(activity);

        Assert.Single(activity.Events, e => e.Name == "exception");
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Equal("noted on the span", activity.StatusDescription);
        Assert.Equal(typeof(BoomException).FullName, activity.GetTagItem("error.type"));
    }

    private static string FirstLine(string body) => body.Split('\n')[0].TrimEnd('\r');

    private static bool Contains(byte[] haystack, string needle) =>
        haystack.AsSpan().IndexOf(Encoding.UTF8.GetBytes(needle)) >= 0;
}
