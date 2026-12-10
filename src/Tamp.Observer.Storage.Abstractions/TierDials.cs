namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// The deployment tier dials (ADR 0004/0005/0006), read the same way by every host (TOBS-137): unset or blank keeps
/// the floor default, a known value matches case-insensitively and comes back in its canonical lower-case spelling,
/// and anything else refuses to start with a message naming the valid values. A silent fallback is the failure this
/// guards against: a typo in <c>OBSERVER_SINK</c> left the evaluator writing Postgres while the API, dialed to
/// ClickHouse, read an empty tier.
/// </summary>
public static class TierDials
{
    public const string SinkVariable = "OBSERVER_SINK";
    public const string StoreVariable = "OBSERVER_STORE";
    public const string RawBucketVariable = "OBSERVER_RAWBUCKET";
    public const string ClickHouseVariable = "OBSERVER_CLICKHOUSE";

    /// <summary>Where the evaluator writes admitted telemetry. The first value is the default.</summary>
    public static readonly IReadOnlyList<string> SinkValues = ["postgres", "clickhouse"];

    /// <summary>Which engine answers the API's read queries. The first value is the default.</summary>
    public static readonly IReadOnlyList<string> StoreValues = ["postgres", "duckdb", "clickhouse"];

    /// <summary>The raw bucket the evaluator drains. The first value is the default.</summary>
    public static readonly IReadOnlyList<string> RawBucketValues = ["file", "valkey"];

    /// <summary>The evaluator's write tier from <c>OBSERVER_SINK</c>.</summary>
    public static string Sink(string? value) => Parse(SinkVariable, value, SinkValues);

    /// <summary>The API's read tier from <c>OBSERVER_STORE</c>.</summary>
    public static string Store(string? value) => Parse(StoreVariable, value, StoreValues);

    /// <summary>The evaluator's raw-bucket tier from <c>OBSERVER_RAWBUCKET</c>.</summary>
    public static string RawBucket(string? value) => Parse(RawBucketVariable, value, RawBucketValues);

    /// <summary>The ClickHouse connection string from <c>OBSERVER_CLICKHOUSE</c>, or null when it is unset, empty or
    /// whitespace (TOBS-209). A blank value names no server, so it counts as unset rather than reaching the ClickHouse
    /// client and failing on the first write or read.</summary>
    public static string? ClickHouse(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The ClickHouse connection string a dial set to clickhouse needs, or the startup error naming
    /// <paramref name="dialVariable"/> when <c>OBSERVER_CLICKHOUSE</c> is unset or blank (TOBS-209).</summary>
    public static string RequireClickHouse(string dialVariable, string? value) =>
        ClickHouse(value) ?? throw new InvalidOperationException(
            $"{dialVariable}=clickhouse requires {ClickHouseVariable} (connection string), which is unset or empty.");

    /// <summary>Resolve <paramref name="value"/> of <paramref name="variable"/> against <paramref name="allowed"/>,
    /// whose first entry is the default. Throws <see cref="InvalidOperationException"/> for an unknown value.</summary>
    public static string Parse(string variable, string? value, IReadOnlyList<string> allowed)
    {
        ArgumentOutOfRangeException.ThrowIfZero(allowed.Count);
        if (string.IsNullOrWhiteSpace(value))
            return allowed[0];
        var trimmed = value.Trim();
        foreach (var candidate in allowed)
        {
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        throw new InvalidOperationException(
            $"{variable} '{value}' is not one of: {string.Join(", ", allowed)}. Unset, it defaults to {allowed[0]}.");
    }
}
