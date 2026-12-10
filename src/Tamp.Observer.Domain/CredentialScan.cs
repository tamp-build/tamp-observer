using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tamp.Observer.Domain;

/// <summary>
/// The opt-in credential value scanner (TOBS-213). <see cref="AttributeRedaction"/> gates a value by its KEY, so a
/// credential written into free text (a plain-text log body, or a string attribute under a key that names nothing
/// sensitive) is stored as sent. When this scanner is on, every such string is searched for credential-shaped
/// substrings, and each one found is replaced with <see cref="AttributeRedaction.NotCaptured"/> while the text around
/// it is kept.
/// </summary>
/// <remarks>
/// <para>Off unless <see cref="EnabledKey"/> turns it on: the scan changes stored text and costs ingest time, so it is
/// the operator's decision. What it masks (the exact list is in docs/deployment.md):</para>
/// <list type="bullet">
/// <item>a JWT: three base64url segments, the first starting <c>eyJ</c>;</item>
/// <item>the value of a <c>key=value</c> or <c>key: value</c> pair (quoted or not) whose key
/// <see cref="AttributeRedaction.IsSensitive"/> flags, the same list that gates attribute keys; a leading
/// <c>Bearer</c> or <c>Basic</c> scheme word is kept, so <c>Authorization: Bearer x</c> keeps its scheme;</item>
/// <item>a token after a standalone <c>Bearer</c>, when it is token-shaped (see <see cref="IsTokenShaped"/>);</item>
/// <item>an AWS access key id: <c>AKIA</c> or <c>ASIA</c> and 16 upper-case letters or digits;</item>
/// <item>a private key PEM block, from its <c>BEGIN</c> line through its <c>END</c> line (or the end of its body when
/// it has none);</item>
/// <item>the <c>user:password</c> part of a URL that carries one.</item>
/// </list>
/// <para>There is no entropy heuristic: a UUID, a hash or a base64 blob is kept unless one of the shapes above
/// matches it, so a credential with no recognisable shape and no sensitive key in front of it is not caught.</para>
/// <para>Ingest must not be slowed by hostile input. Every pattern runs on the non-backtracking engine, whose time is
/// linear in what it scans, and each is shaped so a match attempt never looks past the run of characters it could
/// still consume; each pass is also skipped when a vectorized search shows its literal anchor is absent. Only the first
/// <see cref="MaxChars"/> characters of a value are scanned: the rest is kept as sent and counted, so a record can say
/// how much of it went unscanned.</para>
/// </remarks>
public sealed class CredentialScan
{
    /// <summary>Turns the scanner on: <c>1</c>, <c>true</c>, <c>on</c> or <c>yes</c>. Unset, blank, <c>0</c>,
    /// <c>false</c>, <c>off</c> or <c>no</c> leave it off; anything else fails startup.</summary>
    public const string EnabledKey = "OBSERVER_CREDENTIAL_SCAN_ENABLED";

    /// <summary>The most characters of one value scanned (<see cref="MinMaxChars"/> to <see cref="MaxMaxChars"/>,
    /// default <see cref="DefaultMaxChars"/>).</summary>
    public const string MaxCharsKey = "OBSERVER_CREDENTIAL_SCAN_MAX_CHARS";

    public const int DefaultMaxChars = 1_048_576;
    public const int MinMaxChars = 1_024;
    public const int MaxMaxChars = 16_777_216;

    /// <summary>The scanner turned off: <see cref="Mask"/> returns every value as it is.</summary>
    public static CredentialScan Off { get; } = new(enabled: false);

