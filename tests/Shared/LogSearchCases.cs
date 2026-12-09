namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// The log text search parity table (TOBS-124), linked into the DuckDB and ClickHouse test projects: log bodies
/// carrying the characters a LIKE pattern gives meaning to ('%', '_', '\') and quote characters, and searches whose
/// literal answer differs from the answer a wildcard or escape reading would give. Each tier is asserted equal to the
/// Postgres floor, and the floor to <see cref="Case.Expected"/>, so all three tiers return the same rows.
/// </summary>
internal static class LogSearchCases
{
    /// <summary>One search and the tags of the bodies it must return, in tag order.</summary>
    public sealed record Case(string Search, string[] Expected);

    /// <summary>Each body starts with its tag, so a result reads back as tags.</summary>
    public static readonly (string Tag, string Body)[] Bodies =
    [
        ("S01", "S01 progress 100% done"),
        ("S02", "S02 progress 1000 done"),
        ("S03", "S03 user_id=7"),
        ("S04", "S04 userXid=7"),
        ("S05", @"S05 path C:\temp\new"),
        ("S06", "S06 path C:temp"),
        ("S07", "S07 it's done"),
        ("S08", "S08 say \"hi\""),
        ("S09", "S09 Plain Text"),
        ("S10", "S10 mix a%_b\\c'd\"e"),
    ];

    public static readonly Case[] Cases =
    [
        // A wildcard reading of '%' would also return S02 ("100" followed by anything), or every body.
        new("100%", ["S01"]),
        new("%", ["S01", "S10"]),
        // A wildcard reading of '_' would return S04 too, or every body.
        new("user_id", ["S03"]),
        new("_", ["S03", "S10"]),
        // An escape reading of '\' would drop it and turn C:\t into C:t, which S06 contains.
        new(@"\", ["S05", "S10"]),
        new(@"C:\t", ["S05"]),
        new(@"\new", ["S05"]),
        // Quotes are plain characters of a bound value: neither doubled nor stripped.
        new("'", ["S07", "S10"]),
        new("it's", ["S07"]),
        new("''", []),
        new("\"", ["S08", "S10"]),
        new("\"hi\"", ["S08"]),
        new("%_", ["S10"]),
        new("a%_b\\c'd\"", ["S10"]),
        // Still case-insensitive.
        new("PLAIN text", ["S09"]),
    ];

    /// <summary>The tags of the bodies a result returned, in tag order.</summary>
    public static string[] Tags(IEnumerable<string?> bodies) =>
        bodies.Select(b => b![..3]).Order(StringComparer.Ordinal).ToArray();
}
