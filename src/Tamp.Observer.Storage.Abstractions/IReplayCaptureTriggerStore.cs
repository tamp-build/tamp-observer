using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// The per-session recording flags of server-triggered capture (ADR 0011 section 2): read and written by the
/// operator's manual request (TOBS-230) and stamped by the replay front door when a flagged session's first chunk
/// arrives. One flag per (Project, SessionId). The front door's own lookup is batched with its project lookup and
/// does not go through here.
/// </summary>
public interface IReplayCaptureTriggerStore
{
    /// <summary>The most flags one list read returns.</summary>
    const int MaxListLimit = 500;

    /// <summary>The flag of one session in one project, or null when it has none.</summary>
    Task<ReplayCaptureTrigger?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default);

    /// <summary>A project's flags, most recently requested first, at most <paramref name="limit"/>
    /// (and never more than <see cref="MaxListLimit"/>).</summary>
    Task<IReadOnlyList<ReplayCaptureTrigger>> ListAsync(Guid projectId, int limit, CancellationToken ct = default);

    /// <summary>Write a flag as given, replacing what is stored under its id.</summary>
    Task SaveAsync(ReplayCaptureTrigger trigger, CancellationToken ct = default);
}
