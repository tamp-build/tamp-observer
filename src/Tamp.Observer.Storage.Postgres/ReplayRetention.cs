using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>The replay retention window and cadence (TOBS-126). <paramref name="BatchSize"/> bounds how many sessions
/// one delete (one short transaction) removes and how many blobs one orphan check covers.</summary>
public sealed record ReplayRetentionPolicy(TimeSpan Window, TimeSpan Interval, int BatchSize = ReplayRetention.DefaultBatchSize);

/// <summary>What one replay retention pass removed. <see cref="MetadataBatches"/> counts the metadata deletes that
/// removed anything and <see cref="OrphanBatches"/> the orphan checks, each at most one policy batch.
/// <see cref="TriggersRemoved"/> counts the spent recording flags (TOBS-230).</summary>
public sealed record ReplayRetentionResult(
    long SessionsRemoved, long ChunksRemoved, long OrphanChunksRemoved, int MetadataBatches, int OrphanBatches,
    long TriggersRemoved = 0);

/// <summary>
/// Replay retention (TOBS-126): removes replay sessions, metadata and blob, once their last chunk arrived longer ago
/// than the window.
/// <para>Age is the server's receive time: the metadata's <see cref="ReplaySession.LastEventAtUtc"/> is stamped by
/// the front door when a chunk arrives, and the blob store judges its chunks by its own receive time, so a client clock
/// never decides what is kept (ADR 0008). A session still receiving chunks has a recent last chunk, so it is kept
/// whenever it started.</para>
/// <para>Order: metadata first, then blobs. A pass that stops in between (a crash, a failed delete) leaves only orphan
/// blobs, never metadata that lists a session whose payload is gone, and the next pass removes blobs that have no
/// session metadata and whose newest chunk is older than the window. Each metadata delete is its own short transaction
/// of at most <see cref="ReplayRetentionPolicy.BatchSize"/> sessions, so a large backlog never holds a long one.</para>
/// <para>Runs in the API, which owns the blob store; the evaluator's <see cref="RetentionRunner"/> cannot reach the
/// API's volume (ADR 0024 section 6).</para>
/// <para>The same pass deletes spent recording flags (<see cref="ReplayCaptureTrigger.IsSpent"/>, TOBS-230) once the
/// sessions are done: a flag that closed with no recording under it, and a flag whose recording's replay this pass (or
/// an earlier one) removed. A flag whose recording is still kept stays, because the front door admits that session's
/// chunks by it.</para>
/// </summary>
public static class ReplayRetention
{
    /// <summary>Sessions per metadata delete and blobs per orphan check.</summary>
    public const int DefaultBatchSize = 500;

    /// <summary>The advisory lock that keeps the pass to one API replica at a time ("tobs_rp1").</summary>
    public const long LockKey = 0x746F62735F727031;

    private const string Schema = ObserverStoreConfiguration.SchemaName;
    private const string Table = "mt_doc_replaysession";
    private const string TriggerTable = "mt_doc_replaycapturetrigger";

    // The expression Marten indexes LastEventAtUtc by, so the selection below uses that index.
    private const string LastEventExpr = $"{Schema}.mt_immutable_timestamptz(data ->> 'LastEventAtUtc')";

    /// <summary>The SQL expression of a session's last chunk arrival in Unix nanoseconds, for the retention
    /// inventory's oldest record.</summary>
    public const string LastEventUnixNanoExpr = $"(extract(epoch from {LastEventExpr}) * 1000000000)::bigint";

    /// <summary>The oldest receive time that is kept: anything received before it is past the window.</summary>
    public static DateTimeOffset Cutoff(DateTimeOffset now, TimeSpan window) => (now - window).ToUniversalTime();

    /// <summary>Selection rule for session metadata: past the window when its last chunk arrived before the cutoff.
    /// The delete applies the same rule in SQL, and applies it again to the row it is about to remove.</summary>
    public static bool IsExpired(DateTimeOffset lastEventAtUtc, DateTimeOffset cutoff) => lastEventAtUtc < cutoff;

    /// <summary>Selection rule for orphan blobs: no session metadata, and newest chunk received before the cutoff. A
    /// blob without metadata but with a recent chunk is a chunk whose metadata is still being recorded, and is
    /// kept.</summary>
    public static IReadOnlyList<ReplayBlobSession> Orphans(
        IEnumerable<ReplayBlobSession> blobs, IReadOnlySet<(Guid ProjectId, string SessionId)> withMetadata, DateTimeOffset cutoff) =>
        blobs.Where(b => IsExpired(b.LastReceivedAtUtc, cutoff) && !withMetadata.Contains((b.ProjectId, b.SessionId))).ToList();

