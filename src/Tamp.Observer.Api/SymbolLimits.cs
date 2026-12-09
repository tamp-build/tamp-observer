namespace Tamp.Observer.Api;

/// <summary>
/// Operator limits for source-map handling (TOBS-80): the largest map an upload may carry and the memory budget of
/// the parsed-map cache. Both come from environment variables; a malformed value fails startup rather than being
/// half-applied.
/// </summary>
public sealed record SymbolLimits(long MaxUploadBytes, long CacheBytes)
{
    public const string MaxUploadEnvVar = "OBSERVER_SYMBOL_MAX_UPLOAD_MB";
    public const string CacheEnvVar = "OBSERVER_SYMBOL_CACHE_MB";

    /// <summary>The default upload cap: 20 MiB, enough for a large bundle's map with embedded sources, and below
    /// Kestrel's 30 MB body default so the clear 413 is what callers see.</summary>
    public const int DefaultMaxUploadMb = 20;

    /// <summary>The default parsed-map cache budget: 64 MiB of stored map JSON.</summary>
    public const int DefaultCacheMb = 64;

    private const long Mib = 1024L * 1024;

    public static SymbolLimits Default { get; } = new(DefaultMaxUploadMb * Mib, DefaultCacheMb * Mib);

    /// <summary>Reads the limits from <paramref name="get"/> (an environment lookup).</summary>
    /// <exception cref="FormatException">A value is not a whole number of MiB in range (upload cap 1 to 1024,
    /// cache 0 to 4096; 0 turns the cache off).</exception>
    public static SymbolLimits Parse(Func<string, string?> get)
    {
        ArgumentNullException.ThrowIfNull(get);
        return new SymbolLimits(
            ReadMb(get, MaxUploadEnvVar, DefaultMaxUploadMb, 1, 1024) * Mib,
            ReadMb(get, CacheEnvVar, DefaultCacheMb, 0, 4096) * Mib);
    }

    private static long ReadMb(Func<string, string?> get, string name, int fallback, int min, int max)
    {
        var raw = get(name);
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;
        if (!int.TryParse(raw.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var mb)
            || mb < min || mb > max)
            throw new FormatException($"{name}: '{raw}' must be a whole number of MiB from {min} to {max}.");
        return mb;
    }
}
