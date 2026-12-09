namespace Tamp.Observer.Domain;

/// <summary>
/// Reads an enum value from user input by its name only, case-insensitively (TOBS-130). <see cref="Enum.TryParse{TEnum}(string?, bool, out TEnum)"/>
/// also accepts a number ("7", "-1") or a comma list ("Viewer,Admin"), and returns a value no name stands for, which
/// is then stored and drops out of every view that lists by name. Every place that turns a request, query string,
/// stored admin setting or command-line argument into an enum goes through here, so reads and writes agree.
/// </summary>
public static class EnumNames
{
    /// <summary>The value named <paramref name="raw"/> (surrounding whitespace ignored), or false when it names none.</summary>
    public static bool TryParse<TEnum>(string? raw, out TEnum value) where TEnum : struct, Enum
    {
        value = default;
        if (raw is null)
            return false;
        var trimmed = raw.Trim();
        foreach (var name in Enum.GetNames<TEnum>())
        {
            if (!string.Equals(name, trimmed, StringComparison.OrdinalIgnoreCase))
                continue;
            value = Enum.Parse<TEnum>(name);
            return true;
        }
        return false;
    }

    /// <summary>Every name of <typeparamref name="TEnum"/> in lower case and value order, for error messages.</summary>
    public static IReadOnlyList<string> Lower<TEnum>() where TEnum : struct, Enum =>
        Enum.GetNames<TEnum>().Select(n => n.ToLowerInvariant()).ToArray();
}
