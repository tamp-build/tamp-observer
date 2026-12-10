using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// Synthetic data generator (TOBS-23): pumps fake telemetry into a running tamp-observer so the views light up
// without a real app. Emits error spans (StatusCode=Error + exception.type) that group into Issues (ADR 0015),
// some normal spans for latency, and synthetic rrweb replay sessions over the session front door (ADR 0010).
// All carry tamp.project.key (ADR 0007). Config via env.
//
// Replay is server-triggered and consented (ADR 0011): the front door refuses (403) a chunk of a session nobody asked to
// record. So before posting a session's replay this asks for it to be recorded through the operator endpoint
// (POST /api/projects/{id}/sessions/{session}/recording, TOBS-230) as an Editor or Admin would from the UI, and states the
// host's consent on its chunks, standing in for a host that approved. That needs an access token of an admitted Editor
// or Admin in TI_TOKEN (the API at TI_API, default the origin of TI_REPLAY); without one the replay sessions are skipped
// and the rest of the data is still sent.

var otlp = Env("TI_OTLP", "http://localhost:4317");
var replayUrl = Env("TI_REPLAY", "http://localhost:8080/ingest/replay");
var project = Env("TI_PROJECT", "demo");
var environment = Env("TI_ENV", "prod");
var errorsPer = int.Parse(Env("TI_ERRORS", "25"));
var normalPer = int.Parse(Env("TI_NORMAL", "60"));
var sessionCount = int.Parse(Env("TI_SESSIONS", "5"));
var apiBase = Env("TI_API", new Uri(replayUrl).GetLeftPart(UriPartial.Authority)).TrimEnd('/');
var token = Environment.GetEnvironmentVariable("TI_TOKEN") is { Length: > 0 } t ? t : null;

const string SourceName = "Tamp.Observer.TestIngestor";
string[] services = ["checkout", "catalog", "payments"];
string[] versions = ["1.2.0", "1.3.0"];
string[] errorTypes =
[
    "System.NullReferenceException",
    "System.TimeoutException",
    "Npgsql.PostgresException",
    "System.InvalidOperationException",
];
string[] ops = ["GET /orders", "POST /orders", "GET /catalog/items", "POST /checkout", "GET /payments/status"];

var rng = new Random(1337);
var source = new ActivitySource(SourceName);
var baseTime = DateTime.UtcNow.AddMinutes(-30);
long spanTotal = 0, errorTotal = 0;

Console.WriteLine($"test ingestor -> OTLP {otlp}, project '{project}', env '{environment}'");

foreach (var svc in services)
{
    foreach (var ver in versions)
    {
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(SourceName)
            .SetResourceBuilder(ResourceBuilder.CreateDefault()
                .AddService(serviceName: svc, serviceVersion: ver)
                .AddAttributes(
                [
                    new KeyValuePair<string, object>("tamp.project.key", project),
                    new KeyValuePair<string, object>("deployment.environment", environment),
                ]))
            .AddOtlpExporter(o => o.Endpoint = new Uri(otlp))
            .Build();

        for (var i = 0; i < normalPer; i++)
        {
            var start = baseTime.AddSeconds(rng.Next(0, 1800));
            using var a = source.StartActivity(ops[rng.Next(ops.Length)], ActivityKind.Server, default(ActivityContext), startTime: start);
            if (a is null) continue;
            a.SetEndTime(start.AddMilliseconds(rng.Next(5, 350)));
            a.SetStatus(ActivityStatusCode.Ok);
            spanTotal++;
        }

        for (var i = 0; i < errorsPer; i++)
        {
            var type = errorTypes[rng.Next(errorTypes.Length)];
            var start = baseTime.AddSeconds(rng.Next(0, 1800));
            using var a = source.StartActivity(ops[rng.Next(ops.Length)], ActivityKind.Server, default(ActivityContext), startTime: start);
            if (a is null) continue;
            a.SetTag("exception.type", type);
            a.SetTag("exception.message", $"{type} at {svc} v{ver}");
            a.SetStatus(ActivityStatusCode.Error, "synthetic error");
            a.SetEndTime(start.AddMilliseconds(rng.Next(50, 900)));
            spanTotal++;
            errorTotal++;
        }

        provider.ForceFlush(10_000);
    }
}

