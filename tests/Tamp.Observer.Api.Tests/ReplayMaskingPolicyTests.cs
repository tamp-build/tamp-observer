using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The replay masking floor (ADR 0010 section 5, ADR 0002, TOBS-107): strict whenever the project's effective
/// enforcement mode refuses <see cref="Loosening.SubStrictPiiMasking"/>, and under it the front door refuses any chunk
/// that does not itself state strict. Advisory states no floor above inputs and refuses nothing.
/// </summary>
public sealed class ReplayMaskingPolicyTests
{
    private static readonly IEnforcementGate Advisory = new EnforcementGate(EnforcementMode.Advisory);
    private static readonly IEnforcementGate Enforcing = new EnforcementGate(EnforcementMode.Enforcing);

    private static Dictionary<string, string> Claim(string level) => new() { [ReplaySessionAttributes.Masking] = level };

    public static TheoryData<EnforcementMode, bool, EnforcementMode?, string, bool> Modes => new()
    {
        // instance mode, locked, project override -> floor, enforced
        { EnforcementMode.Advisory, false, null, "inputs", false },
        { EnforcementMode.Enforcing, false, null, "strict", true },
        { EnforcementMode.Advisory, false, EnforcementMode.Enforcing, "strict", true },
        // Unlocked: the most specific wins, so a project may relax an enforcing instance.
        { EnforcementMode.Enforcing, false, EnforcementMode.Advisory, "inputs", false },
        // Locked floor: a project may raise it, never lower it.
        { EnforcementMode.Enforcing, true, EnforcementMode.Advisory, "strict", true },
        { EnforcementMode.Enforcing, true, null, "strict", true },
        { EnforcementMode.Advisory, true, EnforcementMode.Enforcing, "strict", true },
        { EnforcementMode.Advisory, true, null, "inputs", false },
    };

    [Theory]
    [MemberData(nameof(Modes))]
    public void The_floor_follows_the_effective_mode(
        EnforcementMode instanceMode, bool locked, EnforcementMode? projectMode, string floor, bool enforced)
    {
        var gate = EnforcementGate.Resolve(new InstanceSettings { EnforcementMode = instanceMode, Locked = locked }, projectMode);

        Assert.Equal(new ReplayPolicyResponse(floor, enforced), ReplayMaskingPolicy.Describe(gate));
        Assert.Equal(!enforced, ReplayMaskingPolicy.PermitsSubStrict(gate));
    }

    [Theory]
    [InlineData("strict")]
    [InlineData("default")]
    [InlineData("inputs")]
    [InlineData("none")]
    [InlineData("made-up")]
    public void Advisory_accepts_any_claim(string level)
    {
        Assert.Null(ReplayMaskingPolicy.Refusal(Advisory, Claim(level)));
        Assert.Null(ReplayMaskingPolicy.Refusal(Advisory, null));
        Assert.Null(ReplayMaskingPolicy.Refusal(Advisory, new Dictionary<string, string>()));
    }

    [Theory]
    [InlineData("strict")]
    [InlineData(" Strict ")]
    public void Enforcing_accepts_a_strict_claim(string level) =>
        Assert.Null(ReplayMaskingPolicy.Refusal(Enforcing, Claim(level)));

    [Theory]
    [InlineData("default", "'default'")]
    [InlineData("inputs", "'inputs'")]
    [InlineData("none", "'none'")]
    public void Enforcing_refuses_a_claim_below_strict(string level, string named)
    {
        var refusal = ReplayMaskingPolicy.Refusal(Enforcing, Claim(level));

        Assert.NotNull(refusal);
        Assert.Contains("strict", refusal);
        Assert.Contains(named, refusal);
    }

    [Fact]
    public void Enforcing_refuses_a_chunk_that_states_no_level_or_one_it_cannot_vouch_for()
    {
        Assert.Contains("states no masking level", ReplayMaskingPolicy.Refusal(Enforcing, null));
        Assert.Contains("states no masking level", ReplayMaskingPolicy.Refusal(Enforcing, new Dictionary<string, string>()));
        // An unknown level is dropped by the attribute sanitizer, so it counts as no claim at all.
        Assert.Contains("states no masking level", ReplayMaskingPolicy.Refusal(Enforcing, Claim("strictish")));
        Assert.Contains("states no masking level", ReplayMaskingPolicy.Refusal(Enforcing, Claim("  ")));
        Assert.NotNull(ReplayMaskingPolicy.Refusal(Enforcing, new Dictionary<string, string> { ["tamp.identity.mode"] = "off" }));
    }

    [Fact]
    public void A_missing_gate_is_a_programming_error() =>
        Assert.Throws<ArgumentNullException>(() => ReplayMaskingPolicy.PermitsSubStrict(null!));
}
