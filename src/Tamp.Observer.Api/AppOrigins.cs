namespace Tamp.Observer.Api;

/// <summary>
/// Which script origins count as the app's own when deciding that a stack frame should have a source map (TOBS-80).
/// Without this, any http(s) frame is "minifiable", so a third-party CDN script lands in "missing maps" forever.
///
/// A frame is the app's own when any of these hold:
/// <list type="bullet">
/// <item>its file matches an uploaded artifact of the release (the operator said it is theirs);</item>
/// <item>its origin is listed in <c>OBSERVER_SYMBOL_APP_ORIGINS</c>;</item>
/// <item>its origin is the origin of another frame whose file has an uploaded artifact (learned from the stacks, so
/// the common single-origin app needs no configuration once one map is uploaded).</item>
/// </list>
/// When none of that is known (nothing configured and no artifact matched), every http(s) frame still counts, so a
/// release with no maps yet keeps getting the "upload source maps" hint.
/// </summary>
public sealed class AppOrigins
{
    public const string EnvVar = "OBSERVER_SYMBOL_APP_ORIGINS";

    private readonly HashSet<string> _configured;

    private AppOrigins(HashSet<string> configured) => _configured = configured;

    /// <summary>No configured origins: only artifact-derived origins narrow the set (the default).</summary>
    public static AppOrigins None { get; } = new([]);

    /// <summary>The configured origins, normalised (scheme://host[:port], lower case, default port dropped).</summary>
    public IReadOnlyCollection<string> Configured => _configured;

    /// <summary>Parses a comma-separated list of origins such as <c>https://app.example.com,https://www.example.com</c>.</summary>
    /// <exception cref="FormatException">An entry is not an http(s) origin, or carries a path, query or credentials.</exception>
    public static AppOrigins Parse(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
            return None;
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in spec.Split(','))
        {
            var entry = raw.Trim();
            if (entry.Length == 0)
                continue;
            if (!Uri.TryCreate(entry, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || (uri.AbsolutePath != "/" && uri.AbsolutePath.Length > 0)
                || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0)
                throw new FormatException($"{EnvVar}: '{entry}' must be an http(s) origin such as https://app.example.com.");
            set.Add(Normalize(uri));
        }
        return set.Count == 0 ? None : new AppOrigins(set);
    }

    /// <summary>The origin of an http(s) script URL, or null for anything else.</summary>
    public static string? OriginOf(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? Normalize(uri)
            : null;

    private static string Normalize(Uri uri) => (uri.Scheme + "://" + uri.Authority).ToLowerInvariant();

    /// <summary>
    /// Whether a minifiable frame counts as the app's (see the type summary). <paramref name="own"/> comes from
    /// <see cref="OwnOrigins"/>; when it is empty nothing narrows the set and every frame counts.
    /// </summary>
    internal static bool IsOwn(StackTraceParser.ParsedFrame frame, HashSet<string> own, IReadOnlySet<string> mappedFiles) =>
        own.Count == 0
        || (frame.View.File is { } file && mappedFiles.Contains(file))
        || (frame.Origin is { } origin && own.Contains(origin));

    /// <summary>The configured origins plus the origins of frames whose file has an uploaded artifact.</summary>
    internal HashSet<string> OwnOrigins(IEnumerable<StackTraceParser.ParsedFrame> frames, IReadOnlySet<string> mappedFiles)
    {
        var own = new HashSet<string>(_configured, StringComparer.Ordinal);
        foreach (var f in frames)
            if (f.Minifiable && f.Origin is { } o && f.View.File is { } file && mappedFiles.Contains(file))
                own.Add(o);
        return own;
    }
}
