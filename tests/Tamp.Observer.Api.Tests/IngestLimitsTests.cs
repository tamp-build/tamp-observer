using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The browser front doors' caps (TOBS-125): an oversize replay chunk or client batch is refused with 413 before
/// anything is stored or relayed, a batch with too many events is refused with 413, and over-long strings in a batch
/// are cut rather than costing the batch. The cap checks run before the project key is resolved, so these need no
/// database.
/// </summary>
public sealed class IngestLimitsTests
{
    private const string KeyHeader = "X-Tamp-Project-Key";
    private const int Mb = 1024 * 1024;

    [Fact]
    public void Limits_default_when_unset_or_invalid_and_read_valid_values()
    {
        Assert.Equal(IngestLimits.Default, IngestLimits.From(_ => null));
        Assert.Equal(16L * Mb, IngestLimits.Default.ReplayMaxChunkBytes);
        Assert.Equal(1024L * 1024, IngestLimits.Default.ClientMaxBatchBytes);
        Assert.Equal(100, IngestLimits.Default.ClientMaxEvents);
        Assert.Equal(16384, IngestLimits.Default.ClientMaxFieldChars);

        var set = new Dictionary<string, string>
        {
            [IngestLimits.ReplayMaxChunkKey] = " 4 ",
            [IngestLimits.ClientMaxBatchKey] = "64",
            [IngestLimits.ClientMaxEventsKey] = "10",
            [IngestLimits.ClientMaxFieldKey] = "512",
        };
        Assert.Equal(new IngestLimits(4L * Mb, 64L * 1024, 10, 512), IngestLimits.From(set.GetValueOrDefault));

        var invalid = new Dictionary<string, string>
        {
            [IngestLimits.ReplayMaxChunkKey] = "0",
            [IngestLimits.ClientMaxBatchKey] = "lots",
            [IngestLimits.ClientMaxEventsKey] = "-5",
            [IngestLimits.ClientMaxFieldKey] = "255",
        };
        Assert.Equal(IngestLimits.Default, IngestLimits.From(invalid.GetValueOrDefault));
        Assert.Equal(IngestLimits.Default, IngestLimits.From(new Dictionary<string, string>
        {
            [IngestLimits.ReplayMaxChunkKey] = "257",
            [IngestLimits.ClientMaxBatchKey] = "65537",
            [IngestLimits.ClientMaxEventsKey] = "10001",
            [IngestLimits.ClientMaxFieldKey] = "1048577",
        }.GetValueOrDefault));
    }

    [Fact]
    public void Clip_cuts_long_strings_to_the_cap_with_an_ellipsis_and_never_splits_a_surrogate_pair()
    {
        Assert.Null(ClientTelemetryLimits.ClipText(null, 4));
        Assert.Equal("abcd", ClientTelemetryLimits.ClipText("abcd", 4));
        Assert.Equal("abc…", ClientTelemetryLimits.ClipText("abcde", 4));
        // "ab" + an emoji (two chars): cutting at 3 chars would keep half of it.
        var clipped = ClientTelemetryLimits.ClipText("ab\U0001F600cd", 4)!;
        Assert.Equal("ab…", clipped);
        Assert.True(clipped.Length <= 4);
    }

    [Fact]
    public void A_batch_is_clipped_field_by_field_and_its_identity_is_left_alone()
    {
        var longText = new string('x', 300);
        var body = new ClientTelemetryRequest(longText, longText,
            [new ClientEvent(longText, longText, longText, longText, 500, longText, 1, "Some.Exception")],
            ServiceName: "shop-web", ServiceVersion: "1.0", DeploymentEnvironment: "prod");

        var clipped = ClientTelemetryLimits.Clip(body, 256);

        var e = Assert.Single(clipped.Events);
        foreach (var text in new[] { clipped.SessionId, clipped.UserAgent, e.Kind, e.Level, e.Message, e.Url, e.Stack })
        {
            Assert.Equal(256, text!.Length);
            Assert.EndsWith("…", text, StringComparison.Ordinal);
        }
        Assert.Equal(500, e.Status);
        Assert.Equal("Some.Exception", e.ExceptionType);
        Assert.Equal(("shop-web", "1.0", "prod"), (clipped.ServiceName, clipped.ServiceVersion, clipped.DeploymentEnvironment));
    }