    public CredentialScan(bool enabled, int maxChars = DefaultMaxChars)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, MinMaxChars);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxChars, MaxMaxChars);
        Enabled = enabled;
        MaxChars = maxChars;
    }

    public bool Enabled { get; }

    public int MaxChars { get; }

    /// <summary>Read the scanner's settings through <paramref name="get"/>. A value that does not read fails here, so
    /// a typo cannot leave the scanner silently off (or silently on).</summary>
    public static CredentialScan FromEnvironment(Func<string, string?> get)
    {
        ArgumentNullException.ThrowIfNull(get);
        var enabled = get(EnabledKey)?.Trim().ToLowerInvariant() switch
        {
            null or "" or "0" or "false" or "off" or "no" => false,
            "1" or "true" or "on" or "yes" => true,
            _ => throw new InvalidOperationException(
                $"{EnabledKey} must be 1, true, on or yes to turn the credential scan on, or 0, false, off, no or unset "
                + $"to leave it off, not '{get(EnabledKey)}'."),
        };
        var raw = get(MaxCharsKey);
        var maxChars = DefaultMaxChars;
        if (!string.IsNullOrWhiteSpace(raw)
            && (!int.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out maxChars)
                || maxChars < MinMaxChars || maxChars > MaxMaxChars))
            throw new InvalidOperationException(
                $"{MaxCharsKey} must be a whole number of characters from {MinMaxChars} to {MaxMaxChars}, not '{raw}'.");
        return new CredentialScan(enabled, maxChars);
    }

    private const RegexOptions Linear = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    // Three base64url segments, the header a JSON object ("eyJ" is the encoding of '{"'). The signature may be empty
    // (an unsigned token is still a credential). Each segment is a run the next character outside the class ends.
    private static readonly Regex Jwt = new(@"eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]*", Linear);

    // A key, an optional closing quote (plain or JSON-escaped), then ':' or '='. Only the key and its separator: the
    // value is read in code (ReadValue), so a key inside another pair's value is still found, and the key is judged by
    // AttributeRedaction.IsSensitive, never by a second list.
    private static readonly Regex KeyThenSeparator = new(@"[A-Za-z0-9_.\-]+\\?[""']?[ \t]*[:=]", Linear);

    // "Bearer" on its own, then a token68 value (RFC 7235) of at least 16 characters.
    private static readonly Regex Bearer = new(@"\bbearer[ \t]+[A-Za-z0-9\-._~+/]{16,}=*", Linear | RegexOptions.IgnoreCase);

    private static readonly Regex AwsAccessKeyId = new(@"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b", Linear);

    // The BEGIN line, a body of base64, whitespace, the escaped "\n" of a JSON string and the legacy encryption headers
    // ("Proc-Type: 4,ENCRYPTED", "DEK-Info: AES-128-CBC,..."), then the END line when there is one. A '-' in the body
    // must be followed by a letter or digit, so the body can never run into the "-----" of the END line or of a later
    // block, which bounds every match attempt by the body it covers.
    private static readonly Regex PrivateKeyPem = new(
        @"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----(?:[A-Za-z0-9+/=\s\\:,]|-[A-Za-z0-9])*(?:-----END [A-Z0-9 ]*PRIVATE KEY-----)?",
        Linear);

    // scheme://user:password@ : the user stops at ':', the password runs to the last '@' before the host. Neither may
    // start with '[', so a URL already masked to "scheme://[tamp:not-captured]@host" is not masked again.
    private static readonly Regex UrlUserInfo = new(
        @"[A-Za-z][A-Za-z0-9+.\-]*://[^\s/?#@:""'<>\[\]]*:(?:[^\s/?#""'<>\[][^\s/?#""'<>]*)?@", Linear);

    /// <summary>
    /// <paramref name="value"/> with every credential-shaped substring in its first <see cref="MaxChars"/> characters
    /// replaced by <see cref="AttributeRedaction.NotCaptured"/>; the same instance when the scanner is off or nothing
    /// matched. Adds the substrings masked to <paramref name="masked"/> (overlapping finds count once) and the
    /// characters past the cap, which were not scanned, to <paramref name="unscanned"/>.
    /// </summary>
    public string Mask(string value, ref int masked, ref int unscanned)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Enabled || value.Length == 0)
            return value;

        var length = Math.Min(value.Length, MaxChars);
        // Never cut a surrogate pair at the cap.
        if (length < value.Length && char.IsHighSurrogate(value[length - 1]))
            length--;
        if (length < value.Length)
            unscanned += value.Length - length;

        var text = value.AsSpan(0, length);
        List<(int Start, int End)>? found = null;

        if (text.Contains("eyJ", StringComparison.Ordinal))
            AddWhole(Jwt, text, ref found);
        if (text.Contains("PRIVATE KEY", StringComparison.Ordinal))
            AddWhole(PrivateKeyPem, text, ref found);
        if (text.Contains("AKIA", StringComparison.Ordinal) || text.Contains("ASIA", StringComparison.Ordinal))
            AddWhole(AwsAccessKeyId, text, ref found);
        // The masked part of these two is found in the match rather than captured: the engine finds a capture with a
        // further pass over the match, which a plain match does not need.
        if (text.Contains("://", StringComparison.Ordinal))
            foreach (var m in UrlUserInfo.EnumerateMatches(text))
            {
                // The user information: from after "://" up to the closing '@'.
                var start = m.Index + text.Slice(m.Index, m.Length).IndexOf("://", StringComparison.Ordinal) + 3;
                Add(start, m.Index + m.Length - 1 - start, ref found);
            }
        if (text.Contains("bearer", StringComparison.OrdinalIgnoreCase))
            foreach (var m in Bearer.EnumerateMatches(text))
            {
                // The token: after "bearer" and the blanks that follow it.
                var start = SkipBlanks(text, m.Index + "bearer".Length);
                var token = text[start..(m.Index + m.Length)];
                if (IsTokenShaped(token))
                    Add(start, token.Length, ref found);
            }
        if (text.IndexOfAny(':', '=') >= 0 && AttributeRedaction.MentionsSensitiveToken(text))
            AddSensitiveValues(text, ref found);

        if (found is null)
            return value;

        found.Sort();
        var sb = new StringBuilder(value.Length);
        var copied = 0;
        var i = 0;
        while (i < found.Count)
        {
            var (start, end) = found[i++];
            // Overlapping and touching finds become one mask.
            while (i < found.Count && found[i].Start <= end)
                end = Math.Max(end, found[i++].End);
            sb.Append(value, copied, start - copied).Append(AttributeRedaction.NotCaptured);
            copied = end;
            masked++;
        }
        sb.Append(value, copied, value.Length - copied);
        return sb.ToString();
    }

    /// <summary>Whether the word after a standalone "Bearer" looks like a token rather than prose: it holds a digit, a
    /// symbol of the token68 alphabet, or an upper-case letter after its first character. "Bearer
    /// Instrumentalities" stays; a random token of 16 or more characters almost never has none of these.</summary>
    private static bool IsTokenShaped(ReadOnlySpan<char> token)
    {
        for (var i = 0; i < token.Length; i++)
        {
            var c = token[i];
            if (char.IsAsciiDigit(c) || c is '-' or '.' or '_' or '~' or '+' or '/' or '=' || (i > 0 && char.IsAsciiLetterUpper(c)))
                return true;
        }
        return false;
    }

    // The value of every pair whose key is sensitive. A key that starts inside a value already masked is skipped:
    // that text is masked anyway, and skipping it keeps the work linear (a run such as "password=password=..." would
    // otherwise read the same value once per key in it).
    private static void AddSensitiveValues(ReadOnlySpan<char> text, ref List<(int Start, int End)>? found)
    {
        var maskedTo = 0;
        foreach (var m in KeyThenSeparator.EnumerateMatches(text))
        {
            if (m.Index < maskedTo)
                continue;
            var keyEnd = m.Index;
            while (keyEnd < text.Length && IsKeyChar(text[keyEnd]))
                keyEnd++;
            if (!AttributeRedaction.IsSensitive(text[m.Index..keyEnd].ToString()))
                continue;
            var (start, end) = ReadValue(text, m.Index + m.Length);
            if (end <= start || text[start..end].SequenceEqual(AttributeRedaction.NotCaptured))
                continue;
            Add(start, end - start, ref found);
            maskedTo = end;
        }
    }

    private static bool IsKeyChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-';

    // The value after a separator: spaces, an optional "Bearer" or "Basic" scheme word (kept), then a double-quoted,
    // single-quoted or JSON-escaped double-quoted string (its content), or a bare run ended by whitespace, a quote or a
    // delimiter. An unterminated quote (none before the end of the line) is no value. Empty when there is none.
    private static (int Start, int End) ReadValue(ReadOnlySpan<char> text, int p)
    {
        p = SkipBlanks(text, p);
        foreach (var scheme in (ReadOnlySpan<string>)["bearer", "basic"])
            if (text[p..].StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            {
                var after = SkipBlanks(text, p + scheme.Length);
                if (after > p + scheme.Length && after < text.Length && text[after] is not ('\r' or '\n'))
                    p = after;
                break;
            }
        if (p >= text.Length)
            return (p, p);

        if (text[p] is '"' or '\'')
        {
            var close = text[(p + 1)..].IndexOfAny(text[p], '\r', '\n');
            return close >= 0 && text[p + 1 + close] == text[p] ? (p + 1, p + 1 + close) : (p, p);
        }
        if (text[p] == '\\' && p + 1 < text.Length && text[p + 1] == '"')
        {
            var close = text[(p + 2)..].IndexOfAny('"', '\r', '\n');
            var quote = p + 2 + close;
            return close >= 0 && text[quote] == '"' && text[quote - 1] == '\\' && quote - 1 >= p + 2
                ? (p + 2, quote - 1)
                : (p, p);
        }
        var run = text[p..].IndexOfAny(BareValueEnd);
        return (p, run < 0 ? text.Length : p + run);
    }

    private static readonly System.Buffers.SearchValues<char> BareValueEnd =
        System.Buffers.SearchValues.Create(" \t\r\n\f\v\"',;&<>(){}[]");

    private static int SkipBlanks(ReadOnlySpan<char> text, int p)
    {
        while (p < text.Length && text[p] is ' ' or '\t')
            p++;
        return p;
    }

    private static void AddWhole(Regex regex, ReadOnlySpan<char> text, ref List<(int Start, int End)>? found)
    {
        foreach (var m in regex.EnumerateMatches(text))
            Add(m.Index, m.Length, ref found);
    }

    private static void Add(int index, int length, ref List<(int Start, int End)>? found)
    {
        if (length > 0)
            (found ??= []).Add((index, index + length));
    }
}
