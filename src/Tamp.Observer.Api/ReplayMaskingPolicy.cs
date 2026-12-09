using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

/// <summary>
/// The replay masking floor for one project (ADR 0010 section 5, ADR 0002, TOBS-107). Strict masking is the only
/// hard privacy guarantee a capture can make, so masking below strict is the <see cref="Loosening.SubStrictPiiMasking"/>
/// loosening: refused when the project's effective enforcement mode is enforcing (which a locked instance floor can
/// force on every project), permitted under advisory. The recorder reads the floor before it records
/// (<c>GET /ingest/replay/policy</c>) and the front door refuses any chunk that claims less
/// (<c>POST /ingest/replay</c>), so a client that ignores the policy still cannot land a sub-strict replay.
/// </summary>
public static class ReplayMaskingPolicy
{
    /// <summary>The level enforcement demands.</summary>
    public const string Strict = "strict";

    /// <summary>The floor when nothing is enforced: the lowest level the recorder implements (input values masked).
    /// The recorder's own configured level decides above it.</summary>
    public const string Unenforced = "inputs";

    /// <summary>Whether the gate permits a capture below strict. Asked at the mode boundary like every other
    /// loosening: under enforcing the answer is no without consulting any override (ADR 0002 invariant 3). There is
    /// no operator override for this loosening yet, so advisory permits it.</summary>
    public static bool PermitsSubStrict(IEnforcementGate gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        return gate.Allows(Loosening.SubStrictPiiMasking, advisoryOverride: true);
    }

    /// <summary>What the recorder must record at, at least, for a project under <paramref name="gate"/>.</summary>
    public static ReplayPolicyResponse Describe(IEnforcementGate gate) =>
        PermitsSubStrict(gate) ? new(Unenforced, Enforced: false) : new(Strict, Enforced: true);

    /// <summary>
    /// Why a chunk must be refused, or null when it may be stored. Under advisory nothing is refused. When the gate
    /// refuses sub-strict masking, the chunk must itself state <c>tamp.masking.level = strict</c>: a chunk stating a
    /// lower level, an unrecognized one, or none at all is refused, because the server cannot vouch for masking the
    /// capture did not claim. Each chunk is judged on its own claim, which is cheap (no session lookup) and is what
    /// matters: the events in it were recorded under the level it states.
    /// </summary>
    public static string? Refusal(IEnforcementGate gate, IReadOnlyDictionary<string, string>? attributes)
    {
        if (PermitsSubStrict(gate))
            return null;
        var stated = ReplaySessionAttributes.Sanitize(attributes).GetValueOrDefault(ReplaySessionAttributes.Masking);
        if (stated == Strict)
            return null;
        return stated is null
            ? "This project enforces strict replay masking (tamp.masking.level = strict); the chunk states no masking level."
            : $"This project enforces strict replay masking (tamp.masking.level = strict); the chunk states '{stated}'.";
    }

    /// <summary>
    /// The project behind a front-door key and its enforcement gate, in one database round trip (the project lookup
    /// the front door already makes, batched with the instance settings). Null when no project has the key.
    /// </summary>
    public static async Task<(Project Project, IEnforcementGate Gate)?> ResolveAsync(IQuerySession session, string key, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        var batch = session.CreateBatchQuery();
        var projectTask = batch.Query<Project>().Where(p => p.Key == key).FirstOrDefault();
        var instanceTask = batch.Load<InstanceSettings>(InstanceSettings.SingletonId);
        await batch.Execute(ct);

        var project = await projectTask;
        if (project is null)
            return null;
        var instance = await instanceTask ?? new InstanceSettings();
        return (project, EnforcementGate.Resolve(instance, project.EnforcementMode));
    }
}
