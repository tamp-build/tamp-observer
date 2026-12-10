using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>
/// The session attributes a capture may state about itself (TOBS-63): what masking it applied, which identity
/// mode it ran under, the host's consent verdict (ADR 0011), and where it ran (the Service, Environment and Version). They drive the replay header's privacy pills and tags, so the front door
/// only keeps values it can vouch for the shape of. Anything else is dropped, and a key that is absent stays
/// unknown: the server never fills in a privacy claim on the capture's behalf.
/// </summary>
public static partial class ReplaySessionAttributes
{
    public const string Masking = "tamp.masking.level";
    public const string Identity = "tamp.identity.mode";
    public const string Service = ReplaySessionFilter.ServiceAttribute;
    public const string Environment = "deployment.environment";
    public const string Version = "service.version";
    public const string Viewport = "browser.viewport";
    /// <summary>The host's consent verdict for transmitting the session (ADR 0011 section 4).</summary>
    public const string Consent = "tamp.replay.consent";

    /// <summary>Consent verdicts a capture can state. Only an approval is ever sent: a session the host declined
    /// transmits nothing.</summary>
    public static readonly IReadOnlySet<string> ConsentVerdicts = new HashSet<string>(StringComparer.Ordinal) { "granted" };

    /// <summary>Masking levels a capture can claim (ADR 0010 section 5). "inputs" masks input values only.</summary>
    public static readonly IReadOnlySet<string> MaskingLevels = new HashSet<string>(StringComparer.Ordinal)
        { "strict", "default", "inputs", "none" };

    /// <summary>Identity modes (ADR 0013 section 4).</summary>
    public static readonly IReadOnlySet<string> IdentityModes = new HashSet<string>(StringComparer.Ordinal)
        { "off", "pseudonymous-hash", "full" };

    /// <summary>Longest environment/version label kept.</summary>
    public const int MaxLabelLength = 64;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 ._+\-/]*$")]
    private static partial Regex LabelPattern();

    [GeneratedRegex(@"^[1-9][0-9]{0,4}x[1-9][0-9]{0,4}$")]
    private static partial Regex ViewportPattern();

    /// <summary>True when <paramref name="value"/> (already trimmed) is an environment/version label this front door
    /// keeps. Shared with the client relay (TOBS-104), so a session's replay and its errors accept the same labels.</summary>
    public static bool IsLabel(string value) => value.Length <= MaxLabelLength && LabelPattern().IsMatch(value);

    /// <summary>The attributes worth keeping from a chunk: known keys with well-formed values, normalized.
    /// Unknown keys and malformed values are dropped (never rejected), so a bad attribute cannot cost a chunk.</summary>
    public static Dictionary<string, string> Sanitize(IReadOnlyDictionary<string, string>? raw)
    {
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        if (raw is null)
            return kept;
        foreach (var (key, value) in raw)
        {
            var v = value?.Trim() ?? string.Empty;
            if (v.Length == 0)
                continue;
            switch (key)
            {
                case Masking when MaskingLevels.Contains(v.ToLowerInvariant()):
                case Identity when IdentityModes.Contains(v.ToLowerInvariant()):
                case Consent when ConsentVerdicts.Contains(v.ToLowerInvariant()):
                    kept[key] = v.ToLowerInvariant();
                    break;
                case Environment or Version when IsLabel(v):
                    kept[key] = v;
                    break;
                // The Service the capture ran as (TOBS-161), so its Version names one Service's version. The rule
                // the client relay applies to a batch's service.name.
                case Service when ClientAttribution.ServiceName(v) is { } service:
                    kept[key] = service;
                    break;
                case Viewport when ViewportPattern().IsMatch(v):
                    kept[key] = v;
                    break;
            }
        }
        return kept;
    }

    /// <summary>Fold accepted attributes into a session. First write wins: the claims describe how capture was set
    /// up when the session began, so a later chunk cannot rewrite an earlier privacy claim.</summary>
    public static void Merge(ReplaySession session, IReadOnlyDictionary<string, string> accepted)
    {
        foreach (var (key, value) in accepted)
            session.Attributes.TryAdd(key, value);
    }
}

/// <summary>
/// The body of the replay front door once the project key has resolved (ADR 0010): validate the chunk, append
/// the events to the blob, and advance the session metadata (counts, timing, attributes). Kept out of
/// Program.cs so it is unit-testable against store doubles.
/// </summary>
public static class ReplayIngest
{
    /// <summary>Why a chunk was refused, or null when it is well-formed.</summary>
    public static string? Validate(ReplayChunkRequest body)
    {
        if (!Guid.TryParse(body.SessionId, out _))
            return "sessionId must be a UUID";
        if (body.Events.ValueKind != JsonValueKind.Array)
            return "events must be a JSON array";
        return null;
    }

