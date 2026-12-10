namespace Tamp.Observer.Domain;

/// <summary>
/// The per-session recording flag of server-triggered capture (ADR 0011 section 2). A browser buffers its replay in
/// memory and transmits nothing (section 1) until the server has flagged its session with one of these; the recorder
/// learns of the flag by polling (section 3), and the replay front door refuses every chunk of a session that has none.
/// <para>What sets the flag automatically (the evaluator's anomaly rule over the error stream, with its
/// operator-tunable thresholds) is capture policy that ADR 0012 specifies and that is not built yet. Today an operator
/// sets it by hand (TOBS-230), and records who asked and when. A flag is per (Project, client SessionId): the session
/// id is minted by the browser, so the same id under another project's key is a different session.</para>
/// <para>A flag has a lifetime (<see cref="ExpiresAtUtc"/>), so a session whose browser never asks (closed, offline,
/// never there) does not stay flagged forever. The lifetime bounds when a recording may <em>begin</em>: the directive
/// says record only while the flag is open, and the front door takes chunks while it is open. A recording that began
/// inside it (<see cref="RecordingStartedAtUtc"/>) is not cut off when it closes: the front door keeps taking that
/// session's chunks, and the flag stays as long as the session's replay is kept.</para>
/// </summary>
public sealed class ReplayCaptureTrigger
{
    /// <summary>Marten document id.</summary>
    public Guid Id { get; set; }

    /// <summary>The trust-root Project the flagged session belongs to (ADR 0007).</summary>
    public required Guid ProjectId { get; set; }

    /// <summary>The client-minted session UUID (ADR 0010 section 4) the flag is for.</summary>
    public required string SessionId { get; set; }

    /// <summary>When the session was flagged (for a manual request, when the operator asked).</summary>
    public DateTimeOffset TriggeredAtUtc { get; set; }

    /// <summary>Why the session was flagged, for whoever reads the record later (the rule that fired, or a manual
    /// request).</summary>
    public string? Reason { get; set; }

    /// <summary>Who asked for the recording: the operator's email for a manual request, null for a rule.</summary>
    public string? RequestedBy { get; set; }

    /// <summary>When the flag closes. Past it, the directive no longer asks the browser to record, and the front door
    /// refuses the session's chunks unless its recording had already begun.</summary>
    public DateTimeOffset ExpiresAtUtc { get; set; }

    /// <summary>When the front door took the session's first chunk under this flag, or null while none has arrived.
    /// Server time. A consented browser sends nothing else first, so this is when recording began.</summary>
    public DateTimeOffset? RecordingStartedAtUtc { get; set; }

    /// <summary>Whether the flag is still open: a browser asking now is told to record.</summary>
    public bool IsOpen(DateTimeOffset now) => now < ExpiresAtUtc;

    /// <summary>Whether the front door takes a chunk of this session now: while the flag is open, and afterwards for a
    /// recording that began while it was.</summary>
    public bool Admits(DateTimeOffset now) => IsOpen(now) || RecordingStartedAtUtc is not null;

    /// <summary>Whether retention may delete the flag: it has closed, and either no recording began under it or the
    /// recording's replay is gone (<paramref name="replayKept"/> false), so nothing would ever be admitted by it
    /// again.</summary>
    public bool IsSpent(DateTimeOffset now, bool replayKept) =>
        !IsOpen(now) && (RecordingStartedAtUtc is null || !replayKept);

    /// <summary>Where the request stands, as the operator sees it: recording once a chunk arrived, requested while
    /// open, expired otherwise. A host that declined consent sends nothing, so a declined request reads as requested
    /// and then expired: the server cannot tell it from a browser that never asked.</summary>
    public ReplayCaptureState StateAt(DateTimeOffset now) =>
        RecordingStartedAtUtc is not null ? ReplayCaptureState.Recording
        : IsOpen(now) ? ReplayCaptureState.Requested
        : ReplayCaptureState.Expired;

    /// <summary>The document id of the flag for (project, session): derived from the pair, so every writer of one
    /// session's flag writes the same document and two concurrent requests cannot make two.</summary>
    public static Guid IdFor(Guid projectId, string sessionId)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        Span<byte> input = stackalloc byte[16 + System.Text.Encoding.UTF8.GetMaxByteCount(sessionId.Length)];
        projectId.TryWriteBytes(input);
        var length = 16 + System.Text.Encoding.UTF8.GetBytes(sessionId, input[16..]);
        Span<byte> hash = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(input[..length], hash);
        // An RFC 9562 version 8 (custom) UUID: the variant and version bits set, the rest from the hash.
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }
}

/// <summary>Where a recording request stands (TOBS-230).</summary>
public enum ReplayCaptureState
{
    /// <summary>Flagged and open; no chunk has arrived yet (the browser has not asked, the host has not answered, or
    /// the host declined).</summary>
    Requested,

    /// <summary>The front door has taken the session's first chunk under the flag.</summary>
    Recording,

    /// <summary>The flag closed before any chunk arrived.</summary>
    Expired,
}
