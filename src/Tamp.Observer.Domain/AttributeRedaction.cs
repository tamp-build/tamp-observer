namespace Tamp.Observer.Domain;

/// <summary>
/// Privacy gating for captured attributes (TOBS-28, the "not captured" half of design 7.3; ADR 0012 capture
/// policy, baseline default). Telemetry routinely carries credential-bearing attributes (auth headers, cookies,
/// tokens, passwords). Rather than silently DROPPING them -- which leaves the UI unable to distinguish "the
/// producer never sent this" from "we gated it" -- we keep the KEY and replace the VALUE with a sentinel. The
/// surface then renders a gated attribute as "not captured", which is honest about what existed.
/// </summary>
/// <remarks>
/// This is the always-on baseline redaction. Per-Environment capture policy (ADR 0012) can layer stricter or
/// looser rules on top later; its home is <see cref="DeploymentEnvironment"/>. The matcher is a case-insensitive
/// substring test against a small set of universally sensitive tokens, deliberately conservative so correlation
/// keys (e.g. <c>tamp.session.id</c>) and diagnostic attributes (e.g. <c>exception.*</c>) are never touched.
/// "token" is the exception (TOBS-180): it is also the unit of model usage counters such as
/// <c>gen_ai.usage.input_tokens</c>, so it is matched only as a whole name segment (see <see cref="IsSensitive"/>).
/// </remarks>
public static class AttributeRedaction
{
    /// <summary>The value stored in place of a gated attribute. A distinctive, unambiguous token the surface
    /// matches exactly to render "not captured"; chosen so it cannot collide with a real attribute value.</summary>
    public const string NotCaptured = "[tamp:not-captured]";

    // Case-insensitive substrings that mark an attribute key as credential-bearing. Conservative on purpose.
    private static readonly string[] SensitiveTokens =
    [
        "authorization", "proxy-authorization", "cookie", "set-cookie",
        "password", "passwd", "secret", "api-key", "apikey", "api_key",
        "x-api-key", "credential", "private-key", "privatekey", "access-key", "access_key",
    ];

    // Single-segment spellings of a token with its kind run together (no separator, no case change).
    private static readonly HashSet<string> CompoundTokenSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "accesstoken", "authtoken", "idtoken", "refreshtoken", "apitoken", "bearertoken", "sessiontoken",
        "securitytoken", "csrftoken", "xsrftoken",
    };

    /// <summary>True when an attribute key names a credential-bearing value that must be gated.</summary>
    /// <remarks>"token" counts only as a whole name segment (TOBS-180). Segments are split on every character that
    /// is not a letter or digit and on a lower-to-upper case change, so <c>auth.token</c>, <c>access_token</c>,
    /// <c>x-csrf-token</c> and <c>refreshToken</c> are gated, as are the run-together spellings such as
    /// <c>apitoken</c>. Counters are not: the plural <c>input_tokens</c> is no "token" segment, and a "token" segment
    /// followed by "count" (<c>llm.token_count.prompt</c>, <c>tokenCount</c>) names a number, not a credential.</remarks>
    public static bool IsSensitive(string key)
    {
        foreach (var t in SensitiveTokens)
            if (key.Contains(t, StringComparison.OrdinalIgnoreCase))
                return true;
        return key.Contains("token", StringComparison.OrdinalIgnoreCase) && HasTokenSegment(key);
    }

    /// <summary>True when <paramref name="text"/> contains, anywhere and in any case, a substring that can make a key
    /// sensitive: one of the sensitive tokens, or "token". False means no key inside the text can be
    /// <see cref="IsSensitive"/>, which lets <see cref="CredentialScan"/> skip its key-value pass over ordinary text
    /// without a second copy of the list (TOBS-213).</summary>
    internal static bool MentionsSensitiveToken(ReadOnlySpan<char> text)
    {
        if (text.Contains("token", StringComparison.OrdinalIgnoreCase))
            return true;
        foreach (var t in SensitiveTokens)
            if (text.Contains(t, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static bool HasTokenSegment(string key)
    {
        var segments = Segments(key);
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (CompoundTokenSegments.Contains(segment))
                return true;
            if (!segment.Equals("token", StringComparison.OrdinalIgnoreCase))
                continue;
            var countedBy = i + 1 < segments.Count
                && (segments[i + 1].Equals("count", StringComparison.OrdinalIgnoreCase)
                    || segments[i + 1].Equals("counts", StringComparison.OrdinalIgnoreCase));
            if (!countedBy)
                return true;
        }
        return false;
    }

    // The name segments of an attribute key: runs of letters and digits, also split where a lower-case letter or a
    // digit is followed by an upper-case one.
    private static List<string> Segments(string key)
    {
        var segments = new List<string>();
        var start = -1;
        for (var i = 0; i <= key.Length; i++)
        {
            var c = i < key.Length ? key[i] : '\0';
            var inSegment = i < key.Length && char.IsLetterOrDigit(c);
            var caseBreak = inSegment && start >= 0 && char.IsUpper(c) && !char.IsUpper(key[i - 1]);
            if (start >= 0 && (!inSegment || caseBreak))
            {
                segments.Add(key[start..i]);
                start = -1;
            }
            if (inSegment && start < 0)
                start = i;
        }
        return segments;
    }

    /// <summary>Replace the value of every sensitive-keyed attribute with <see cref="NotCaptured"/>, in place.
    /// Returns the same dictionary for convenient chaining at the call site.</summary>
    public static Dictionary<string, string> Redact(Dictionary<string, string> attributes)
    {
        foreach (var key in attributes.Keys.ToArray())
            if (IsSensitive(key))
                attributes[key] = NotCaptured;
        return attributes;
    }
}