    /// <summary>
    /// Store one validated chunk for a project. Returns the session metadata as persisted.
    /// <para>The events are written to the blob store first, then the session metadata is advanced through
    /// <see cref="IReplaySessionStore.AdvanceAsync"/>, which retries on top of whatever another chunk of the same
    /// session saved meanwhile, so concurrent chunks are each counted once and concurrent first chunks converge on
    /// one session (TOBS-125). When the metadata cannot be recorded (the store fails, the session stays contended,
    /// the request is aborted), the chunk's blob is taken back before the failure propagates: the read path serves
    /// whatever the blob store holds, so a chunk the sender was told failed must not be served.</para>
    /// </summary>
    public static async Task<ReplaySession> AcceptAsync(
        Guid projectId, ReplayChunkRequest body, IReplayBlobStore blobs, IReplaySessionStore sessions,
        DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(blobs);
        ArgumentNullException.ThrowIfNull(sessions);
        var raw = Encoding.UTF8.GetBytes(body.Events.GetRawText());
        var events = body.Events.GetArrayLength();
        var attributes = ReplaySessionAttributes.Sanitize(body.Attributes);
        // The session's times are event times (TOBS-147): the first and last event the chunks carry, as the player
        // measures them, not when the chunks arrived. A chunk with no usable timestamp falls back to its arrival.
        var (first, last) = EventSpan(body.Events, now) ?? (now, now);

        var chunkKey = await blobs.AppendChunkAsync(projectId, body.SessionId, raw, ct);
        try
        {
            // Runs again on fresh metadata if another chunk saves first, so it derives everything from `current`.
            return await sessions.AdvanceAsync(projectId, body.SessionId, current =>
            {
                var session = current ?? new ReplaySession
                {
                    Id = Guid.NewGuid(),
                    SessionId = body.SessionId,
                    ProjectId = projectId,
                    StartedAtUtc = first,
                    LastEventAtUtc = last,
                    StartUrl = body.StartUrl,
                    UserAgent = body.UserAgent,
                };
                // Chunks can arrive in any order (a retried chunk, or one that lost a race): the session spans the
                // earliest and latest event any of them carried, and never shrinks.
                if (first < session.StartedAtUtc)
                    session.StartedAtUtc = first;
                if (last > session.LastEventAtUtc)
                    session.LastEventAtUtc = last;
                session.ChunkCount += 1;
                session.EventCount += events;
                session.PayloadBytes += raw.LongLength;
                ReplaySessionAttributes.Merge(session, attributes);
                return session;
            }, ct);
        }
        catch (Exception)
        {
            await TakeBackAsync(blobs, projectId, body.SessionId, chunkKey);
            throw;
        }
    }

    /// <summary>
    /// The earliest and latest event time in a chunk (TOBS-147): each rrweb event's <c>timestamp</c>, in epoch
    /// milliseconds. Null when no event carries a usable one (absent, not a number, not positive). A timestamp after
    /// <paramref name="now"/> is read as <paramref name="now"/>: an event cannot have happened after it arrived, so a
    /// browser clock that runs ahead cannot push a session into the future.
    /// </summary>
    public static (DateTimeOffset First, DateTimeOffset Last)? EventSpan(JsonElement events, DateTimeOffset now)
    {
        if (events.ValueKind != JsonValueKind.Array)
            return null;
        var nowMs = now.ToUnixTimeMilliseconds();
        long? min = null, max = null;
        foreach (var e in events.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object
                || !e.TryGetProperty("timestamp", out var ts)
                || ts.ValueKind != JsonValueKind.Number
                || !ts.TryGetDouble(out var raw)
                || !double.IsFinite(raw)
                || raw <= 0)
                continue;
            var ms = (long)Math.Min(raw, nowMs);
            min = min is { } a ? Math.Min(a, ms) : ms;
            max = max is { } b ? Math.Max(b, ms) : ms;
        }
        return min is { } lo && max is { } hi
            ? (DateTimeOffset.FromUnixTimeMilliseconds(lo), DateTimeOffset.FromUnixTimeMilliseconds(hi))
            : null;
    }

    // Best effort, and not cancellable: an aborted request is one of the failures this cleans up after. If the delete
    // fails too, the original failure is the one worth reporting.
    private static async Task TakeBackAsync(IReplayBlobStore blobs, Guid projectId, string sessionId, string chunkKey)
    {
        try
        {
            await blobs.DeleteChunkAsync(projectId, sessionId, chunkKey, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Swallowed on purpose: see above.
        }
    }
}
