using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The credential scan at the replay front door end to end (TOBS-233), against a real database and blob store: with
/// <c>OBSERVER_CREDENTIAL_SCAN_ENABLED</c> on, a session's start URL and user agent are stored masked and read back
/// masked; off (the shared host, the default), they are stored as sent. The recorded events are stored byte for byte
/// either way: the recorder's masking level governs them, not the server.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class ReplayCredentialScanEndpointTests(PostgresApiFixture fx)
{
    private const string KeyHeader = "X-Tamp-Project-Key";
    private const string NotCaptured = AttributeRedaction.NotCaptured;
    private const string Jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";

    private const string StartUrl = "https://app:s3cr3t@app.example/start?access_token=abc123def&tab=2#id_token=" + Jwt;
    private const string UserAgent = "Mozilla/5.0 (X11) Bearer 9f8e7d6c5b4a39281706f5e4";
    private const string MaskedStartUrl = "https://" + NotCaptured + "@app.example/start?access_token=" + NotCaptured + "&tab=2#id_token=" + NotCaptured;
    private const string MaskedUserAgent = "Mozilla/5.0 (X11) Bearer " + NotCaptured;

    // Events that hold credential-shaped text of their own, as a recorder below strict could send them.
    private static readonly string Events =
        $$$"""[{"type":4,"timestamp":1765360000000,"data":{"href":"https://u:pw@app.example/?token=abc123def"}},{"type":3,"timestamp":1765360001000,"data":{"text":"Bearer {{{Jwt}}}"}}]""";

    private static object Chunk(string sessionId) => new
    {
        sessionId,
        startUrl = StartUrl,
        userAgent = UserAgent,
        events = JsonDocument.Parse(Events).RootElement,
        attributes = new Dictionary<string, string> { ["tamp.masking.level"] = "inputs" },
    };

    private async Task<(SessionDetailView Detail, JsonElement Events, ReplaySessionSummaryWire Listed)> SendAndReadAsync(
        HttpClient browser, Project project)
    {
        browser.DefaultRequestHeaders.Add(KeyHeader, project.Key);
        var sessionId = Guid.NewGuid().ToString();

        var sent = await browser.PostAsJsonAsync("/ingest/replay", Chunk(sessionId));
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);

        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        var detail = (await viewer.GetFromJsonAsync<SessionDetailView>($"/api/projects/{project.Id}/sessions/{sessionId}"))!;
        var events = await viewer.GetFromJsonAsync<JsonElement>($"/api/projects/{project.Id}/sessions/{sessionId}/events");
        var listed = Assert.Single((await viewer.GetFromJsonAsync<List<ReplaySessionSummaryWire>>($"/api/projects/{project.Id}/sessions"))!);
        return (detail, events, listed);
    }

    [Fact]
    public async Task With_the_scan_on_the_start_url_and_user_agent_are_stored_masked_and_the_events_as_sent()
    {
        var project = await fx.NewProjectAsync();
        await using var scanning = fx.Boot((CredentialScan.EnabledKey, "1"));
        using var browser = scanning.CreateClient();

        var (detail, events, listed) = await SendAndReadAsync(browser, project);

        Assert.Equal(MaskedStartUrl, detail.StartUrl);
        Assert.Equal(MaskedUserAgent, detail.UserAgent);
        Assert.Equal(MaskedStartUrl, listed.StartUrl);
        Assert.Equal(MaskedUserAgent, listed.UserAgent);
        AssertEventsAsSent(events);
    }

    [Fact]
    public async Task With_the_scan_off_by_default_everything_is_stored_as_sent()
    {
        var project = await fx.NewProjectAsync();
        using var browser = fx.Anonymous();

        var (detail, events, listed) = await SendAndReadAsync(browser, project);

        Assert.Equal(StartUrl, detail.StartUrl);
        Assert.Equal(UserAgent, detail.UserAgent);
        Assert.Equal(StartUrl, listed.StartUrl);
        Assert.Equal(UserAgent, listed.UserAgent);
        AssertEventsAsSent(events);
    }

    [Fact]
    public void A_scan_setting_that_does_not_read_refuses_to_start_the_api()
    {
        var ex = Assert.ThrowsAny<Exception>(() => fx.Boot((CredentialScan.EnabledKey, "maybe")));

        var messages = new List<string>();
        for (Exception? e = ex; e is not null; e = e.InnerException)
            messages.Add(e.Message);
        Assert.Contains(messages, m => m.Contains("OBSERVER_CREDENTIAL_SCAN_ENABLED must be 1, true, on or yes", StringComparison.Ordinal));
    }

    private static void AssertEventsAsSent(JsonElement events)
    {
        var expected = JsonDocument.Parse(Events).RootElement;
        Assert.Equal(expected.GetArrayLength(), events.GetArrayLength());
        Assert.True(JsonElement.DeepEquals(expected, events), $"events changed: {events.GetRawText()}");
        Assert.DoesNotContain(NotCaptured, events.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>The fields of the session list this test reads.</summary>
    public sealed record ReplaySessionSummaryWire(string SessionId, string? StartUrl, string? UserAgent);
}
