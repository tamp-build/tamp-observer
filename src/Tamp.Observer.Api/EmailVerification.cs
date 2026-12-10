using System.Security.Claims;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

/// <summary>What a token says about whether its <c>email</c> is verified (TOBS-129).</summary>
public enum EmailVerificationState
{
    /// <summary>The token carries <c>email_verified</c> true (a JSON boolean, or the string "true").</summary>
    Verified,

    /// <summary>The token carries <c>email_verified</c> with any value other than true: false, "false", or junk.</summary>
    Unverified,

    /// <summary>The token carries no <c>email_verified</c> claim at all.</summary>
    Unstated,
}

/// <summary>
/// Admission by email (ADR 0013) trusts the IdP's word that the caller owns the address. An IdP that lets a user
/// set their own email (many do, for a local account) would otherwise let anyone claim an allow-listed address, so
/// the admission gate also requires the IdP to say the email is verified (TOBS-129):
/// <list type="bullet">
/// <item><c>email_verified</c> present and true: admitted on the email, as before.</item>
/// <item><c>email_verified</c> present and anything else (false, "false", an unrecognised value): refused, always.</item>
/// <item><c>email_verified</c> absent: refused unless <c>OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED</c> is turned off, for
/// an IdP that never sends the claim and only issues addresses it controls.</item>
/// </list>
/// Machine identities (ADR 0019) carry no email and never reach this check.
/// </summary>
public sealed record EmailVerification(bool RequireClaim)
{
    public const string RequireKey = "OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED";
    public const string ClaimType = "email_verified";

    /// <summary>The secure default: an unstated verification is refused.</summary>
    public static EmailVerification Required { get; } = new(true);

    /// <summary>Read the setting through <paramref name="read"/> (the API passes its configuration, which carries
    /// the environment variables unprefixed and lets a test host set it). Only an explicit 0/false/off/no turns the
    /// requirement off; anything else, a typo included, keeps it on, so a mistake fails closed.</summary>
    public static EmailVerification From(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var raw = read(RequireKey)?.Trim().ToLowerInvariant();
        return new EmailVerification(raw is not ("0" or "false" or "off" or "no"));
    }

    /// <summary>Null when <paramref name="instance"/> may run with the requirement turned off; otherwise the startup
    /// error. Turning it off loosens admission, so like plain-HTTP IdP metadata it is refused on an instance whose
    /// enforcement mode is enforcing or whose mode is locked (ADR 0002, TOBS-226).</summary>
    public static string? OptOutRefusal(InstanceSettings instance)
    {
        if (!InstancePosture.RefusesDevelopmentLoosening(instance))
            return null;
        return $"{RequireKey}=false is refused: the instance enforcement mode is {InstancePosture.Describe(instance)}, and an " +
               "enforcing or locked instance must admit by email only when the identity provider vouches for the email " +
               $"with email_verified true. Remove {RequireKey} (Helm: api.oidc.requireEmailVerified=true) and have the " +
               "identity provider send the email_verified claim.";
    }

    /// <summary>The verification state <paramref name="user"/>'s token asserts. A JSON boolean claim arrives as the
    /// value "true"/"false" (with a boolean value type) and a string claim as its text, so both read the same.</summary>
    public static EmailVerificationState StateOf(ClaimsPrincipal user)
    {
        var values = user.FindAll(ClaimType).Select(c => c.Value).ToList();
        if (values.Count == 0)
            return EmailVerificationState.Unstated;
        return values.All(v => string.Equals(v.Trim(), "true", StringComparison.OrdinalIgnoreCase))
            ? EmailVerificationState.Verified
            : EmailVerificationState.Unverified;
    }

    /// <summary>Null when an email-bearing <paramref name="user"/> may be admitted on its email; otherwise the
    /// reason it may not, for the log. The reason names no identity.</summary>
    public string? Refusal(ClaimsPrincipal user) => StateOf(user) switch
    {
        EmailVerificationState.Verified => null,
        EmailVerificationState.Unverified =>
            "the token's email_verified claim is not true, so its email cannot be trusted for admission",
        _ when RequireClaim =>
            $"the token has no email_verified claim; set {RequireKey}=false only if the identity provider never sends it and issues only addresses it controls",
        _ => null,
    };
}