    private static ApiFactory Factory(params (string Key, string Value)[] settings) =>
        new(settings: settings.ToDictionary(s => s.Key, s => s.Value));

    private static string ReplayChunkOfSize(int bytes)
    {
        var head = $"{{\"sessionId\":\"{Guid.NewGuid()}\",\"events\":[{{\"type\":3,\"pad\":\"";
        const string tail = "\"}]}";
        return head + new string('a', bytes - head.Length - tail.Length) + tail;
    }

    [Fact]
    public async Task A_replay_chunk_over_the_cap_is_refused_with_413()
    {
        using var app = Factory((IngestLimits.ReplayMaxChunkKey, "1"));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(KeyHeader, "any-key");

        var response = await client.PostAsync("/ingest/replay", new StringContent(ReplayChunkOfSize(Mb + 1), Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("Replay chunk too large", problem!.Title);
        Assert.Contains("1 MB", problem.Detail, StringComparison.Ordinal);
        Assert.Empty(app.Replays.Sessions);
    }

    [Fact]
    public async Task A_replay_chunk_over_the_cap_without_a_length_is_refused_with_413()
    {
        using var app = Factory((IngestLimits.ReplayMaxChunkKey, "1"));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(KeyHeader, "any-key");

        var response = await client.PostAsync("/ingest/replay", new UnsizedJson(ReplayChunkOfSize(Mb + 1)));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task A_replay_chunk_at_the_cap_is_read()
    {
        // No key: a body the cap let through reaches the key check and answers 401.
        using var app = Factory((IngestLimits.ReplayMaxChunkKey, "1"));
        using var client = app.CreateClient();

        var response = await client.PostAsync("/ingest/replay", new UnsizedJson(ReplayChunkOfSize(Mb)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("{not json", "application/json", HttpStatusCode.BadRequest)]
    [InlineData("null", "application/json", HttpStatusCode.BadRequest)]
    [InlineData("", "application/json", HttpStatusCode.BadRequest)]
    [InlineData("{\"sessionId\":\"x\",\"events\":[]}", "text/plain", HttpStatusCode.UnsupportedMediaType)]
    public async Task A_replay_body_that_does_not_bind_is_refused_as_before(string body, string mediaType, HttpStatusCode expected)
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(KeyHeader, "any-key");

        var response = await client.PostAsync("/ingest/replay", new StringContent(body, Encoding.UTF8, mediaType));

        Assert.Equal(expected, response.StatusCode);
    }

    private static ClientTelemetryRequest Batch(int events, string message = "boom") =>
        new("s", "ua", Enumerable.Range(0, events).Select(i => new ClientEvent("error", "error", message, "/", null, null, i)).ToArray());

    [Fact]
    public async Task A_client_batch_with_too_many_events_is_refused_with_413()
    {
        using var app = Factory((IngestLimits.ClientMaxEventsKey, "3"));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(KeyHeader, "any-key");

        var refused = await client.PostAsJsonAsync("/ingest/client", Batch(4));
        var accepted = await client.PostAsJsonAsync("/ingest/client", Batch(3));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("Client batch too large", problem!.Title);
        Assert.Contains("at most 3 events", problem.Detail, StringComparison.Ordinal);
        // Within the cap the floor's no-relay answer is unchanged.
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
    }

    [Fact]
    public async Task A_client_batch_over_the_size_cap_is_refused_with_413()
    {
        using var app = Factory((IngestLimits.ClientMaxBatchKey, "1"));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(KeyHeader, "any-key");

        var response = await client.PostAsJsonAsync("/ingest/client", Batch(1, new string('m', 2048)));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("1 KB", problem!.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_client_batch_with_an_over_long_field_is_still_accepted()
    {
        using var app = Factory((IngestLimits.ClientMaxFieldKey, "256"));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(KeyHeader, "any-key");

        var response = await client.PostAsJsonAsync("/ingest/client", Batch(1, new string('m', 5000)));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    /// <summary>A JSON body sent without a Content-Length, so the cap has to be enforced while reading.</summary>
    private sealed class UnsizedJson : HttpContent
    {
        private readonly byte[] _bytes;

        public UnsizedJson(string text)
        {
            _bytes = Encoding.UTF8.GetBytes(text);
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
