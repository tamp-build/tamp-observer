using System.Globalization;

namespace Tamp.Observer.Domain;

/// <summary>
/// The display form of <see cref="Issue.ShortId"/> (TOBS-65): <c>ISS-1042</c>. Issue URLs and the issue query accept
/// it, so the same token a person reads on screen is what they paste back in.
/// </summary>
public static class IssueShortId
{
    /// <summary>The prefix of the display form.</summary>
    public const string Prefix = "ISS-";

    /// <summary>The display form of a short number, e.g. <c>ISS-1042</c>.</summary>
    public static string Format(long shortId) => Prefix + shortId.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Parse the display form (<c>ISS-1042</c>, prefix case-insensitive). With <paramref name="allowBare"/>, a bare
    /// positive number (<c>1042</c>) is accepted too. Leading zeros are allowed (<c>ISS-0997</c> is 997). Anything
    /// else, including zero and negative numbers, is not a short id.
    /// </summary>
    public static bool TryParse(string? text, out long shortId, bool allowBare = false)
    {
        shortId = 0;
        var s = text?.Trim();
        if (string.IsNullOrEmpty(s))
            return false;
        if (s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            s = s[Prefix.Length..];
        else if (!allowBare)
            return false;
        if (s.Length == 0 || !s.All(char.IsAsciiDigit))
            return false;
        return long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out shortId) && shortId > 0;
    }
}
