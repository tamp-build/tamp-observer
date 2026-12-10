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

    // ----- event time, not arrival time (TOBS-147) -----

    private static string Events(params long[] offsetsMs) =>
        "[" + string.Join(",", offsetsMs.Select(o => $"{{\"type\":3,\"timestamp\":{T0.ToUnixTimeMilliseconds() + o}}}")) + "]";

    [Fact]
    public async Task A_session_spans_its_first_and_last_event_not_when_its_chunk_arrived()
    {
        // One chunk of a 2 s session, received 30 s later: the list showed 0:00 started at the receipt instant
        // while the player showed 0:02.
        var s = await ReplayIngest.AcceptAsync(Project, Chunk(events: Events(0, 500, 2000)), new BlobStore(), new SessionStore(),
            T0.AddSeconds(30), default);

        Assert.Equal((T0, T0.AddSeconds(2)), (s.StartedAtUtc, s.LastEventAtUtc));
    }

    [Fact]
    public async Task Chunks_in_any_order_widen_the_span_and_never_shrink_it()
    {
        var store = new SessionStore();
        var blobs = new BlobStore();
        await ReplayIngest.AcceptAsync(Project, Chunk(events: Events(5000, 9000)), blobs, store, T0.AddSeconds(10), default);

        // A retried earlier chunk arrives last.
        var s = await ReplayIngest.AcceptAsync(Project, Chunk(events: Events(0, 3000)), blobs, store, T0.AddSeconds(20), default);

        Assert.Equal((T0, T0.AddSeconds(9)), (s.StartedAtUtc, s.LastEventAtUtc));
    }

    [Fact]
    public void Event_span_ignores_unusable_timestamps_and_clamps_a_clock_that_runs_ahead()
    {
        var now = T0.AddSeconds(10);
        JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

        Assert.Null(ReplayIngest.EventSpan(Parse("[]"), now));
        Assert.Null(ReplayIngest.EventSpan(Parse("[{\"type\":4},{\"timestamp\":\"soon\"},{\"timestamp\":0},{\"timestamp\":-5},7]"), now));
        Assert.Null(ReplayIngest.EventSpan(Parse("{}"), now));
        // A browser clock an hour ahead reads as the arrival time.
        Assert.Equal((T0, now), ReplayIngest.EventSpan(Parse(Events(0, 3_600_000)), now));
        Assert.Equal((T0.AddSeconds(1), T0.AddSeconds(2)), ReplayIngest.EventSpan(Parse(Events(2000, 1000)), now));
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
    [InlineData(ReplaySessionAttributes.Service, "shop web")]
    [InlineData(ReplaySessionAttributes.Service, "<svc>")]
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
            [ReplaySessionAttributes.Service] = " shop-web ",
        });
        Assert.Equal("shop-web", kept[ReplaySessionAttributes.Service]); // TOBS-161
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

    [Fact]
    public async Task A_chunk_whose_metadata_cannot_be_recorded_is_taken_back_from_the_blob_store()
    {
        // TOBS-125: the read path serves whatever the blob store holds, so a chunk the sender was told failed must not
        // stay there to be served (and then served twice once the sender retries it).
        var blobs = new BlobStore();
        var failure = new ReplaySessionContendedException();
        var store = new SessionStore { Failure = failure };

        var thrown = await Assert.ThrowsAsync<ReplaySessionContendedException>(() =>
            ReplayIngest.AcceptAsync(Project, Chunk(), blobs, store, T0, default));

        Assert.Same(failure, thrown);
        Assert.Empty(blobs.Chunks);
        Assert.Single(blobs.Deleted);
    }

    [Fact]
    public async Task The_original_failure_survives_a_take_back_that_fails_too()
    {
        var blobs = new BlobStore { FailDeletes = true };
        var store = new SessionStore { Failure = new InvalidOperationException("database down") };

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ReplayIngest.AcceptAsync(Project, Chunk(), blobs, store, T0, default));

        Assert.Equal("database down", thrown.Message);
    }

    [Fact]
    public async Task A_chunk_that_lost_a_race_is_counted_on_top_of_the_winner_and_never_moves_time_back()
    {
        // TOBS-125: the store runs the advance again on the metadata another chunk saved first. Everything must come
        // from that metadata: a new session built on the first attempt is thrown away, not saved over the winner.
        var winner = new ReplaySession
        {
            Id = Guid.NewGuid(), SessionId = Session, ProjectId = Project, StartedAtUtc = T0, LastEventAtUtc = T0.AddSeconds(9),
            ChunkCount = 4, EventCount = 40, PayloadBytes = 400,
            Attributes = new Dictionary<string, string> { [ReplaySessionAttributes.Masking] = "strict" },
        };
        var store = new SessionStore { RaceWith = winner };

        var s = await ReplayIngest.AcceptAsync(Project, Chunk(attrs: new() { [ReplaySessionAttributes.Masking] = "none" }),
            new BlobStore(), store, T0.AddSeconds(5), default);

        Assert.Same(winner, s);
        Assert.Equal(5, s.ChunkCount);
        Assert.Equal(42, s.EventCount);
        Assert.Equal(T0, s.StartedAtUtc);
        Assert.Equal(T0.AddSeconds(9), s.LastEventAtUtc);
        Assert.Equal("strict", s.Attributes[ReplaySessionAttributes.Masking]);
    }

    // ----- the credential scan on the session's start URL and user agent (TOBS-233) -----

    private const string Jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";
    private const string NotCaptured = AttributeRedaction.NotCaptured;

    // A start URL with a password in its user information, a token under a sensitive query key next to an ordinary one,
    // and a JWT in its fragment; a user agent carrying a bearer token.
    private const string StartUrlWithCredentials =
        "https://app:s3cr3t@app.example/start?access_token=abc123def&tab=2&api_key=k9&page=1#id_token=" + Jwt;
    private const string UserAgentWithToken = "Mozilla/5.0 (X11) Bearer 9f8e7d6c5b4a39281706f5e4";

    private static ReplayChunkRequest ChunkWithCredentials(string events = "[{\"type\":4},{\"type\":2}]") =>
        new(Session, StartUrlWithCredentials, UserAgentWithToken, JsonDocument.Parse(events).RootElement, null);

    [Fact]
    public async Task With_the_credential_scan_on_the_start_url_and_user_agent_are_stored_masked()
    {
        var s = await ReplayIngest.AcceptAsync(Project, ChunkWithCredentials(), new BlobStore(), new SessionStore(), T0,
            new CredentialScan(enabled: true), default);

        Assert.Equal(
            $"https://{NotCaptured}@app.example/start?access_token={NotCaptured}&tab=2&api_key={NotCaptured}&page=1#id_token={NotCaptured}",
            s.StartUrl);
        Assert.Equal($"Mozilla/5.0 (X11) Bearer {NotCaptured}", s.UserAgent);
    }

    [Fact]
    public async Task With_the_credential_scan_off_the_start_url_and_user_agent_are_stored_as_sent()
    {
        var byDefault = await ReplayIngest.AcceptAsync(Project, ChunkWithCredentials(), new BlobStore(), new SessionStore(), T0, default);
        var off = await ReplayIngest.AcceptAsync(Project, ChunkWithCredentials(), new BlobStore(), new SessionStore(), T0,
            CredentialScan.Off, default);

        foreach (var s in new[] { byDefault, off })
        {
            Assert.Equal(StartUrlWithCredentials, s.StartUrl);
            Assert.Equal(UserAgentWithToken, s.UserAgent);
        }
    }

    [Fact]
    public async Task The_credential_scan_never_touches_the_recorded_events()
    {
        // The events are governed by the recorder's masking level (ADR 0010 section 5): the server stores them byte for
        // byte, credential-shaped text included, whatever the scan says.
        var events = $$$"""[{"type":4,"data":{"href":"https://u:pw@app.example/?token=abc123def"}},{"type":3,"data":{"text":"Bearer {{{Jwt}}}"}}]""";
        var blobs = new BlobStore();

        await ReplayIngest.AcceptAsync(Project, ChunkWithCredentials(events), blobs, new SessionStore(), T0,
            new CredentialScan(enabled: true), default);

        var stored = System.Text.Encoding.UTF8.GetString(Assert.Single(blobs.Chunks));
        Assert.Equal(JsonDocument.Parse(events).RootElement.GetRawText(), stored);
        Assert.DoesNotContain(NotCaptured, stored);
    }

    [Fact]
    public async Task A_later_chunk_masks_nothing_because_it_cannot_set_the_start_url()
    {
        // The start URL and user agent are the first chunk's; a later chunk's are ignored, masked or not.
        var store = new SessionStore();
        var scan = new CredentialScan(enabled: true);
        await ReplayIngest.AcceptAsync(Project, Chunk(), new BlobStore(), store, T0, scan, default);

        var s = await ReplayIngest.AcceptAsync(Project, ChunkWithCredentials(), new BlobStore(), store, T0.AddSeconds(1), scan, default);

        Assert.Equal(2, s.ChunkCount);
        Assert.Equal("https://app.example/start", s.StartUrl);
        Assert.Equal("UA/1.0", s.UserAgent);
    }

    [Theory]
    [InlineData("https://app.example/start?tab=2&input_tokens=5")] // nothing credential-shaped, kept
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36")]
    [InlineData("")]
    public void Masking_keeps_a_value_with_nothing_to_mask(string value)
    {
        Assert.Same(value, ReplayIngest.MaskCredentials(new CredentialScan(enabled: true), value));
    }

    [Fact]
    public void Masking_keeps_an_absent_value_absent()
    {
        Assert.Null(ReplayIngest.MaskCredentials(new CredentialScan(enabled: true), null));
        Assert.Null(ReplayIngest.MaskCredentials(CredentialScan.Off, null));
    }

    private sealed class SessionStore : IReplaySessionStore
    {
        public ReplaySession? Saved { get; private set; }

        /// <summary>Thrown by <see cref="AdvanceAsync"/> instead of saving.</summary>
        public Exception? Failure { get; init; }

        /// <summary>When set, the first advance is given what was stored and then discarded, as if another chunk saved
        /// this session first; the second is given this session.</summary>
        public ReplaySession? RaceWith { get; init; }

        public Task UpsertAsync(ReplaySession session, CancellationToken ct = default)
        {
            Saved = session;
            return Task.CompletedTask;
        }

        public Task<ReplaySession> AdvanceAsync(
            Guid projectId, string sessionId, Func<ReplaySession?, ReplaySession> advance, CancellationToken ct = default)
        {
            if (Failure is not null)
                throw Failure;
            var current = Saved is { } s && s.ProjectId == projectId && s.SessionId == sessionId ? s : null;
            if (RaceWith is not null)
            {
                _ = advance(current);
                current = RaceWith;
            }
            Saved = advance(current);
            return Task.FromResult(Saved);
        }

        public Task<ReplaySession?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
            Task.FromResult(Saved is { } s && s.ProjectId == projectId && s.SessionId == sessionId ? s : null);

        public Task<IReadOnlyList<ReplaySessionSummary>> ListAsync(Guid projectId, int limit = 50, ReplaySessionFilter? filter = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ReplaySessionSummary>>([]);
    }

    private sealed class BlobStore : IReplayBlobStore
    {
        private readonly List<string> _keys = [];

        public List<byte[]> Chunks { get; } = [];
        public List<string> Deleted { get; } = [];
        public bool FailDeletes { get; init; }

        public Task<string> AppendChunkAsync(Guid projectId, string sessionId, ReadOnlyMemory<byte> chunk, CancellationToken ct = default)
        {
            var key = Guid.NewGuid().ToString("N");
            _keys.Add(key);
            Chunks.Add(chunk.ToArray());
            return Task.FromResult(key);
        }

        public Task DeleteChunkAsync(Guid projectId, string sessionId, string chunkKey, CancellationToken ct = default)
        {
            if (FailDeletes)
                throw new IOException("disk gone");
            var i = _keys.IndexOf(chunkKey);
            _keys.RemoveAt(i);
            Chunks.RemoveAt(i);
            Deleted.Add(chunkKey);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<byte[]>> ReadChunksAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<byte[]>>(Chunks);

        public Task<int> DeleteChunksAsync(Guid projectId, string sessionId, DateTimeOffset receivedBefore, CancellationToken ct = default) =>
            Task.FromResult(0);

        public IAsyncEnumerable<ReplayBlobSession> ListSessionsAsync(DateTimeOffset receivedBefore, CancellationToken ct = default) =>
            AsyncEnumerable.Empty<ReplayBlobSession>();
    }
}
