using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>A row in the session list: the metadata needed to decide what to replay, without the payload.
/// <see cref="Attributes"/> carries whatever searchable metadata the capture stamped (environment, version,
/// masking level, identity mode); empty when the capture stamped none.</summary>
public sealed record ReplaySessionSummary(
    string SessionId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset LastEventAtUtc,
    int EventCount,
    long PayloadBytes,
    string? StartUrl,
    string? UserAgent,
    int ChunkCount = 0,
    IReadOnlyDictionary<string, string>? Attributes = null);

/// <summary>
/// Read/write of session-replay metadata in the analytical store (ADR 0010 section 3). This is the queryable
/// half of the metadata/blob split; it never holds the DOM firehose. Kept separate from
/// <see cref="IObservabilityStore"/> because the replay session is its own archetype (ADR 0009), not a span
/// or log query.
/// </summary>
public interface IReplaySessionStore
{
    /// <summary>Write a session's metadata as given, replacing what is stored for (project, session). A blind write:
    /// two writers that each read, change and upsert lose one of the changes, so chunk ingest uses
    /// <see cref="AdvanceAsync"/> instead.</summary>
    Task UpsertAsync(ReplaySession session, CancellationToken ct = default);

    /// <summary>
    /// Advance a session's metadata as a chunk arrives (TOBS-125), safely against other chunks of the same session
    /// arriving at the same time. <paramref name="advance"/> is given the stored metadata, or null when the session
    /// has none yet, and returns the metadata to store (the same instance changed, or a new one). It may run more
    /// than once: when another chunk saves first, the store reads again and calls it again on the newer metadata, so
    /// it must derive everything from what it is given. Concurrent first chunks converge on one session. Returns the
    /// metadata as stored. Throws <see cref="ReplaySessionContendedException"/> when the session stays contended
    /// past the store's retry bound.
    /// </summary>
    Task<ReplaySession> AdvanceAsync(
        Guid projectId, string sessionId, Func<ReplaySession?, ReplaySession> advance, CancellationToken ct = default);

    /// <summary>Fetch one session's metadata, or null.</summary>
    Task<ReplaySession?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default);

    /// <summary>List a project's sessions, most recent first.</summary>
    Task<IReadOnlyList<ReplaySessionSummary>> ListAsync(Guid projectId, int limit = 50, CancellationToken ct = default);
}

/// <summary>
/// Storage for the replay payload (ADR 0010 section 3): the opaque DOM-mutation firehose, chunked, written as
/// it arrives and read back by session id to replay. Deliberately NOT the analytical store. The floor
/// implementation is the local filesystem; higher tiers (object storage) slot in behind the same interface.
/// Each chunk is one rrweb-events JSON array exactly as the client sent it; the reader returns them in order.
/// </summary>
public interface IReplayBlobStore
{
    /// <summary>Append one delivered chunk (a JSON array of rrweb events) to a session's blob. Returns the key the
    /// chunk was stored under, for <see cref="DeleteChunkAsync"/>.</summary>
    Task<string> AppendChunkAsync(Guid projectId, string sessionId, ReadOnlyMemory<byte> chunk, CancellationToken ct = default);

    /// <summary>Remove one chunk written by <see cref="AppendChunkAsync"/> (TOBS-125): the front door takes back a
    /// chunk whose metadata could not be recorded, so a failed request leaves no events behind. A key that is not
    /// stored is not an error.</summary>
    Task DeleteChunkAsync(Guid projectId, string sessionId, string chunkKey, CancellationToken ct = default);

    /// <summary>Read back every chunk for a session, in arrival order. Empty if the session has no blob.</summary>
    Task<IReadOnlyList<byte[]>> ReadChunksAsync(Guid projectId, string sessionId, CancellationToken ct = default);
}