Console.WriteLine($"emitted {spanTotal} spans ({errorTotal} errors across {errorTypes.Length} types x {services.Length} services x {versions.Length} versions)");

using var scenarioHttp = new HttpClient();
var recording = new RecordingRequests(scenarioHttp, apiBase, project, token);
if (token is null)
    Console.WriteLine("TI_TOKEN is not set: replay sessions are skipped (the front door stores only sessions asked to be recorded, ADR 0011)");

// Correlated scenarios (TOBS-23 / ADR 0014): a full thread per scenario so the correlation walk lights up end
// to end. One trace (root + db child + error child), error + warn logs ON that trace, and a replay session, all
// sharing a browser-minted tamp.session.id. The error span groups into an Issue whose walk reaches the trace,
// its logs, and the exact session.
// Distinct error types so each scenario is its own Issue whose latest occurrence is the full thread (not merged
// with the standalone bulk errors above).
string[] scenarioErrorTypes =
[
    "Stripe.CardDeclinedException",
    "Payments.GatewayTimeoutException",
    "Checkout.InventoryConflictException",
];
var scenarioCount = int.Parse(Env("TI_SCENARIOS", "6"));
var scenariosSent = 0;
for (var i = 0; i < scenarioCount; i++)
{
    var svc = services[i % services.Length];
    var ver = versions[^1];
    var errorType = scenarioErrorTypes[i % scenarioErrorTypes.Length];
    var sessionId = Guid.NewGuid().ToString();
    var t0 = DateTime.UtcNow.AddSeconds(-rng.Next(5, 90));

    var resource = ResourceBuilder.CreateDefault()
        .AddService(serviceName: svc, serviceVersion: ver)
        .AddAttributes(
        [
            new KeyValuePair<string, object>("tamp.project.key", project),
            new KeyValuePair<string, object>("deployment.environment", environment),
        ]);

    using (var tracer = Sdk.CreateTracerProviderBuilder()
        .AddSource(SourceName).SetResourceBuilder(resource)
        .AddOtlpExporter(o => o.Endpoint = new Uri(otlp)).Build())
    using (var loggerFactory = LoggerFactory.Create(b => b.AddOpenTelemetry(o =>
    {
        o.SetResourceBuilder(resource);
        o.IncludeScopes = true;
        o.IncludeFormattedMessage = true;
        o.AddOtlpExporter(e => e.Endpoint = new Uri(otlp));
    })))
    {
        var logger = loggerFactory.CreateLogger("checkout");
        using (var root = source.StartActivity("POST /checkout", ActivityKind.Server, default(ActivityContext), startTime: t0))
        {
            root?.SetTag("tamp.session.id", sessionId);
            using (var db = source.StartActivity("SELECT orders", ActivityKind.Client, root?.Context ?? default))
            {
                db?.SetStartTime(t0.AddMilliseconds(10));
                db?.SetTag("tamp.session.id", sessionId);
                db?.SetTag("db.system", "postgresql");
                db?.SetEndTime(t0.AddMilliseconds(55));
            }

            using (var err = source.StartActivity("charge card", ActivityKind.Internal, root?.Context ?? default))
            {
                err?.SetStartTime(t0.AddMilliseconds(60));
                err?.SetTag("tamp.session.id", sessionId);
                err?.SetTag("exception.type", errorType);
                err?.SetTag("exception.message", $"{errorType}: card charge declined");
                err?.SetTag("exception.stacktrace", string.Join("\n",
                    $"{errorType}: card charge declined",
                    "   at Payments.ChargeService.Charge(Order order, Card card) in /src/Payments/ChargeService.cs:line 84",
                    "   at Checkout.CheckoutController.Post(CheckoutRequest req) in /src/Checkout/CheckoutController.cs:line 52",
                    "   at Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker.InvokeActionMethodAsync()",
                    "   at System.Runtime.CompilerServices.AsyncTaskMethodBuilder.Start()"));
                err?.SetStatus(ActivityStatusCode.Error, "synthetic scenario error");
                using (logger.BeginScope(new Dictionary<string, object> { ["tamp.session.id"] = sessionId }))
                {
                    logger.LogWarning("retrying card charge for order on {Service}", svc);
                    logger.LogError("card charge failed: {ErrorType}", errorType);
                }
                err?.SetEndTime(t0.AddMilliseconds(230));
            }
            root?.SetEndTime(t0.AddMilliseconds(260));
        }
        tracer.ForceFlush(10_000);
    } // dispose flushes the logs

    if (!await recording.RequestAsync(sessionId))
        continue;
    var body = JsonSerializer.Serialize(new
    {
        sessionId,
        startUrl = $"https://demo.local/{svc}/checkout",
        userAgent = "TestIngestor/1.0 (synthetic)",
        attributes = RecordingRequests.Consented,
        events = SyntheticRrwebEvents(((DateTimeOffset)t0).ToUnixTimeMilliseconds(), svc),
    });
    using var sreq = new HttpRequestMessage(HttpMethod.Post, replayUrl)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };
    sreq.Headers.Add("X-Tamp-Project-Key", project);
    var sresp = await scenarioHttp.SendAsync(sreq);
    if (sresp.IsSuccessStatusCode) scenariosSent++;
    else Console.WriteLine($"scenario session {sessionId[..8]} replay failed: {(int)sresp.StatusCode} {sresp.ReasonPhrase}");
}

