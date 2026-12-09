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
/// The filter bar's scope over the session list (TOBS-141). A session carries no Environment or Version entity, only
/// the labels its capture stamped (<c>deployment.environment</c>, <c>service.version</c>, <c>service.name</c>), so the
/// scope is those labels: a session matches when it stamped exactly this value. A session that stamped none matches no
/// scope. Null means no constraint.
/// <para>A Version is one Service's version, and two Services can share a version string, so the Version matches by
/// the string AND the Service it belongs to (TOBS-161): <see cref="Service"/> is that Service's name, which a session
/// that stamped a <c>service.name</c> must have stamped. A session from a capture that did not state its Service
/// matches on the string alone only when <see cref="UnstampedServiceMatches"/>: the API sets it when no other Service
/// of the project has a version with that string, so the string cannot mean another Service's version.</para>
/// </summary>
public sealed record ReplaySessionFilter(
    string? Environment = null, string? Version = null, string? Service = null, bool UnstampedServiceMatches = true)
{
    /// <summary>The session attribute the Environment label is read from.</summary>
    public const string EnvironmentAttribute = "deployment.environment";

    /// <summary>The session attribute the Version label is read from.</summary>
    public const string VersionAttribute = "service.version";

    /// <summary>The session attribute the Service name is read from (TOBS-161).</summary>
    public const string ServiceAttribute = "service.name";

    /// <summary>True when the session's stamped labels satisfy the filter. The rule each store applies.</summary>
    public bool Matches(IReadOnlyDictionary<string, string>? attributes) =>
        (Environment is null || (attributes?.TryGetValue(EnvironmentAttribute, out var e) == true && e == Environment))
        && (Version is null || (attributes?.TryGetValue(VersionAttribute, out var v) == true && v == Version
            && (Service is null || (attributes.TryGetValue(ServiceAttribute, out var s) ? s == Service : UnstampedServiceMatches))));
}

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

    /// <summary>The most sessions one list read returns (TOBS-176): a larger limit is served at this.</summary>
    const int MaxListLimit = 1000;

    /// <summary>List a project's sessions, most recent first, optionally only those stamped with the filter's
    /// Environment and Version labels (TOBS-141). At most <see cref="MaxListLimit"/>; 50 when the limit is not
    /// positive.</summary>
    Task<IReadOnlyList<ReplaySessionSummary>> ListAsync(
        Guid projectId, int limit = 50, ReplaySessionFilter? filter = null, CancellationToken ct = default);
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

    /// <summary>
    /// Retention (TOBS-126): remove a session's chunks that the store received before <paramref name="receivedBefore"/>,
    /// and the session's blob once no chunk is left. Age is the store's own receive time, never a time the client
    /// supplied (ADR 0008). A chunk received at or after the cutoff is kept, so a chunk that arrives while retention
    /// removes its session survives. Returns the chunks removed; a session with no blob removes none.
    /// </summary>
    Task<int> DeleteChunksAsync(Guid projectId, string sessionId, DateTimeOffset receivedBefore, CancellationToken ct = default);

    /// <summary>
    /// Retention (TOBS-126): every session blob whose newest chunk the store received before
    /// <paramref name="receivedBefore"/>, so the retention pass can find orphan blobs (blobs whose session metadata is
    /// gone). Streamed, so the caller can work in bounded batches; the caller may delete what it has been given while
    /// it reads on.
    /// </summary>
    IAsyncEnumerable<ReplayBlobSession> ListSessionsAsync(DateTimeOffset receivedBefore, CancellationToken ct = default);
}

/// <summary>A session blob as the blob store holds it (TOBS-126): whose it is and when the store received its newest
/// chunk.</summary>
public sealed record ReplayBlobSession(Guid ProjectId, string SessionId, DateTimeOffset LastReceivedAtUtc);
