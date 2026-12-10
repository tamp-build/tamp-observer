using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

/// <summary>
/// Server-triggered, consented capture at the replay front door (ADR 0011). A browser keeps its replay in a bounded
/// in-memory buffer and transmits nothing until the server has flagged its session (section 1, a
/// <see cref="ReplayCaptureTrigger"/>) and the host app has given a consent verdict (section 4); only then does it
/// flush the buffer and stream. The front door holds every chunk to the same two conditions, so a client that skips
/// them still cannot store a session:
/// <list type="bullet">
/// <item>a chunk for a session with no trigger is refused, in every enforcement mode: "never transmitted until
/// triggered" is the design, not a loosening. A trigger past its lifetime counts as none, unless the session's
/// recording began before it closed (<see cref="ReplayFrontDoor.Admits"/>, TOBS-230);</item>
/// <item>a chunk that states no consent verdict is refused unless the gate permits
/// <see cref="Loosening.SessionTransmitWithoutConsent"/>. Under enforcing (and so under a locked floor) the gate refuses
/// it without consulting any override (section 5, ADR 0002 invariant 3). Under advisory the operator's override would
/// decide; no such override exists, so its value is the conservative one, false, and advisory refuses it too.</item>
/// </list>
/// The verdict is the capture's own claim, like its masking level (<see cref="ReplayMaskingPolicy"/>): the host
/// renders the consent prompt (or pre-approves by its own policy) and the recorder states
/// <c>tamp.replay.consent = granted</c> on every chunk it sends after an approval. The session keeps the claim as
/// one of its attributes.
/// </summary>
public static class ReplayCapturePolicy
{
    /// <summary>The session attribute that carries the host's consent verdict.</summary>
    public const string ConsentAttribute = ReplaySessionAttributes.Consent;

    /// <summary>The only verdict that lets a chunk through: the host approved, by a prompt or by its own policy.</summary>
    public const string Granted = "granted";

    /// <summary>Whether a session may transmit without a consent verdict. Asked at the mode boundary, like every other
    /// loosening. Enforcing answers no without reading the override; advisory reads the operator override, which does
    /// not exist yet and so is false.</summary>
    public static bool PermitsTransmitWithoutConsent(IEnforcementGate gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        return gate.Allows(Loosening.SessionTransmitWithoutConsent, advisoryOverride: false);
    }

    /// <summary>Why a chunk must be refused under ADR 0011, or null when it may be stored. <paramref name="triggered"/>
    /// is whether the server flagged the chunk's session; <paramref name="attributes"/> are the chunk's own.</summary>
    public static ReplayCaptureRefusal? Refusal(IEnforcementGate gate, bool triggered, IReadOnlyDictionary<string, string>? attributes)
    {
        ArgumentNullException.ThrowIfNull(gate);
        if (!triggered)
            return new("Replay session not triggered",
                "This session was not flagged for recording. A replay is transmitted only after the server triggers its session (ADR 0011).");
        if (PermitsTransmitWithoutConsent(gate))
            return null;
        var stated = ReplaySessionAttributes.Sanitize(attributes).GetValueOrDefault(ConsentAttribute);
        return stated == Granted
            ? null
            : new("Replay consent missing",
                $"A replay is transmitted only with the host's consent; the chunk must state {ConsentAttribute} = {Granted}.");
    }

    /// <summary>The recorder's directive for one session (section 3): whether the server wants it recorded.</summary>
    public static ReplayPolicyResponse Directive(ReplayPolicyResponse floor, bool triggered) => floor with { Record = triggered };
}

/// <summary>A front-door refusal: the problem title and its detail.</summary>
public sealed record ReplayCaptureRefusal(string Title, string Detail);

/// <summary>What the replay front door knows once a key resolves: the project, its enforcement gate and, when a session
/// was asked about, that session's recording flag (null when it has none).</summary>
public sealed record ReplayFrontDoor(Project Project, IEnforcementGate Gate, ReplayCaptureTrigger? Trigger)
{
    /// <summary>The recorder's directive (ADR 0011 section 3): record only while the session's flag is open. A flag past
    /// its lifetime (TOBS-230) no longer starts a recording, so a browser that never asked in time is never told
    /// to.</summary>
    public bool Directs(DateTimeOffset now) => Trigger?.IsOpen(now) == true;

    /// <summary>Whether the front door counts the session as triggered for a chunk arriving now: its flag is open, or a
    /// recording began under it before it closed (<see cref="ReplayCaptureTrigger.Admits"/>).</summary>
    public bool Admits(DateTimeOffset now) => Trigger?.Admits(now) == true;

    /// <summary>
    /// The project behind a front-door key, its enforcement gate and, when <paramref name="sessionId"/> is given, that
    /// session's flag, in one database round trip (the project lookup the front door already makes, batched with the
    /// instance settings and the flag). Null when no project has the key.
    /// </summary>
    public static async Task<ReplayFrontDoor?> ResolveAsync(IQuerySession session, string key, string? sessionId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        var batch = session.CreateBatchQuery();
        var projectTask = batch.Query<Project>().Where(p => p.Key == key).FirstOrDefault();
        var instanceTask = batch.Load<InstanceSettings>(InstanceSettings.SingletonId);
        // By session id alone (the index leads with it): the project id is not known until the batch returns, and a
        // flag under another project's key is filtered out below.
        var triggersTask = sessionId is null
            ? null
            : batch.Query<ReplayCaptureTrigger>().Where(t => t.SessionId == sessionId).ToList();
        await batch.Execute(ct);

        var project = await projectTask;
        if (project is null)
            return null;
        var instance = await instanceTask ?? new InstanceSettings();
        var trigger = triggersTask is null ? null : (await triggersTask).FirstOrDefault(t => t.ProjectId == project.Id);
        return new(project, EnforcementGate.Resolve(instance, project.EnforcementMode), trigger);
    }
}