Console.WriteLine($"emitted {scenariosSent} correlated scenarios (trace + logs + session, one error each)");

// Synthetic replay sessions over the session front door.
using var http = new HttpClient();
var sessionsSent = 0;
for (var i = 0; i < sessionCount; i++)
{
    var sessionId = Guid.NewGuid().ToString();
    var t0 = DateTimeOffset.UtcNow.AddMinutes(-rng.Next(1, 25)).ToUnixTimeMilliseconds();
    var events = SyntheticRrwebEvents(t0, svc: services[i % services.Length]);
    if (!await recording.RequestAsync(sessionId))
        continue;
    var body = JsonSerializer.Serialize(new
    {
        sessionId,
        startUrl = "https://demo.local/app",
        userAgent = "TestIngestor/1.0 (synthetic)",
        attributes = RecordingRequests.Consented,
        events,
    });
    using var req = new HttpRequestMessage(HttpMethod.Post, replayUrl)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };
    req.Headers.Add("X-Tamp-Project-Key", project);
    var resp = await http.SendAsync(req);
    if (resp.IsSuccessStatusCode) sessionsSent++;
    else Console.WriteLine($"replay session {sessionId[..8]} failed: {(int)resp.StatusCode} {resp.ReasonPhrase}");
}

Console.WriteLine($"posted {sessionsSent}/{sessionCount} replay sessions");
Console.WriteLine("done; allow a few seconds for the evaluator to drain and project Issues.");
return;

static string Env(string key, string fallback) =>
    Environment.GetEnvironmentVariable(key) is { Length: > 0 } v ? v : fallback;

