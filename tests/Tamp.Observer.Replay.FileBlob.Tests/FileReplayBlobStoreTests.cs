using System.Text;
using Tamp.Observer.Replay.FileBlob;
using Xunit;

namespace Tamp.Observer.Replay.FileBlob.Tests;

/// <summary>
/// Fast unit tests for the filesystem replay blob store (ADR 0010): chunks round-trip in arrival order, and a
/// non-UUID session id is rejected so a client string can never escape the storage root. Fast lane.
/// </summary>
public sealed class FileReplayBlobStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tamp-replay-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Chunks_round_trip_in_arrival_order()
    {
        var store = new FileReplayBlobStore(_root);
        var project = Guid.NewGuid();
        var session = Guid.NewGuid().ToString();

        await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[1,2]"));
        await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[3]"));
        await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[4,5,6]"));

        var chunks = await store.ReadChunksAsync(project, session);

        Assert.Equal(3, chunks.Count);
        Assert.Equal("[1,2]", Encoding.UTF8.GetString(chunks[0]));
        Assert.Equal("[3]", Encoding.UTF8.GetString(chunks[1]));
        Assert.Equal("[4,5,6]", Encoding.UTF8.GetString(chunks[2]));
    }

    [Fact]
    public async Task Unknown_session_reads_empty()
    {
        var store = new FileReplayBlobStore(_root);
        Assert.Empty(await store.ReadChunksAsync(Guid.NewGuid(), Guid.NewGuid().ToString()));
    }

    [Fact]
    public async Task Non_uuid_session_is_rejected()
    {
        var store = new FileReplayBlobStore(_root);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.AppendChunkAsync(Guid.NewGuid(), "../escape", Encoding.UTF8.GetBytes("[]")));
    }

    [Fact]
    public async Task A_chunk_is_taken_back_by_the_key_it_was_stored_under()
    {
        // TOBS-125: the front door takes back a chunk whose metadata could not be recorded.
        var store = new FileReplayBlobStore(_root);
        var project = Guid.NewGuid();
        var session = Guid.NewGuid().ToString();
        await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[1]"));
        var key = await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[2]"));

        await store.DeleteChunkAsync(project, session, key);
        await store.DeleteChunkAsync(project, session, key); // already gone: not an error

        Assert.Equal("[1]", Encoding.UTF8.GetString(Assert.Single(await store.ReadChunksAsync(project, session))));
        // A session that never stored anything: not an error either.
        await store.DeleteChunkAsync(project, Guid.NewGuid().ToString(), key);
    }

    [Theory]
    [InlineData("../../escape.json")]
    [InlineData("other.json")]
    [InlineData("")]
    public async Task Only_a_key_the_store_issued_can_be_deleted(string key)
    {
        var store = new FileReplayBlobStore(_root);
        await Assert.ThrowsAsync<ArgumentException>(() => store.DeleteChunkAsync(Guid.NewGuid(), Guid.NewGuid().ToString(), key));
    }

    // ----- retention (TOBS-126) -----

    private static readonly DateTimeOffset T0 = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task A_chunk_key_carries_the_time_the_store_received_it()
    {
        var clock = new Clock(T0);
        var store = new FileReplayBlobStore(_root, clock);
        var key = await store.AppendChunkAsync(Guid.NewGuid(), Guid.NewGuid().ToString(), Encoding.UTF8.GetBytes("[]"));

        Assert.Equal(T0, FileReplayBlobStore.ReceivedAt(key));
        Assert.Null(FileReplayBlobStore.ReceivedAt("other.json"));
        Assert.Null(FileReplayBlobStore.ReceivedAt("9999999999999999999-" + new string('0', 32) + ".json")); // past DateTimeOffset.MaxValue
    }

    [Fact]
    public async Task Deleting_by_age_removes_only_chunks_received_before_the_cutoff()
    {
        var clock = new Clock(T0);
        var store = new FileReplayBlobStore(_root, clock);
        var project = Guid.NewGuid();
        var session = Guid.NewGuid().ToString();
        await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[1]"));
        clock.Now = T0.AddDays(1);
        await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[2]"));
        clock.Now = T0.AddDays(2);
        await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[3]"));

        // The cutoff itself is kept: only chunks received strictly before it go.
        Assert.Equal(1, await store.DeleteChunksAsync(project, session, T0.AddDays(1)));
        Assert.Equal(["[2]", "[3]"], (await store.ReadChunksAsync(project, session)).Select(Encoding.UTF8.GetString));

        Assert.Equal(2, await store.DeleteChunksAsync(project, session, T0.AddDays(3)));
        Assert.Empty(await store.ReadChunksAsync(project, session));
        // The emptied session directory goes with its last chunk; deleting again, or a session never stored, is a no-op.
        Assert.False(Directory.Exists(Path.Combine(_root, project.ToString("N"), session)));
        Assert.Equal(0, await store.DeleteChunksAsync(project, session, T0.AddDays(3)));
        Assert.Equal(0, await store.DeleteChunksAsync(Guid.NewGuid(), Guid.NewGuid().ToString(), T0.AddDays(3)));
    }

    [Fact]
    public async Task Listing_by_age_judges_a_session_by_its_newest_chunk()
    {
        var clock = new Clock(T0);
        var store = new FileReplayBlobStore(_root, clock);
        var project = Guid.NewGuid();
        var idle = Guid.NewGuid().ToString();
        var active = Guid.NewGuid().ToString();
        await store.AppendChunkAsync(project, idle, Encoding.UTF8.GetBytes("[1]"));
        await store.AppendChunkAsync(project, active, Encoding.UTF8.GetBytes("[1]"));
        clock.Now = T0.AddDays(10);
        await store.AppendChunkAsync(project, active, Encoding.UTF8.GetBytes("[2]")); // started long ago, still receiving
        // Anything that is not a session this store wrote is ignored.
        Directory.CreateDirectory(Path.Combine(_root, project.ToString("N"), "not-a-session"));
        Directory.CreateDirectory(Path.Combine(_root, "not-a-project", Guid.NewGuid().ToString()));

        var listed = await ToListAsync(store.ListSessionsAsync(T0.AddDays(5)));

        var only = Assert.Single(listed);
        Assert.Equal((project, idle, T0), (only.ProjectId, only.SessionId, only.LastReceivedAtUtc));
        Assert.Equal(2, (await ToListAsync(store.ListSessionsAsync(T0.AddDays(11)))).Count);
        Assert.Empty(await ToListAsync(new FileReplayBlobStore(Path.Combine(_root, "absent")).ListSessionsAsync(T0)));
    }

    [Fact]
    public async Task A_session_can_be_deleted_while_the_listing_reads_on()
    {
        var store = new FileReplayBlobStore(_root, new Clock(T0));
        var project = Guid.NewGuid();
        for (var i = 0; i < 5; i++)
            await store.AppendChunkAsync(project, Guid.NewGuid().ToString(), Encoding.UTF8.GetBytes("[1]"));

        var seen = 0;
        await foreach (var blob in store.ListSessionsAsync(T0.AddDays(1)))
        {
            seen++;
            Assert.Equal(1, await store.DeleteChunksAsync(blob.ProjectId, blob.SessionId, T0.AddDays(1)));
        }

        Assert.Equal(5, seen);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_root, project.ToString("N"))));
    }

    [Fact]
    public async Task A_chunk_written_after_its_session_was_emptied_is_stored()
    {
        var clock = new Clock(T0);
        var store = new FileReplayBlobStore(_root, clock);
        var project = Guid.NewGuid();
        var session = Guid.NewGuid().ToString();
        await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[old]"));
        await store.DeleteChunksAsync(project, session, T0.AddDays(1));

        clock.Now = T0.AddDays(2);
        await store.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[new]"));

        Assert.Equal("[new]", Encoding.UTF8.GetString(Assert.Single(await store.ReadChunksAsync(project, session))));
    }

    private static async Task<List<T>> ToListAsync<T>(IAsyncEnumerable<T> items)
    {
        var list = new List<T>();
        await foreach (var item in items)
            list.Add(item);
        return list;
    }
}
