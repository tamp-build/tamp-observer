using System.Text.Json;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The replay front door (ADR 0010, TOBS-63): chunk validation, metadata advance, and the session attributes a
/// capture states about itself. Only well-formed known attributes are kept, the first claim wins, and nothing is
/// defaulted: an attribute the capture did not send stays absent (unknown).
/// </summary>
public sealed class ReplayIngestTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private const string Session = "33333333-3333-3333-3333-333333333333";
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static ReplayChunkRequest Chunk(string events = "[{\"type\":4},{\"type\":2}]", Dictionary<string, string>? attrs = null,
        string sessionId = Session) =>
        new(sessionId, "https://app.example/start", "UA/1.0", JsonDocument.Parse(events).RootElement, attrs);

    [Fact]
    public void Validate_refuses_bad_session_ids_and_non_array_events()
    {
        Assert.Null(ReplayIngest.Validate(Chunk()));
        Assert.Equal("sessionId must be a UUID", ReplayIngest.Validate(Chunk(sessionId: "not-a-uuid")));
        Assert.Equal("events must be a JSON array", ReplayIngest.Validate(Chunk(events: "{}")));
    }

    [Fact]
    public async Task First_chunk_creates_the_session_and_keeps_stated_attributes()
    {
        var store = new SessionStore();
        var blobs = new BlobStore();

        var s = await ReplayIngest.AcceptAsync(Project, Chunk(attrs: new()
        {
            [ReplaySessionAttributes.Masking] = "Inputs",
            [ReplaySessionAttributes.Identity] = "off",
            [ReplaySessionAttributes.Environment] = "prod",
            [ReplaySessionAttributes.Version] = "web 1.8.2",
            [ReplaySessionAttributes.Viewport] = "1920x1080",
        }), blobs, store, T0, default);

        Assert.Same(s, store.Saved);
        Assert.Equal(Session, s.SessionId);
        Assert.Equal(Project, s.ProjectId);
        Assert.Equal(T0, s.StartedAtUtc);
        Assert.Equal(1, s.ChunkCount);
        Assert.Equal(2, s.EventCount);
        Assert.Equal("https://app.example/start", s.StartUrl);
        Assert.Equal("UA/1.0", s.UserAgent);
        Assert.Equal("inputs", s.Attributes[ReplaySessionAttributes.Masking]);
        Assert.Equal("off", s.Attributes[ReplaySessionAttributes.Identity]);
        Assert.Equal("prod", s.Attributes[ReplaySessionAttributes.Environment]);
        Assert.Equal("web 1.8.2", s.Attributes[ReplaySessionAttributes.Version]);
        Assert.Equal("1920x1080", s.Attributes[ReplaySessionAttributes.Viewport]);
        Assert.Single(blobs.Chunks);
    }

    [Fact]
    public async Task Later_chunks_advance_counts_but_cannot_rewrite_a_claim()
    {
        var store = new SessionStore();
        var blobs = new BlobStore();
        await ReplayIngest.AcceptAsync(Project, Chunk(attrs: new() { [ReplaySessionAttributes.Masking] = "strict" }), blobs, store, T0, default);

        var s = await ReplayIngest.AcceptAsync(Project, Chunk(events: "[{\"type\":3}]", attrs: new()
        {
            [ReplaySessionAttributes.Masking] = "none",
            [ReplaySessionAttributes.Identity] = "full",
        }), blobs, store, T0.AddSeconds(5), default);

        Assert.Equal(2, s.ChunkCount);
        Assert.Equal(3, s.EventCount);
        Assert.Equal(T0, s.StartedAtUtc);
        Assert.Equal(T0.AddSeconds(5), s.LastEventAtUtc);
        Assert.Equal("strict", s.Attributes[ReplaySessionAttributes.Masking]); // first claim wins
        Assert.Equal("full", s.Attributes[ReplaySessionAttributes.Identity]);  // first time stated
        Assert.Equal(2, blobs.Chunks.Count);
        Assert.True(s.PayloadBytes > 0);
    }

    [Fact]
    public async Task Without_attributes_nothing_is_defaulted()
    {
        var s = await ReplayIngest.AcceptAsync(Project, Chunk(), new BlobStore(), new SessionStore(), T0, default);

        Assert.Empty(s.Attributes);
    }

    [Theory]
    [InlineData(ReplaySessionAttributes.Masking, "partial")]
    [InlineData(ReplaySessionAttributes.Masking, "  ")]
    [InlineData(ReplaySessionAttributes.Identity, "named")]
    [InlineData(ReplaySessionAttributes.Environment, "<script>")]
    [InlineData(ReplaySessionAttributes.Environment, "-leading-dash")]
    [InlineData(ReplaySessionAttributes.Version, "this-version-label-is-far-too-long-to-be-a-version-label-of-anything")]
    [InlineData(ReplaySessionAttributes.Viewport, "1920 x 1080")]
    [InlineData(ReplaySessionAttributes.Viewport, "0x0")]
    [InlineData("enduser.id", "someone@example.com")]
    [InlineData("authorization", "Bearer abc")]
    public void Sanitize_drops_unknown_keys_and_malformed_values(string key, string value)
    {
        Assert.Empty(ReplaySessionAttributes.Sanitize(new Dictionary<string, string> { [key] = value }));
    }

    [Fact]
    public void Sanitize_normalizes_privacy_values_and_tolerates_null()
    {
        Assert.Empty(ReplaySessionAttributes.Sanitize(null));
        var kept = ReplaySessionAttributes.Sanitize(new Dictionary<string, string>
        {
            [ReplaySessionAttributes.Masking] = " STRICT ",
            [ReplaySessionAttributes.Identity] = "Pseudonymous-Hash",
            [ReplaySessionAttributes.Environment] = " staging ",
        });
        Assert.Equal("strict", kept[ReplaySessionAttributes.Masking]);
        Assert.Equal("pseudonymous-hash", kept[ReplaySessionAttributes.Identity]);
        Assert.Equal("staging", kept[ReplaySessionAttributes.Environment]);
    }

    [Fact]
    public async Task A_non_string_attribute_is_dropped_not_fatal_to_the_chunk()
    {
        // Bound the way the front door binds it (web defaults, read from a stream in small buffers, so the converter
        // sees a partial reader): the number, boolean, null and nested values are dropped, the string claim
        // survives, and the chunk is stored.
        const string json = $$$"""
            {"sessionId":"{{{Session}}}","events":[{"type":4}],
             "attributes":{"tamp.masking.level":"inputs","browser.viewport":1280,"service.version":2,
                           "deployment.environment":true,"tamp.identity.mode":null,"x":{"y":"z"},"w":["v"]}}
            """;
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        var body = (await JsonSerializer.DeserializeAsync<ReplayChunkRequest>(stream,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { DefaultBufferSize = 16 }))!;

        Assert.Equal(new Dictionary<string, string> { [ReplaySessionAttributes.Masking] = "inputs" }, body.Attributes);
        Assert.Null(ReplayIngest.Validate(body));
        var blobs = new BlobStore();
        var s = await ReplayIngest.AcceptAsync(Project, body, blobs, new SessionStore(), T0, default);
        Assert.Single(blobs.Chunks);
        Assert.Equal(1, s.ChunkCount);
        Assert.Equal("inputs", Assert.Single(s.Attributes).Value);
    }

    [Theory]
    [InlineData("\"attributes\":\"inputs\"")]
    [InlineData("\"attributes\":[\"inputs\"]")]
    [InlineData("\"attributes\":42")]
    [InlineData("\"attributes\":null")]
    public void Attributes_that_are_not_an_object_read_as_none(string attributes)
    {
        var body = JsonSerializer.Deserialize<ReplayChunkRequest>(
            $"{{\"sessionId\":\"{Session}\",\"events\":[],{attributes}}}", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Null(body.Attributes);
        Assert.Null(ReplayIngest.Validate(body));
    }

    [Fact]
    public async Task Ingest_route_binds_a_non_string_attribute_instead_of_answering_400()
    {
        // No project key, so a body that binds reaches the handler and gets 401. A body the binder rejected would
        // never reach it and would answer 400: this pins the real pipeline, not just the converter.
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var response = await client.PostAsync("/ingest/replay", new StringContent(
            $"{{\"sessionId\":\"{Session}\",\"events\":[],\"attributes\":{{\"browser.viewport\":1280,\"x\":{{\"y\":[1]}},\"tamp.masking.level\":\"inputs\"}}}}",
            System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Ingest_route_refuses_without_a_project_key()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var response = await client.PostAsync("/ingest/replay",
            new StringContent($"{{\"sessionId\":\"{Session}\",\"events\":[]}}", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private sealed class SessionStore : IReplaySessionStore
    {
        public ReplaySession? Saved { get; private set; }

        public Task UpsertAsync(ReplaySession session, CancellationToken ct = default)
        {
            Saved = session;
            return Task.CompletedTask;
        }

        public Task<ReplaySession?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
            Task.FromResult(Saved is { } s && s.ProjectId == projectId && s.SessionId == sessionId ? s : null);

        public Task<IReadOnlyList<ReplaySessionSummary>> ListAsync(Guid projectId, int limit = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ReplaySessionSummary>>([]);
    }

    private sealed class BlobStore : IReplayBlobStore
    {
        public List<byte[]> Chunks { get; } = [];

        public Task AppendChunkAsync(Guid projectId, string sessionId, ReadOnlyMemory<byte> chunk, CancellationToken ct = default)
        {
            Chunks.Add(chunk.ToArray());
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<byte[]>> ReadChunksAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<byte[]>>(Chunks);
    }
}