    /// <summary>One pass. Throws on the first failure, leaving whatever it had not removed yet to the next pass.</summary>
    public static async Task<ReplayRetentionResult> RunOnceAsync(
        string connectionString, IReplayBlobStore blobs, ReplayRetentionPolicy policy, DateTimeOffset now, CancellationToken ct = default)
    {
        var tally = new Tally();
        await RunAsync(connectionString, blobs, policy, now, tally, ct);
        return tally.Result();
    }

    /// <summary>One pass, recorded as the <see cref="ReplayRetentionStatus"/> singleton for the Storage and health page.
    /// A failure is captured in the status rather than thrown, with what the pass removed before it, and a failed
    /// status write is swallowed, so a pass never takes the API down.</summary>
    public static async Task<ReplayRetentionStatus> RunAndReportAsync(
        string connectionString, IDocumentStore store, IReplayBlobStore blobs, ReplayRetentionPolicy policy,
        DateTimeOffset now, CancellationToken ct = default)
    {
        var tally = new Tally();
        string? error = null;
        try
        {
            await RunAsync(connectionString, blobs, policy, now, tally, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error = $"replay prune failed: {ex.Message}";
        }
        var status = new ReplayRetentionStatus
        {
            RetentionDays = (int)policy.Window.TotalDays,
            IntervalMinutes = (int)policy.Interval.TotalMinutes,
            LastRunAt = now,
            LastSessionsRemoved = tally.Sessions,
            LastChunksRemoved = tally.Chunks,
            LastOrphanChunksRemoved = tally.OrphanChunks,
            LastTriggersRemoved = tally.Triggers,
            LastError = error,
        };
        try
        {
            await using var session = store.LightweightSession();
            session.Store(status);
            await session.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The status is a report, not the purge itself; the next pass writes it again.
        }
        return status;
    }

    /// <summary>
    /// Delete up to <paramref name="batchSize"/> sessions past the window, in one statement, and return which they
    /// were. Rows another transaction holds (a chunk being recorded) are skipped, and the window is checked again on
    /// the row being deleted, so a session whose chunk was recorded meanwhile is kept.
    /// </summary>
    public static async Task<IReadOnlyList<(Guid ProjectId, string SessionId)>> DeleteExpiredBatchAsync(
        string connectionString, DateTimeOffset cutoff, int batchSize, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $"""
            DELETE FROM {Schema}.{Table}
            WHERE id IN (
                SELECT id FROM {Schema}.{Table}
                WHERE {LastEventExpr} < @cutoff
                ORDER BY {LastEventExpr}
                LIMIT @batch
                FOR UPDATE SKIP LOCKED)
              AND {LastEventExpr} < @cutoff
            RETURNING data ->> 'ProjectId', data ->> 'SessionId'
            """, conn);
        cmd.Parameters.AddWithValue("cutoff", cutoff.ToUniversalTime());
        cmd.Parameters.AddWithValue("batch", batchSize);
        var removed = new List<(Guid, string)>();
        try
        {
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                if (Guid.TryParse(reader.GetString(0), out var project))
                    removed.Add((project, reader.GetString(1)));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            // No session recorded yet.
        }
        return removed;
    }

    private static async Task RunAsync(
        string connectionString, IReplayBlobStore blobs, ReplayRetentionPolicy policy, DateTimeOffset now, Tally tally,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(blobs);
        ArgumentOutOfRangeException.ThrowIfLessThan(policy.BatchSize, 1);
        var cutoff = Cutoff(now, policy.Window);

        // 1. Sessions past the window: each batch's metadata, then that batch's blobs.
        while (true)
        {
            var batch = await DeleteExpiredBatchAsync(connectionString, cutoff, policy.BatchSize, ct);
            if (batch.Count == 0)
                break;
            tally.MetadataBatches++;
            tally.Sessions += batch.Count;
            foreach (var (project, session) in batch)
                tally.Chunks += await blobs.DeleteChunksAsync(project, session, cutoff, ct);
            if (batch.Count < policy.BatchSize)
                break;
        }

        // 2. Orphan blobs: left by a pass that stopped between the two steps above, or by any other path that removed
        // metadata and not its blob.
        var page = new List<ReplayBlobSession>(policy.BatchSize);
        await foreach (var blob in blobs.ListSessionsAsync(cutoff, ct))
        {
            page.Add(blob);
            if (page.Count < policy.BatchSize)
                continue;
            await SweepOrphansAsync(connectionString, blobs, page, cutoff, tally, ct);
            page.Clear();
        }
        if (page.Count > 0)
            await SweepOrphansAsync(connectionString, blobs, page, cutoff, tally, ct);

        // 3. Spent recording flags (TOBS-230), after the sessions so a flag whose replay step 1 removed goes now.
        while (true)
        {
            var removed = await DeleteSpentTriggersBatchAsync(connectionString, now, policy.BatchSize, ct);
            tally.Triggers += removed;
            if (removed < policy.BatchSize)
                break;
        }
    }

