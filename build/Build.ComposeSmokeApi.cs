using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// The half of <see cref="ComposeSmoke"/> that talks HTTP to the stack (ADR 0001, TOBS-229): OTLP into the collector, a
/// sign-in at the bundled Dex as a person would make it, and the reads the UI makes through the api with that token.
/// </summary>
partial class Build
{
    // The bundled Dex's dev user and the SPA's public client, as deploy/dex/config.yaml publishes them. Dev only: they
    // sign in to an in-memory Dex on a private loopback port that the smoke removes again.
    const string ComposeSmokeDevEmail = "dev@tamp.local";
    const string ComposeSmokeDevPassword = "password";
    const string ComposeSmokeClientId = "tamp-observer";
    const string ComposeSmokeIssuerHost = "id.localhost";

    // The SPA's redirect URI (its origin root), registered for the client. The smoke never follows it: the code is
    // read off the redirect Dex answers with, as the browser would carry it there.
    const string ComposeSmokeRedirectUri = "http://localhost:8080/";

    // Redirects are followed by hand, so each hop can be checked to stay on the smoke's own Dex; cookies are kept
    // across the sign-in as a browser keeps them.
    static HttpClient ComposeSmokeHttp() =>
        new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true, CookieContainer = new CookieContainer() })
        {
            Timeout = TimeSpan.FromSeconds(15),
        };

    string ComposeSmokeApi => $"http://127.0.0.1:{ComposeSmokeApiPort}";
    string ComposeSmokeDex => $"http://127.0.0.1:{ComposeSmokeDexPort}";

    // Neither the api nor Dex has a compose healthcheck, so `up --wait` only says they started: wait until both answer.
    async Task ComposeSmokeAnswering(HttpClient http, CancellationToken ct)
    {
        var issuer = "";
        var answering = await ComposeSmokePoll(TimeSpan.FromSeconds(90), async () =>
        {
            using var health = await http.GetAsync($"{ComposeSmokeApi}/health", ct);
            using var discovery = await http.GetAsync($"{ComposeSmokeDex}/dex/.well-known/openid-configuration", ct);
            if (!health.IsSuccessStatusCode || !discovery.IsSuccessStatusCode)
                return false;
            using var doc = JsonDocument.Parse(await discovery.Content.ReadAsStringAsync(ct));
            issuer = doc.RootElement.GetProperty("issuer").GetString() ?? "";
            return true;
        }, ct);
        if (!answering)
            throw new InvalidOperationException(
                "ComposeSmoke: the api's /health or Dex's discovery document did not answer within 90 s of `up`.");
        if (!issuer.StartsWith($"http://{ComposeSmokeIssuerHost}:", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"ComposeSmoke: Dex issues tokens as '{issuer}', not on {ComposeSmokeIssuerHost}, the name the smoke "
                + "points the api at.");
    }

    // The authorization code flow with PKCE, as the SPA runs it (frontend/src/lib/auth.ts), driven over HTTP: open the
    // authorize URL, follow Dex to its password form, post the dev user's credentials, follow the approval to the
    // redirect and exchange its code. Returns the id token, which is what the SPA sends to the api.
    async Task<string> ComposeSmokeSignIn(HttpClient http, CancellationToken ct)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Guid.NewGuid().ToString("N");
        var authorize = new Uri($"{ComposeSmokeDex}/dex/auth?client_id={ComposeSmokeClientId}"
            + $"&redirect_uri={Uri.EscapeDataString(ComposeSmokeRedirectUri)}&response_type=code"
            + $"&scope={Uri.EscapeDataString("openid profile email")}&state={state}"
            + $"&code_challenge={challenge}&code_challenge_method=S256");

        var (formPage, formUrl) = await ComposeSmokeFollow(http, new HttpRequestMessage(HttpMethod.Get, authorize), ct);
        if (formPage is null)
            throw new InvalidOperationException("ComposeSmoke: Dex redirected straight back without asking for a password.");
        var action = Regex.Match(formPage, "<form[^>]*\\saction=\"([^\"]*)\"", RegexOptions.IgnoreCase);
        if (!action.Success)
            throw new InvalidOperationException($"ComposeSmoke: no login form on Dex's page at {formUrl}.");
        var post = new HttpRequestMessage(HttpMethod.Post, ComposeSmokeOnDex(formUrl, WebUtility.HtmlDecode(action.Groups[1].Value)))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["login"] = ComposeSmokeDevEmail,
                ["password"] = ComposeSmokeDevPassword,
            }),
        };
        var (stuck, callback) = await ComposeSmokeFollow(http, post, ct);
        if (stuck is not null)
            throw new InvalidOperationException($"ComposeSmoke: Dex did not accept the dev user's sign-in; it stayed on {callback}.");

        var query = System.Web.HttpUtility.ParseQueryString(callback.Query);
        if (query["state"] != state || query["code"] is not { Length: > 0 } code)
            throw new InvalidOperationException($"ComposeSmoke: Dex's redirect carries no code for this sign-in: {callback}.");

        using var token = await http.PostAsync($"{ComposeSmokeDex}/dex/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = ComposeSmokeRedirectUri,
            ["client_id"] = ComposeSmokeClientId,
            ["code_verifier"] = verifier,
        }), ct);
        var body = await token.Content.ReadAsStringAsync(ct);
        if (!token.IsSuccessStatusCode)
            throw new InvalidOperationException($"ComposeSmoke: Dex refused the code exchange: {(int)token.StatusCode} {body}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("id_token").GetString()
            ?? throw new InvalidOperationException("ComposeSmoke: Dex's token response has no id_token.");
    }

    // Follows redirects on the smoke's Dex until a page (returned with its URL) or the client's redirect URI (returned as
    // the URL, with no page). A hop anywhere else fails rather than being followed.
    async Task<(string? Page, Uri Url)> ComposeSmokeFollow(HttpClient http, HttpRequestMessage request, CancellationToken ct)
    {
        for (var hop = 0; hop < 10; hop++)
        {
            var url = request.RequestUri!;
            using var response = await http.SendAsync(request, ct);
            request.Dispose();
            var status = (int)response.StatusCode;
            if (status is < 300 or >= 400)
            {
                var page = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"ComposeSmoke: Dex answered {status} at {url}: {page}");
                return (page, url);
            }
            var location = response.Headers.Location
                ?? throw new InvalidOperationException($"ComposeSmoke: Dex redirected from {url} without a Location.");
            var next = location.IsAbsoluteUri ? location : new Uri(url, location);
            if (next.ToString().StartsWith(ComposeSmokeRedirectUri, StringComparison.Ordinal))
                return (null, next);
            request = new HttpRequestMessage(HttpMethod.Get, ComposeSmokeOnDex(url, next.ToString()));
        }
        throw new InvalidOperationException("ComposeSmoke: Dex redirected more than 10 times during the sign-in.");
    }

    // Resolves a link Dex gave against the page it was on, and refuses one that leaves the smoke's own Dex (an absolute
    // link on the issuer's host would reach whatever Dex this host publishes on that port).
    Uri ComposeSmokeOnDex(Uri page, string link)
    {
        var target = new Uri(page, link);
        if (target.GetLeftPart(UriPartial.Authority) != ComposeSmokeDex)
            throw new InvalidOperationException($"ComposeSmoke: Dex sent the sign-in to {target}, off the smoke's own Dex.");
        return target;
    }

    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // Reads the span and the log back as the signed-in user, through the api endpoints the UI uses: who am I, the project
    // list, the trace view and the logs explorer. Returns how long after `sent` each became visible.
    async Task<(TimeSpan Span, TimeSpan Log)> ComposeSmokeReadBack(
        HttpClient http, string idToken, string project, string marker, string traceId, Stopwatch sent, CancellationToken ct)
    {
        async Task<JsonDocument?> Get(string path)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ComposeSmokeApi}/{path}");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", idToken);
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"ComposeSmoke: the api answered {(int)response.StatusCode} to GET /{path} "
                    + $"{response.Headers.WwwAuthenticate} {body}".TrimEnd());
            return JsonDocument.Parse(body);
        }

        using (var me = await Get("api/me") ?? throw new InvalidOperationException("ComposeSmoke: the api has no /api/me."))
        {
            var email = me.RootElement.GetProperty("email").GetString();
            if (email != ComposeSmokeDevEmail || !me.RootElement.GetProperty("admitted").GetBoolean())
                throw new InvalidOperationException($"ComposeSmoke: the api sees the token as '{email}', not the admitted dev user.");
        }

        Guid projectId;
        using (var projects = await Get("api/projects") ?? throw new InvalidOperationException("ComposeSmoke: the api has no /api/projects."))
        {
            projectId = projects.RootElement.EnumerateArray()
                .Where(p => p.GetProperty("key").GetString() == project)
                .Select(p => p.GetProperty("id").GetGuid())
                .FirstOrDefault();
            if (projectId == Guid.Empty)
                throw new InvalidOperationException($"ComposeSmoke: the api lists no project '{project}' to the dev user.");
        }

        var nowNanos = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        var window = $"start={nowNanos - 15L * 60 * 1_000_000_000}&end={nowNanos + 15L * 60 * 1_000_000_000}";
        TimeSpan? span = null, log = null;
        var visible = await ComposeSmokePoll(TimeSpan.FromSeconds(90), async () =>
        {
            if (span is null)
            {
                using var trace = await Get($"api/projects/{projectId}/traces/{traceId}");
                if (trace is not null && trace.RootElement.GetProperty("spans").EnumerateArray()
                        .Any(s => s.GetProperty("name").GetString() == marker))
                    span = sent.Elapsed;
            }
            if (log is null)
            {
                using var logs = await Get($"api/projects/{projectId}/logs?{window}&q={Uri.EscapeDataString(marker)}&limit=10");
                if (logs is not null && logs.RootElement.GetProperty("logs").EnumerateArray()
                        .Any(l => l.GetProperty("body").GetString() == marker))
                    log = sent.Elapsed;
            }
            return span is not null && log is not null;
        }, ct);
        if (!visible)
            throw new InvalidOperationException($"ComposeSmoke: within 90 s the api showed the signed-in user "
                + $"{(span is null ? "no span" : "the span")} and {(log is null ? "no log" : "the log")}.");
        return (span!.Value, log!.Value);
    }

    // Tries the probe every half second until it holds or the budget runs out. A request that cannot connect yet counts
    // as "not yet"; any other failure is the smoke's answer and propagates.
    static async Task<bool> ComposeSmokePoll(TimeSpan budget, Func<Task<bool>> probe, CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (await probe())
                    return true;
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }
            if (deadline.Elapsed >= budget)
                return false;
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }
    }

    static object SmokeResource(string project) => new
    {
        attributes = new object[]
        {
            new { key = "service.name", value = new { stringValue = "compose-smoke" } },
            new { key = "tamp.project.key", value = new { stringValue = project } },
        },
    };

    Task SendSmokeSpan(HttpClient http, string project, string marker, string traceId, CancellationToken ct)
    {
        var end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        return SendSmokeOtlp(http, "traces", "span", new
        {
            resourceSpans = new[]
            {
                new
                {
                    resource = SmokeResource(project),
                    scopeSpans = new[]
                    {
                        new
                        {
                            scope = new { name = "compose-smoke" },
                            spans = new[]
                            {
                                new
                                {
                                    traceId,
                                    spanId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)),
                                    name = marker,
                                    kind = 2,
                                    startTimeUnixNano = (end - 5_000_000).ToString(),
                                    endTimeUnixNano = end.ToString(),
                                },
                            },
                        },
                    },
                },
            },
        }, ct);
    }

    Task SendSmokeLog(HttpClient http, string project, string marker, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        return SendSmokeOtlp(http, "logs", "log", new
        {
            resourceLogs = new[]
            {
                new
                {
                    resource = SmokeResource(project),
                    scopeLogs = new[]
                    {
                        new
                        {
                            scope = new { name = "compose-smoke" },
                            logRecords = new[]
                            {
                                new { timeUnixNano = now.ToString(), severityNumber = 9, severityText = "INFO", body = new { stringValue = marker } },
                            },
                        },
                    },
                },
            },
        }, ct);
    }

    async Task SendSmokeOtlp(HttpClient http, string signal, string what, object payload, CancellationToken ct)
    {
        using var response = await http.PostAsync($"http://127.0.0.1:{ComposeSmokeOtlpPort}/v1/{signal}",
            new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"), ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"ComposeSmoke: the collector refused the OTLP {what}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(ct)}");
    }
}
