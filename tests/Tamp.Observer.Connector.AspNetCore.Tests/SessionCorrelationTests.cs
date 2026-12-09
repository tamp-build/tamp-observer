using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;
using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// The server half of the session-id correlation (ADR 0010 section 4, TOBS-22): a request carrying the browser's
/// session id (header, else cookie) gets <c>tamp.session.id</c> on its span and on the spans and logs written
/// inside it, so a server error links to the replay.
/// </summary>
public sealed class SessionCorrelationTests
{
    private const string SessionA = "6f1c2a0e-1111-4c4c-9a9a-0123456789ab";
    private const string SessionB = "0b0e8d2c-2222-4d4d-8b8b-ba9876543210";
    private const string InnerSource = "Tamp.Observer.Connector.Tests.Session";

    private static readonly ActivitySource Inner = new(InnerSource);

    private static Task<TestApp> StartAsync(ActivityCapture spans, LogCapture logs, bool captureSessionId = true) =>
        TestApp.StartAsync(
            b => b.Services.AddTampObserver(TestConfig.Empty, o =>
            {
                o.ProjectKey = "sess";
                o.ServiceName = "sess-svc";
                o.CollectorEndpoint = "http://127.0.0.1:9";
                o.CaptureSessionId = captureSessionId;
                o.ConfigureTracing(t => t.AddSource(InnerSource).AddProcessor(spans));
                o.ConfigureLogging(l => l.AddProcessor(logs));
            }),
            app => app.MapGet("/work", (ILoggerFactory loggers) =>
            {
                using (Inner.StartActivity("inner-work"))
                    loggers.CreateLogger("Session.Test").LogWarning("did the work");
                return "done";
            }));

    private static async Task GetAsync(TestApp app, string? header = null, string? cookie = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/work");
        if (header is not null)
            request.Headers.Add("X-Tamp-Session-Id", header);
        if (cookie is not null)
            request.Headers.Add("Cookie", $"tamp_session_id={cookie}");
        using var response = await app.Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    private static Task<Activity> RequestSpanAsync(ActivityCapture spans) =>
        spans.WaitForAsync(a => a.Kind == ActivityKind.Server && a.DisplayName.Contains("/work", StringComparison.Ordinal));

    private static async Task<CapturedLog> WorkLogAsync(LogCapture logs)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var hit = logs.Records.FirstOrDefault(r => r.Category == "Session.Test");
            if (hit is not null)
                return hit;
            await Task.Delay(20);
        }