    /// <summary>
    /// Delete up to <paramref name="batchSize"/> spent recording flags (<see cref="ReplayCaptureTrigger.IsSpent"/>) in
    /// one statement, and return how many. The rule in SQL: closed before <paramref name="now"/>, and either no
    /// recording began under it or no replay metadata is kept for its session. Before any session was ever recorded
    /// there is no session table, so no replay is kept for any flag.
    /// </summary>
    public static async Task<int> DeleteSpentTriggersBatchAsync(
        string connectionString, DateTimeOffset now, int batchSize, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        var (triggersExist, sessionsExist) = await TablesExistAsync(conn, ct);
        if (!triggersExist)
            return 0; // No flag recorded yet.
        var replayKept = sessionsExist
            ? $"""
              EXISTS (SELECT 1 FROM {Schema}.{Table} s
                      WHERE s.data ->> 'ProjectId' = t.data ->> 'ProjectId'
                        AND s.data ->> 'SessionId' = t.data ->> 'SessionId')
              """
            : "false";
        await using var cmd = new NpgsqlCommand(
            $"""
            DELETE FROM {Schema}.{TriggerTable}
            WHERE id IN (
                SELECT t.id FROM {Schema}.{TriggerTable} t
                WHERE {Schema}.mt_immutable_timestamptz(t.data ->> 'ExpiresAtUtc') <= @now
                  AND (t.data ->> 'RecordingStartedAtUtc' IS NULL OR NOT {replayKept})
                LIMIT @batch
                FOR UPDATE SKIP LOCKED)
            """, conn);
        cmd.Parameters.AddWithValue("now", now.ToUniversalTime());
        cmd.Parameters.AddWithValue("batch", batchSize);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    // Whether the flag table and the session metadata table exist yet (Marten creates them at startup, or on first use).
    private static async Task<(bool Triggers, bool Sessions)> TablesExistAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL, to_regclass(@s) IS NOT NULL", conn);
        cmd.Parameters.AddWithValue("t", $"{Schema}.{TriggerTable}");
        cmd.Parameters.AddWithValue("s", $"{Schema}.{Table}");
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return (reader.GetBoolean(0), reader.GetBoolean(1));
    }

    private static async Task SweepOrphansAsync(
        string connectionString, IReplayBlobStore blobs, IReadOnlyList<ReplayBlobSession> page, DateTimeOffset cutoff,
        Tally tally, CancellationToken ct)
    {
        tally.OrphanBatches++;
        var withMetadata = await WithMetadataAsync(connectionString, page, ct);
        foreach (var orphan in Orphans(page, withMetadata, cutoff))
        {
            var removed = await blobs.DeleteChunksAsync(orphan.ProjectId, orphan.SessionId, cutoff, ct);
            tally.Chunks += removed;
            tally.OrphanChunks += removed;
        }
    }

    // Which of the listed blobs still have session metadata.
    private static async Task<IReadOnlySet<(Guid, string)>> WithMetadataAsync(
        string connectionString, IReadOnlyList<ReplayBlobSession> page, CancellationToken ct)
    {
        var found = new HashSet<(Guid, string)>();
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $"SELECT data ->> 'ProjectId', data ->> 'SessionId' FROM {Schema}.{Table} WHERE data ->> 'SessionId' = ANY(@ids)", conn);
        cmd.Parameters.AddWithValue("ids", page.Select(p => p.SessionId).Distinct().ToArray());
        try
        {
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                if (Guid.TryParse(reader.GetString(0), out var project))
                    found.Add((project, reader.GetString(1)));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            // No session recorded yet: every listed blob is an orphan.
        }
        return found;
    }

    private sealed class Tally
    {
        public long Sessions;
        public long Chunks;
        public long OrphanChunks;
        public int MetadataBatches;
        public int OrphanBatches;
        public long Triggers;

        public ReplayRetentionResult Result() => new(Sessions, Chunks, OrphanChunks, MetadataBatches, OrphanBatches, Triggers);
    }
}
