using System.Text;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Replay.FileBlob;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// Replay retention (TOBS-126) against real Postgres and the file blob store: sessions past the window go, metadata
/// and blob; recent ones and ones still receiving stay; a pass that stops between the metadata and the blobs leaves
/// orphan blobs the next pass removes; every delete is bounded by the batch size. The same pass removes spent recording
/// flags (TOBS-230): closed with no recording under them, or whose recording's replay is gone.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReplayRetentionIntegrationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly ReplayRetentionPolicy Policy = new(TimeSpan.FromDays(30), TimeSpan.FromHours(1));

    private readonly string _root = Path.Combine(Path.GetTempPath(), "tamp-replay-retention-" + Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new(Now);
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenReplaySessionStore _sessions = null!;
    private FileReplayBlobStore _blobs = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        _sessions = new MartenReplaySessionStore(_store);
        _blobs = new FileReplayBlobStore(_root, _clock);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>A session as the front door records it: one chunk per arrival time, each written to the blob store at
    /// that time, and metadata stamped with the first and last of them.</summary>
    private async Task<(Guid Project, string Session)> SeedAsync(Guid project, params DateTimeOffset[] arrivals)
    {
        var session = Guid.NewGuid().ToString();
        foreach (var at in arrivals)
        {
            _clock.Now = at;
            await _blobs.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[{\"type\":3}]"));
        }
        _clock.Now = Now;
        await _sessions.UpsertAsync(new ReplaySession
        {
            Id = Guid.NewGuid(),
            SessionId = session,
            ProjectId = project,
            StartedAtUtc = arrivals.Min(),
            LastEventAtUtc = arrivals.Max(),
            ChunkCount = arrivals.Length,
            EventCount = arrivals.Length,
            PayloadBytes = 100 * arrivals.Length,
        });
        return (project, session);
    }

    /// <summary>A blob with no session metadata.</summary>
    private async Task<(Guid Project, string Session)> SeedOrphanAsync(Guid project, DateTimeOffset at)
    {
        var session = Guid.NewGuid().ToString();
        _clock.Now = at;
        await _blobs.AppendChunkAsync(project, session, Encoding.UTF8.GetBytes("[]"));
        _clock.Now = Now;
        return (project, session);
    }

    private async Task<int> ChunksAsync((Guid Project, string Session) s) => (await _blobs.ReadChunksAsync(s.Project, s.Session)).Count;

    private async Task<bool> HasMetadataAsync((Guid Project, string Session) s) => await _sessions.FindAsync(s.Project, s.Session) is not null;

    [Fact]
    public async Task Sessions_past_the_window_go_with_their_blobs_and_recent_and_active_ones_stay()
    {
        var project = Guid.NewGuid();
        var old = await SeedAsync(project, Now.AddDays(-45), Now.AddDays(-40));
        var recent = await SeedAsync(project, Now.AddDays(-5));
        // Started long before the window, still receiving: its last chunk is inside the window.
        var active = await SeedAsync(project, Now.AddDays(-60), Now.AddDays(-31), Now.AddMinutes(-2));

        var status = await ReplayRetention.RunAndReportAsync(_conn, _store, _blobs, Policy, Now);

        Assert.Null(status.LastError);
        Assert.Equal((1L, 2L, 0L), (status.LastSessionsRemoved, status.LastChunksRemoved, status.LastOrphanChunksRemoved));
        Assert.False(await HasMetadataAsync(old));
        Assert.Equal(0, await ChunksAsync(old));
        Assert.False(Directory.Exists(Path.Combine(_root, old.Project.ToString("N"), old.Session)));
        Assert.True(await HasMetadataAsync(recent));
        Assert.Equal(1, await ChunksAsync(recent));
        // The active session keeps all of it, the chunks older than the window included.
        Assert.True(await HasMetadataAsync(active));
        Assert.Equal(3, await ChunksAsync(active));

        await using var q = _store.QuerySession();
        var stored = await q.LoadAsync<ReplayRetentionStatus>(ReplayRetentionStatus.SingletonId);
        Assert.Equal((30, 60, 1L), (stored!.RetentionDays, stored.IntervalMinutes, stored.LastSessionsRemoved));
        Assert.Equal(Now.ToUnixTimeMilliseconds(), stored.LastRunAt!.Value.ToUnixTimeMilliseconds());

        // A second pass finds nothing more.
        var again = await ReplayRetention.RunOnceAsync(_conn, _blobs, Policy, Now);
        Assert.Equal(new ReplayRetentionResult(0, 0, 0, 0, 0), again);
    }

    [Fact]
    public async Task A_pass_that_stops_after_the_metadata_leaves_orphan_blobs_the_next_pass_removes()
    {
        var project = Guid.NewGuid();
        var first = await SeedAsync(project, Now.AddDays(-50), Now.AddDays(-40));
        var second = await SeedAsync(project, Now.AddDays(-35));
        var recent = await SeedAsync(project, Now.AddDays(-1));

        // The blob store fails on the first delete, as a crash between the two steps would leave it.
        var crashed = await ReplayRetention.RunAndReportAsync(_conn, _store, new FailingDeletes(_blobs), Policy, Now);

        Assert.StartsWith("replay prune failed: ", crashed.LastError);
        Assert.Equal((2L, 0L), (crashed.LastSessionsRemoved, crashed.LastChunksRemoved));
        // Metadata first: both sessions' metadata is gone, their blobs are orphans, nothing lists a missing payload.
        Assert.False(await HasMetadataAsync(first));
        Assert.False(await HasMetadataAsync(second));
        Assert.Equal((2, 1), (await ChunksAsync(first), await ChunksAsync(second)));

        var next = await ReplayRetention.RunOnceAsync(_conn, _blobs, Policy, Now);

        Assert.Equal((0L, 3L, 3L), (next.SessionsRemoved, next.ChunksRemoved, next.OrphanChunksRemoved));
        Assert.Equal((0, 0), (await ChunksAsync(first), await ChunksAsync(second)));
        Assert.True(await HasMetadataAsync(recent));
        Assert.Equal(1, await ChunksAsync(recent));
    }

    [Fact]
    public async Task An_orphan_blob_inside_the_window_is_kept()
    {
        // A chunk whose metadata is still being recorded looks like an orphan for a moment; it is recent, so it stays.
        var project = Guid.NewGuid();
        var young = await SeedOrphanAsync(project, Now.AddMinutes(-1));
        var old = await SeedOrphanAsync(project, Now.AddDays(-31));

        var result = await ReplayRetention.RunOnceAsync(_conn, _blobs, Policy, Now);

        Assert.Equal(1L, result.OrphanChunksRemoved);
        Assert.Equal((1, 0), (await ChunksAsync(young), await ChunksAsync(old)));
    }

    [Fact]
    public async Task Orphans_are_found_before_any_session_was_ever_recorded()
    {
        // A fresh database has no session table yet: every old blob is an orphan, and nothing fails.
        var orphan = await SeedOrphanAsync(Guid.NewGuid(), Now.AddDays(-90));

        var result = await ReplayRetention.RunOnceAsync(_conn, _blobs, Policy, Now);

        Assert.Equal(new ReplayRetentionResult(0, 1, 1, 0, 1), result);
        Assert.Equal(0, await ChunksAsync(orphan));
    }

    [Fact]
    public async Task Every_delete_is_bounded_by_the_batch_size()
    {
        var project = Guid.NewGuid();
        var expired = new List<(Guid, string)>();
        for (var i = 0; i < 5; i++)
            expired.Add(await SeedAsync(project, Now.AddDays(-40 - i)));
        var orphans = new List<(Guid, string)>();
        for (var i = 0; i < 5; i++)
            orphans.Add(await SeedOrphanAsync(project, Now.AddDays(-40)));
        var kept = await SeedAsync(project, Now.AddDays(-1));

        // One batch on its own removes no more than its size, oldest first.
        var one = await ReplayRetention.DeleteExpiredBatchAsync(_conn, ReplayRetention.Cutoff(Now, Policy.Window), 2);
        Assert.Equal(new HashSet<(Guid, string)> { expired[4], expired[3] }, one.ToHashSet());

        // The pass works through the rest of the backlog two at a time: 3 sessions in 2 deletes, and 3 + 5 blobs to
        // check for metadata in 4 checks.
        var result = await ReplayRetention.RunOnceAsync(_conn, _blobs, Policy with { BatchSize = 2 }, Now);

        Assert.Equal((3L, 2), (result.SessionsRemoved, result.MetadataBatches));
        Assert.Equal(4, result.OrphanBatches);
        Assert.Equal(7L, result.OrphanChunksRemoved); // the 2 whose metadata the lone batch removed, and the 5 orphans
        Assert.Equal(10L, result.ChunksRemoved);
        foreach (var s in expired.Concat(orphans))
            Assert.Equal(0, await ChunksAsync(s));
        Assert.True(await HasMetadataAsync(kept));
        Assert.Equal(1, await ChunksAsync(kept));
    }

    [Fact]
    public async Task The_inventory_reports_replay_size_with_its_payload_and_the_oldest_last_chunk()
    {
        var project = Guid.NewGuid();
        await SeedAsync(project, Now.AddDays(-20), Now.AddDays(-12));
        await SeedAsync(project, Now.AddDays(-3));

        var row = (await RetentionInventory.ReadAsync(_conn)).Single(r => r.Type == RetentionInventory.Replay);

        Assert.True(row.SizeBytes > 300); // the metadata table plus the 300 payload bytes the sessions recorded
        Assert.Equal(Now.AddDays(-12).ToUnixTimeMilliseconds(), row.OldestUnixNano!.Value / 1_000_000);
    }

    /// <summary>A recording flag for a session, closing at <paramref name="expires"/>, its recording begun at
    /// <paramref name="started"/> (or not).</summary>
    private async Task<ReplayCaptureTrigger> FlagAsync(
        Guid project, string session, DateTimeOffset expires, DateTimeOffset? started = null)
    {
        var flag = new ReplayCaptureTrigger
        {
            Id = ReplayCaptureTrigger.IdFor(project, session),
            ProjectId = project,
            SessionId = session,
            TriggeredAtUtc = expires.AddHours(-1),
            ExpiresAtUtc = expires,
            RecordingStartedAtUtc = started,
        };
        await using var s = _store.LightweightSession();
        s.Store(flag);
        await s.SaveChangesAsync();
        return flag;
    }

    private async Task<HashSet<string>> FlaggedSessionsAsync()
    {
        await using var q = _store.QuerySession();
        return (await q.Query<ReplayCaptureTrigger>().ToListAsync()).Select(t => t.SessionId).ToHashSet();
    }

    [Fact]
    public async Task Spent_recording_flags_go_and_open_ones_and_ones_whose_replay_is_kept_stay()
    {
        var project = Guid.NewGuid();
        var open = await FlagAsync(project, Guid.NewGuid().ToString(), Now.AddMinutes(10));
        var neverRecorded = await FlagAsync(project, Guid.NewGuid().ToString(), Now.AddMinutes(-1));
        // Recorded, flag long closed, replay still kept: the front door admits the session's chunks by this flag.
        var kept = await SeedAsync(project, Now.AddDays(-2));
        await FlagAsync(project, kept.Session, Now.AddDays(-2), started: Now.AddDays(-2));
        // Recorded, and its replay is past the window: this pass removes the replay, then the flag.
        var old = await SeedAsync(project, Now.AddDays(-45));
        await FlagAsync(project, old.Session, Now.AddDays(-45), started: Now.AddDays(-45));
        // Recorded, flag closed, replay already gone (an earlier pass, or never stored).
        var gone = await FlagAsync(project, Guid.NewGuid().ToString(), Now.AddDays(-1), started: Now.AddDays(-1));

        var status = await ReplayRetention.RunAndReportAsync(_conn, _store, _blobs, Policy, Now);

        Assert.Null(status.LastError);
        Assert.Equal((1L, 3L), (status.LastSessionsRemoved, status.LastTriggersRemoved));
        Assert.Equal(new HashSet<string> { open.SessionId, kept.Session }, await FlaggedSessionsAsync());
        Assert.DoesNotContain(neverRecorded.SessionId, await FlaggedSessionsAsync());
        Assert.DoesNotContain(gone.SessionId, await FlaggedSessionsAsync());

        await using var q = _store.QuerySession();
        Assert.Equal(3L, (await q.LoadAsync<ReplayRetentionStatus>(ReplayRetentionStatus.SingletonId))!.LastTriggersRemoved);
        Assert.Equal(0L, (await ReplayRetention.RunOnceAsync(_conn, _blobs, Policy, Now)).TriggersRemoved);
    }

    [Fact]
    public async Task Spent_flags_go_before_any_session_was_ever_recorded()
    {
        // A fresh database with flags and no session table: no replay is kept for any flag.
        var project = Guid.NewGuid();
        var open = await FlagAsync(project, Guid.NewGuid().ToString(), Now.AddMinutes(1));
        await FlagAsync(project, Guid.NewGuid().ToString(), Now.AddMinutes(-1));
        await FlagAsync(project, Guid.NewGuid().ToString(), Now.AddMinutes(-1), started: Now.AddMinutes(-30));

        var result = await ReplayRetention.RunOnceAsync(_conn, _blobs, Policy, Now);

        Assert.Equal(2L, result.TriggersRemoved);
        Assert.Equal(new HashSet<string> { open.SessionId }, await FlaggedSessionsAsync());
    }

    [Fact]
    public async Task A_pass_with_no_flag_ever_recorded_removes_none()
    {
        var result = await ReplayRetention.RunOnceAsync(_conn, _blobs, Policy, Now);

        Assert.Equal(0L, result.TriggersRemoved);
    }

    [Fact]
    public async Task Spent_flags_are_removed_in_batches_until_none_is_left()
    {
        var project = Guid.NewGuid();
        for (var i = 0; i < 5; i++)
            await FlagAsync(project, Guid.NewGuid().ToString(), Now.AddMinutes(-1 - i));

        Assert.Equal(2, await ReplayRetention.DeleteSpentTriggersBatchAsync(_conn, Now, 2));
        var result = await ReplayRetention.RunOnceAsync(_conn, _blobs, Policy with { BatchSize = 2 }, Now);

        Assert.Equal(3L, result.TriggersRemoved);
        Assert.Empty(await FlaggedSessionsAsync());
    }

    /// <summary>The file store with every retention delete failing.</summary>
    private sealed class FailingDeletes(IReplayBlobStore inner) : IReplayBlobStore
    {
        public Task<string> AppendChunkAsync(Guid projectId, string sessionId, ReadOnlyMemory<byte> chunk, CancellationToken ct = default) =>
            inner.AppendChunkAsync(projectId, sessionId, chunk, ct);

        public Task DeleteChunkAsync(Guid projectId, string sessionId, string chunkKey, CancellationToken ct = default) =>
            inner.DeleteChunkAsync(projectId, sessionId, chunkKey, ct);

        public Task<IReadOnlyList<byte[]>> ReadChunksAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
            inner.ReadChunksAsync(projectId, sessionId, ct);

        public Task<int> DeleteChunksAsync(Guid projectId, string sessionId, DateTimeOffset receivedBefore, CancellationToken ct = default) =>
            throw new IOException("volume gone");

        public IAsyncEnumerable<ReplayBlobSession> ListSessionsAsync(DateTimeOffset receivedBefore, CancellationToken ct = default) =>
            inner.ListSessionsAsync(receivedBefore, ct);
    }
}
