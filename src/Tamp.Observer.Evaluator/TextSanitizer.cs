namespace Tamp.Observer.Evaluator;

/// <summary>
/// Replaces the characters a store cannot hold with U+FFFD (TOBS-133). OTLP strings may carry U+0000, which Postgres
/// refuses in <c>text</c> and in <c>jsonb</c> (SQLSTATE 22P05), and a string can carry an unpaired UTF-16 surrogate,
/// which no store can encode. Every tier is written from the same sanitized values, so a record reads the same on
/// Postgres, DuckDB (which reads Postgres) and ClickHouse. Each record that had something replaced is stamped with
/// <see cref="ResourceKeys.SanitizedChars"/>, the number of characters replaced.
/// </summary>
public static class TextSanitizer
{
    /// <summary>What an unstorable character becomes.</summary>
    public const char Replacement = '�';

    /// <summary><paramref name="value"/> with every U+0000 and every unpaired surrogate replaced by U+FFFD, adding the
    /// number replaced to <paramref name="replaced"/>. The same instance when there is nothing to replace.</summary>
    public static string Clean(string value, ref int replaced)
    {
        var first = FirstUnstorable(value);
        if (first < 0)
            return value;

        var chars = value.ToCharArray();
        for (var i = first; i < chars.Length; i++)
        {
            var c = chars[i];
            if (c == '\0')
            {
                chars[i] = Replacement;
                replaced++;
            }
            else if (char.IsHighSurrogate(c))
            {
                if (i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1]))
                    i++; // a valid pair
                else
                {
                    chars[i] = Replacement;
                    replaced++;
                }
            }
            else if (char.IsLowSurrogate(c))
            {
                chars[i] = Replacement;
                replaced++;
            }
        }
        return new string(chars);
    }

    /// <summary><see cref="Clean(string, ref int)"/> for a value that may be null.</summary>
    public static string? CleanNullable(string? value, ref int replaced) =>
        value is null ? null : Clean(value, ref replaced);

    /// <summary><paramref name="value"/> cleaned, when the count is not needed (quarantine metadata).</summary>
    public static string? Clean(string? value)
    {
        var ignored = 0;
        return CleanNullable(value, ref ignored);
    }

    // The index of the first character to replace, or -1. The common case (nothing to replace) allocates nothing.
    private static int FirstUnstorable(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\0')
                return i;
            if (char.IsSurrogate(c))
            {
                if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    i++;
                    continue;
                }
                return i;
            }
        }
        return -1;
    }
}
