using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// Server-triggered, consented capture at the replay front door (ADR 0011, TOBS-225): a chunk is stored only for a
/// session the server flagged and only when it states the host's consent verdict, in every enforcement mode. Under
/// enforcing the no-consent path is refused at the mode boundary without reading any override; under advisory the
/// override would decide, and there is none, so it is refused there too.
/// </summary>
public sealed class ReplayCapturePolicyTests
{
    private static Dictionary<string, string> Consent(string verdict) => new() { [ReplaySessionAttributes.Consent] = verdict };

    /// <summary>Every way a project ends up with an effective mode: instance mode, locked, project override.</summary>
    public static TheoryData<EnforcementMode, bool, EnforcementMode?> Postures => new()
    {
        { EnforcementMode.Advisory, false, null },
        { EnforcementMode.Enforcing, false, null },
        { EnforcementMode.Advisory, false, EnforcementMode.Enforcing },
        { EnforcementMode.Enforcing, false, EnforcementMode.Advisory },
        { EnforcementMode.Enforcing, true, EnforcementMode.Advisory },
        { EnforcementMode.Advisory, true, null },
    };

    private static IEnforcementGate Gate(EnforcementMode instance, bool locked, EnforcementMode? project) =>
        EnforcementGate.Resolve(new InstanceSettings { EnforcementMode = instance, Locked = locked }, project);

    [Theory]
    [MemberData(nameof(Postures))]
    public void A_session_the_server_did_not_trigger_is_refused_even_with_consent(EnforcementMode instance, bool locked, EnforcementMode? project)
    {
        var refusal = ReplayCapturePolicy.Refusal(Gate(instance, locked, project), triggered: false, Consent("granted"));

        Assert.NotNull(refusal);
        Assert.Equal("Replay session not triggered", refusal.Title);
    }

    [Theory]
    [MemberData(nameof(Postures))]
    public void A_triggered_session_without_a_consent_verdict_is_refused(EnforcementMode instance, bool locked, EnforcementMode? project)
    {
        var gate = Gate(instance, locked, project);

        Assert.Equal("Replay consent missing", ReplayCapturePolicy.Refusal(gate, triggered: true, attributes: null)?.Title);
        Assert.Equal("Replay consent missing", ReplayCapturePolicy.Refusal(gate, triggered: true, new Dictionary<string, string>())?.Title);
    }

    [Theory]
    [InlineData("denied")]
    [InlineData("yes")]
    [InlineData("")]
    [InlineData("   ")]
    public void A_verdict_other_than_granted_is_no_consent(string verdict)
    {
        var refusal = ReplayCapturePolicy.Refusal(new EnforcementGate(EnforcementMode.Advisory), triggered: true, Consent(verdict));

        Assert.Equal("Replay consent missing", refusal?.Title);
        Assert.Contains("tamp.replay.consent = granted", refusal!.Detail);
    }

    [Theory]
    [MemberData(nameof(Postures))]
    public void A_triggered_session_with_consent_is_stored(EnforcementMode instance, bool locked, EnforcementMode? project)
    {
        Assert.Null(ReplayCapturePolicy.Refusal(Gate(instance, locked, project), triggered: true, Consent("granted")));
        // Stated like the other privacy claims: trimmed and case-folded.
        Assert.Null(ReplayCapturePolicy.Refusal(Gate(instance, locked, project), triggered: true, Consent(" Granted ")));
    }

    [Fact]
    public void No_mode_permits_transmitting_without_consent()
    {
        Assert.False(ReplayCapturePolicy.PermitsTransmitWithoutConsent(new EnforcementGate(EnforcementMode.Advisory)));
        Assert.False(ReplayCapturePolicy.PermitsTransmitWithoutConsent(new EnforcementGate(EnforcementMode.Enforcing)));
    }

    [Fact]
    public void The_consent_claim_is_kept_on_the_session_and_nothing_else_is()
    {
        var kept = ReplaySessionAttributes.Sanitize(new Dictionary<string, string>
        {
            [ReplaySessionAttributes.Consent] = "GRANTED",
        });
        var dropped = ReplaySessionAttributes.Sanitize(Consent("denied"));

        Assert.Equal("granted", kept[ReplaySessionAttributes.Consent]);
        Assert.Empty(dropped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_directive_carries_the_floor_and_whether_the_session_is_triggered(bool triggered)
    {
        var floor = ReplayMaskingPolicy.Describe(new EnforcementGate(EnforcementMode.Enforcing));

        Assert.Equal(new ReplayPolicyResponse("strict", true, triggered), ReplayCapturePolicy.Directive(floor, triggered));
    }
}
