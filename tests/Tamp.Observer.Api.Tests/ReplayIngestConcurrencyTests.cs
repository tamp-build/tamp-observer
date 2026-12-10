using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The replay front door under concurrent chunks of one session (TOBS-125), against a real database and the real
/// filesystem blob store. Every accepted chunk must be counted exactly once in the session metadata, concurrent
/// first chunks must converge on one session rather than fail on its unique index, and the stored events must be
/// exactly the events of the accepted chunks (no blob left behind by a request that failed).
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class ReplayIngestConcurrencyTests(PostgresApiFixture fx)
{
    private const string KeyHeader = "X-Tamp-Project-Key";
    private const int Concurrent = 10;

    private HttpClient Browser(Project project)
    {
        var browser = fx.Anonymous();
        browser.DefaultRequestHeaders.Add(KeyHeader, project.Key);
        return browser;
    }

    // Chunk i carries i + 1 events, so a lost or doubled chunk shows in the event total, not just the chunk count.
    private static object Chunk(string sessionId, int i) => new
    {
        sessionId,
        startUrl = "/start",
        events = Enumerable.Range(0, i + 1).Select(n => new { type = 3, chunk = i, n }).ToArray(),
        attributes = new Dictionary<string, string>
        {
            ["tamp.masking.level"] = "strict",
            [PostgresApiFixture.ReplayConsent.Key] = PostgresApiFixture.ReplayConsent.Value,
        },
    };

    private static int EventsIn(IEnumerable<int> chunks) => chunks.Sum(i => i + 1);

    private async Task<HttpStatusCode[]> SendConcurrentlyAsync(HttpClient browser, string sessionId, IEnumerable<int> chunks)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = chunks.Select(i => Task.Run(async () =>
        {
            await start.Task;
            using var response = await browser.PostAsJsonAsync("/ingest/replay", Chunk(sessionId, i));
            return response.StatusCode;
        })).ToArray();
        start.SetResult();
        return await Task.WhenAll(sends);
    }

    private async Task<(SessionDetailView Row, int StoredEvents)> ReadBackAsync(Project project, string sessionId)
    {
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        var rows = (await viewer.GetFromJsonAsync<List<SessionListItem>>($"/api/projects/{project.Id}/sessions"))!;
        Assert.Equal(sessionId, Assert.Single(rows).SessionId);
        var row = (await viewer.GetFromJsonAsync<SessionDetailView>($"/api/projects/{project.Id}/sessions/{sessionId}"))!;
        using var events = JsonDocument.Parse(await viewer.GetStringAsync($"/api/projects/{project.Id}/sessions/{sessionId}/events"));
        return (row, events.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Concurrent_first_chunks_converge_on_one_session_and_all_count()
    {
        var project = await fx.NewProjectAsync();
        using var browser = Browser(project);
        var sessionId = Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(project.Id, sessionId);
        var chunks = Enumerable.Range(0, Concurrent).ToArray();

        var statuses = await SendConcurrentlyAsync(browser, sessionId, chunks);

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.Accepted, s));
        var (row, stored) = await ReadBackAsync(project, sessionId);
        Assert.Equal(Concurrent, row.ChunkCount);
        Assert.Equal(EventsIn(chunks), row.EventCount);
        Assert.Equal(EventsIn(chunks), stored);
        Assert.Equal("strict", row.Attributes!["tamp.masking.level"]);
    }

    [Fact]
    public async Task Concurrent_later_chunks_are_all_counted()
    {
        var project = await fx.NewProjectAsync();
        using var browser = Browser(project);
        var sessionId = Guid.NewGuid().ToString();
        await fx.TriggerReplayAsync(project.Id, sessionId);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsJsonAsync("/ingest/replay", Chunk(sessionId, 0))).StatusCode);
        var later = Enumerable.Range(1, Concurrent).ToArray();

        var statuses = await SendConcurrentlyAsync(browser, sessionId, later);

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.Accepted, s));
        var (row, stored) = await ReadBackAsync(project, sessionId);
        Assert.Equal(Concurrent + 1, row.ChunkCount);
        Assert.Equal(EventsIn([0, .. later]), row.EventCount);
        Assert.Equal(EventsIn([0, .. later]), stored);
        Assert.True(row.PayloadBytes > 0);
    }
}