        throw new TimeoutException("The endpoint's log record was not emitted.");
    }

    [Fact]
    public async Task The_cookie_stamps_the_request_span_inner_spans_and_logs()
    {
        var spans = new ActivityCapture();
        var logs = new LogCapture();
        await using var app = await StartAsync(spans, logs);

        await GetAsync(app, cookie: SessionA);

        Assert.Equal(SessionA, (await RequestSpanAsync(spans)).GetTagItem("tamp.session.id"));
        var inner = await spans.WaitForAsync(a => a.DisplayName == "inner-work");
        Assert.Equal(SessionA, inner.GetTagItem("tamp.session.id"));
        Assert.Equal(SessionA, (await WorkLogAsync(logs)).Attributes["tamp.session.id"]);
    }

    [Fact]
    public async Task The_header_stamps_the_request_and_wins_over_the_cookie()
    {
        var spans = new ActivityCapture();
        var logs = new LogCapture();
        await using var app = await StartAsync(spans, logs);

        await GetAsync(app, header: SessionB, cookie: SessionA);

        Assert.Equal(SessionB, (await RequestSpanAsync(spans)).GetTagItem("tamp.session.id"));
        Assert.Equal(SessionB, (await WorkLogAsync(logs)).Attributes["tamp.session.id"]);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("short", null)]
    [InlineData("has spaces in it", null)]
    [InlineData(null, "bad;value<script>")]
    public async Task No_or_malformed_session_id_stamps_nothing(string? header, string? cookie)
    {
        var spans = new ActivityCapture();
        var logs = new LogCapture();
        await using var app = await StartAsync(spans, logs);

        await GetAsync(app, header, cookie);

        Assert.Null((await RequestSpanAsync(spans)).GetTagItem("tamp.session.id"));
        Assert.Null((await spans.WaitForAsync(a => a.DisplayName == "inner-work")).GetTagItem("tamp.session.id"));
        Assert.False((await WorkLogAsync(logs)).Attributes.ContainsKey("tamp.session.id"));
    }

    [Fact]
    public async Task A_malformed_header_falls_back_to_a_valid_cookie()
    {
        var spans = new ActivityCapture();
        var logs = new LogCapture();
        await using var app = await StartAsync(spans, logs);

        await GetAsync(app, header: "x", cookie: SessionA);

        Assert.Equal(SessionA, (await RequestSpanAsync(spans)).GetTagItem("tamp.session.id"));
    }

    [Fact]
    public async Task CaptureSessionId_off_leaves_requests_unstamped()
    {
        var spans = new ActivityCapture();
        var logs = new LogCapture();
        await using var app = await StartAsync(spans, logs, captureSessionId: false);

        await GetAsync(app, cookie: SessionA);

        Assert.Null((await RequestSpanAsync(spans)).GetTagItem("tamp.session.id"));
        Assert.False((await WorkLogAsync(logs)).Attributes.ContainsKey("tamp.session.id"));
        Assert.DoesNotContain(app.Services.GetServices<IStartupFilter>(), f => f is SessionCorrelationStartupFilter);
    }

    [Fact]
    public void CaptureSessionId_defaults_to_on_and_registers_the_middleware()
    {
        Assert.True(new TampObserverConnectorOptions().CaptureSessionId);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, o =>
        {
            o.ProjectKey = "sess";
            o.CollectorEndpoint = "http://127.0.0.1:9";
        });
        using var provider = services.BuildServiceProvider();
        var filters = provider.GetServices<IStartupFilter>().ToList();
        // Outermost first: the session is ambient by the time the exception capture runs.
        Assert.True(filters.FindIndex(f => f is SessionCorrelationStartupFilter)
            < filters.FindIndex(f => f is ExceptionCaptureStartupFilter));
    }

    [Fact]
    public void The_ambient_session_is_restored_when_its_scope_ends()
    {
        Assert.Null(SessionCorrelation.Current);
        using (SessionCorrelation.Enter(SessionA))
        {
            using (SessionCorrelation.Enter(SessionB))
                Assert.Equal(SessionB, SessionCorrelation.Current);
            Assert.Equal(SessionA, SessionCorrelation.Current);
        }

        Assert.Null(SessionCorrelation.Current);
    }

    [Fact]
    public void FromRequest_prefers_a_valid_header_then_a_valid_cookie()
    {
        var context = new DefaultHttpContext();
        Assert.Null(SessionCorrelation.FromRequest(context.Request));

        context.Request.Headers.Cookie = $"tamp_session_id={SessionA}";
        Assert.Equal(SessionA, SessionCorrelation.FromRequest(context.Request));

        context.Request.Headers["X-Tamp-Session-Id"] = $"  {SessionB}  ";
        Assert.Equal(SessionB, SessionCorrelation.FromRequest(context.Request));
    }

    [Theory]
    [InlineData("6f1c2a0e-1111-4c4c-9a9a-0123456789ab", true)]
    [InlineData("abcdefgh", true)]
    [InlineData("a.b_c-d.e", true)]
    [InlineData("abcdefg", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("abc def ghi", false)]
    [InlineData("abcdefgh=", false)]
    [InlineData("sessíon-id-1", false)]
    public void Only_well_formed_session_ids_are_accepted(string? value, bool valid)
    {
        Assert.Equal(valid, SessionCorrelationNames.IsValid(value));
    }

    [Fact]
    public void Session_ids_longer_than_the_limit_are_refused()
    {
        Assert.True(SessionCorrelationNames.IsValid(new string('a', SessionCorrelationNames.MaxLength)));
        Assert.False(SessionCorrelationNames.IsValid(new string('a', SessionCorrelationNames.MaxLength + 1)));
    }

    [Fact]
    public void The_log_processor_keeps_an_attribute_the_record_already_carries()
    {
        var logs = new LogCapture();
        using var factory = LoggerFactory.Create(b => b.AddOpenTelemetry(o =>
        {
            o.AddProcessor(new SessionIdLogProcessor());
            o.AddProcessor(logs);
        }));
        var logger = factory.CreateLogger("Session.Test");

        using (SessionCorrelation.Enter(SessionA))
        {
            logger.LogWarning("explicit {tamp.session.id}", SessionB);
            logger.LogWarning("ambient only");
        }

        logger.LogWarning("outside");

        var records = logs.Records.ToList();
        Assert.Equal(SessionB, records[0].Attributes["tamp.session.id"]);
        Assert.Equal(SessionA, records[1].Attributes["tamp.session.id"]);
        Assert.False(records[2].Attributes.ContainsKey("tamp.session.id"));
    }

    [Fact]
    public void The_span_processor_keeps_a_tag_the_span_already_carries()
    {
        var processor = new SessionIdSpanProcessor();
        using var explicitSpan = new Activity("explicit").SetTag("tamp.session.id", SessionB);
        using var plain = new Activity("plain");

        using (SessionCorrelation.Enter(SessionA))
        {
            processor.OnStart(explicitSpan);
            processor.OnStart(plain);
        }

        using var outside = new Activity("outside");
        processor.OnStart(outside);

        Assert.Equal(SessionB, explicitSpan.GetTagItem("tamp.session.id"));
        Assert.Equal(SessionA, plain.GetTagItem("tamp.session.id"));
        Assert.Null(outside.GetTagItem("tamp.session.id"));
    }
}