// A minimal, valid rrweb recording (TOBS-147): Meta, a FullSnapshot of a real document (doctype, then html with a
// head and a body holding a heading and a button), then interactions aimed at nodes that exist. rrweb's player needs
// the snapshot's document element to rebuild the page; a Document with no children made it throw ("Cannot read
// properties of null (reading 'insertBefore')"). Node ids: 1 document, 2 doctype, 3 html, 4 head, 5 title, 6 its
// text, 7 body, 8 h1, 9 its text, 10 button, 11 its text. The mutation carries all four lists rrweb reads.
static object[] SyntheticRrwebEvents(long t0, string svc) =>
[
    new { type = 4, data = new { href = $"https://demo.local/{svc}", width = 1280, height = 800 }, timestamp = t0 },
    new
    {
        type = 2,
        data = new
        {
            node = new
            {
                type = 0, id = 1,
                childNodes = new object[]
                {
                    new { type = 1, id = 2, name = "html", publicId = "", systemId = "" },
                    new
                    {
                        type = 2, id = 3, tagName = "html", attributes = new { lang = "en" },
                        childNodes = new object[]
                        {
                            new
                            {
                                type = 2, id = 4, tagName = "head", attributes = new { },
                                childNodes = new object[]
                                {
                                    new
                                    {
                                        type = 2, id = 5, tagName = "title", attributes = new { },
                                        childNodes = new object[] { new { type = 3, id = 6, textContent = $"{svc} checkout" } },
                                    },
                                },
                            },
                            new
                            {
                                type = 2, id = 7, tagName = "body", attributes = new { },
                                childNodes = new object[]
                                {
                                    new
                                    {
                                        type = 2, id = 8, tagName = "h1", attributes = new { },
                                        childNodes = new object[] { new { type = 3, id = 9, textContent = "Checkout" } },
                                    },
                                    new
                                    {
                                        type = 2, id = 10, tagName = "button", attributes = new { type = "button" },
                                        childNodes = new object[] { new { type = 3, id = 11, textContent = "Place order" } },
                                    },
                                },
                            },
                        },
                    },
                },
            },
            initialOffset = new { top = 0, left = 0 },
        },
        timestamp = t0 + 20,
    },
    new { type = 3, data = new { source = 1, positions = new[] { new { x = 120, y = 240, id = 10, timeOffset = 0 } } }, timestamp = t0 + 500 },
    new { type = 3, data = new { source = 2, type = 2, id = 10, x = 130, y = 250 }, timestamp = t0 + 1200 },
    new
    {
        type = 3,
        data = new
        {
            source = 0,
            texts = new[] { new { id = 9, value = "Order placed" } },
            attributes = Array.Empty<object>(),
            removes = Array.Empty<object>(),
            adds = Array.Empty<object>(),
        },
        timestamp = t0 + 2000,
    },
];

/// <summary>
/// Asks the API to record a session (TOBS-230) before its replay is posted, as an operator would from the UI: the
/// project key is resolved to its id once (the project appears when the evaluator has drained the spans above, so the
/// lookup waits for it), then each session is requested with the caller's bearer token. False when the session cannot
/// be recorded: no token, the project never appeared, or the API refused.
/// </summary>
internal sealed class RecordingRequests(HttpClient http, string apiBase, string projectKey, string? token)
{
    /// <summary>The host's consent verdict a recorder states once the host approved (ADR 0011 section 4).</summary>
    public static readonly Dictionary<string, string> Consented = new() { ["tamp.replay.consent"] = "granted" };

    private Guid? _projectId;
    private bool _gaveUp;

    public async Task<bool> RequestAsync(string sessionId)
    {
        if (token is null || await ProjectIdAsync() is not { } projectId)
            return false;
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{apiBase}/api/projects/{projectId}/sessions/{sessionId}/recording");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await http.SendAsync(req);
        if (resp.IsSuccessStatusCode)
            return true;
        Console.WriteLine($"recording request for session {sessionId[..8]} failed: {(int)resp.StatusCode} {resp.ReasonPhrase}");
        return false;
    }

    private async Task<Guid?> ProjectIdAsync()
    {
        if (_projectId is not null || _gaveUp)
            return _projectId;
        for (var attempt = 0; attempt < 30; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{apiBase}/api/projects");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                Console.WriteLine($"project lookup failed: {(int)resp.StatusCode} {resp.ReasonPhrase}; replay sessions are skipped");
                break;
            }
            var projects = await resp.Content.ReadFromJsonAsync<List<ProjectRow>>();
            if (projects?.FirstOrDefault(p => p.Key == projectKey) is { } found)
                return _projectId = found.Id;
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        if (_projectId is null)
            Console.WriteLine($"project '{projectKey}' did not appear; replay sessions are skipped");
        _gaveUp = true;
        return null;
    }

    private sealed record ProjectRow(Guid Id, string Key, string Name);
}
