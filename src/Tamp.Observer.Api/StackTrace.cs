using System.Text.RegularExpressions;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

// Stack traces for the issue-detail panel (TOBS-27). StackTraceParser turns a raw exception.stacktrace string (as
// captured on the occurrence: a .NET ToString(), a V8 Error.stack, or a Gecko/WebKit "fn@url:line:col" stack)
// into structured frames. StackTraceSymbolication then de-minifies the browser frames against the source maps
// uploaded for the release the occurrence came from (ADR 0017), adding source context where the map embeds it.

/// <summary>
/// A parsed (and, where an artifact exists, symbolicated) stack trace. <see cref="Symbolicated"/> is true when
/// at least one frame was resolved through an uploaded artifact; <see cref="Source"/> then names those
/// artifacts. <see cref="MissingArtifacts"/> lists the app's own generated files with no artifact for the release
/// (<see cref="VersionId"/>), which is what the "not symbolicated" warning reports; third-party scripts are left
/// out (<see cref="AppScripts"/>, TOBS-80).
/// </summary>
public sealed record StackTraceView(
    string? ErrorType, string? Message, bool Symbolicated, string? Source,
    IReadOnlyList<StackFrameView> Frames, string? Raw,
    Guid? VersionId, string? Version, IReadOnlyList<string> MissingArtifacts);

/// <summary>
/// One frame. For a symbolicated frame, File/Line/Column are the original source position and
/// <see cref="Generated"/> keeps the minified "file:line:column" it came from. <see cref="Context"/> is the
/// original source around the line when the source map embeds it.
/// </summary>
public sealed record StackFrameView(
    string Function, string? File, int? Line, bool InApp,
    int? Column, bool Symbolicated, string? Generated, SourceContextView? Context);

/// <summary>Original source lines around a frame; <see cref="StartLine"/> is the 1-based number of Lines[0].</summary>
public sealed record SourceContextView(int StartLine, IReadOnlyList<string> Lines);

/// <summary>The release an occurrence belongs to: the scope symbol artifacts are looked up in (ADR 0017).</summary>
public sealed record ReleaseScope(Guid ProjectId, Guid ServiceId, Guid VersionId, string? Version);

public static partial class StackTraceParser
{
    // .NET:  "   at Ns.Type.Method(ArgType a) in C:\path\File.cs:line 42"
    [GeneratedRegex(@"^\s*at\s+(?<fn>.+?)(?:\s+in\s+(?<file>.+):line\s+(?<line>\d+))?\s*$")]
    private static partial Regex DotNet();

    // V8:  "    at fn (https://host/app.js:12:34)"  or  "    at https://host/app.js:12:34"
    [GeneratedRegex(@"^\s*at\s+(?:(?<fn>.+?)\s+\()?(?<file>[^\s()]+?):(?<line>\d+):(?<col>\d+)\)?\s*$")]
    private static partial Regex Js();

    // Gecko / WebKit:  "fn@https://host/app.js:12:34"  or  "@https://host/app.js:12:34"
    [GeneratedRegex(@"^\s*(?<fn>[^@]*)@(?<file>\S+?):(?<line>\d+):(?<col>\d+)\s*$")]
    private static partial Regex Gecko();

    private static readonly string[] Framework =
        ["System.", "Microsoft.", "Npgsql.", "node:", "node_modules", "internal/", "anonymous"];

    /// <summary>
    /// A parsed frame plus whether it is a browser-loaded script frame a source map could apply to, and for those
    /// the origin ("https://host[:port]") the script was served from.
    /// </summary>
    internal sealed record ParsedFrame(StackFrameView View, bool Minifiable, string? Origin = null);

    public static IReadOnlyList<StackFrameView> Parse(string? raw) => ParseFrames(raw).Select(p => p.View).ToList();

    internal static IReadOnlyList<ParsedFrame> ParseFrames(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];
        var frames = new List<ParsedFrame>();
        foreach (var line in raw.Split('\n'))
        {
            var text = line.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(text))
                continue;
            if (ParseLine(text) is { } frame)
                frames.Add(frame);
        }
        return frames;
    }

    private static ParsedFrame? ParseLine(string text)
    {
        if (!text.TrimStart().StartsWith("at ", StringComparison.Ordinal))
        {
            var gecko = Gecko().Match(text);
            if (!gecko.Success)
                return null;
            var name = gecko.Groups["fn"].Value.Trim();
            return Script(name.Length > 0 ? name : "(anonymous)", gecko);
        }

        // A V8 frame ends in ":line:column", which a .NET frame never does, so a scheme-less script path
        // ("at foo (app.js:12:34)") is still a script frame.
        var js = Js().Match(text);
        if (js.Success)
            return Script(js.Groups["fn"].Success ? js.Groups["fn"].Value : "(anonymous)", js);

        var net = DotNet().Match(text);
        if (!net.Success)
            return null;
        var fn = net.Groups["fn"].Value.Trim();
        var path = net.Groups["file"].Success ? net.Groups["file"].Value : null;
        int? ln = net.Groups["line"].Success && int.TryParse(net.Groups["line"].Value, out var l) ? l : null;
        // Classify on the full path, before it is shortened for display.
        return new ParsedFrame(new StackFrameView(fn, path is null ? null : FileKey(path), ln, IsInApp(fn, path), null, false, null, null), false);
    }

    private static ParsedFrame Script(string fn, Match m)
    {
        var raw = m.Groups["file"].Value;
        var file = FileKey(raw);
        int? ln = int.TryParse(m.Groups["line"].Value, out var l) ? l : null;
        int? col = int.TryParse(m.Groups["col"].Value, out var c) ? c : null;
        // In-app classification uses the full path (raw), before it is shortened for display. Only scripts a
        // browser loaded over http(s) are candidates for a source map: node: internals and local file paths
        // are not minified bundles, and reporting them as "missing a map" would be noise.
        var minifiable = ln is not null && col is not null
            && (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        return new ParsedFrame(
            new StackFrameView(fn, file, ln, IsInApp(fn, raw), col, false, null, null), minifiable, minifiable ? Origin(raw) : null);
    }

    /// <summary>The scheme, host and port of an http(s) script URL, normalised ("https://Host:443/a.js" -> "https://host").</summary>
    internal static string? Origin(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant()
            : null;

    /// <summary>True unless the function or file looks like runtime/framework/vendor code.</summary>
    public static bool IsInApp(string function, string? file) =>
        !Framework.Any(p => function.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                            || (file?.Contains(p, StringComparison.OrdinalIgnoreCase) ?? false));

    /// <summary>
    /// The generated-file key a frame and a symbol artifact are matched on: the last path/URL segment with any
    /// query string or fragment dropped ("https://host/assets/app.min.js?v=3" -> "app.min.js").
    /// </summary>
    public static string FileKey(string file)
    {
        var cut = file.IndexOfAny(['?', '#']);
        if (cut > 0)
            file = file[..cut];
        var slash = file.LastIndexOfAny(['/', '\\']);
        return slash >= 0 && slash < file.Length - 1 ? file[(slash + 1)..] : file;
    }
}

/// <summary>
/// Which browser script frames are the app's own and so worth a source map (TOBS-80). Any http(s) frame can be
/// de-minified, but a script served from someone else's origin (an analytics tag, a CDN library) will never have a
/// map uploaded for the app's release, and reporting it as missing would leave the Issue "partly symbolicated"
/// forever. No configuration: the app's origins are learned from the artifacts themselves. An origin is the app's
/// when a frame served from it is a file that has a map uploaded for the release; maps are only uploaded for the
/// app's own bundles, so wherever those are served from is where the app's scripts live, including its own CDN.
/// <list type="bullet">
/// <item>A frame whose file has an artifact for the release always counts (and is symbolicated).</item>
/// <item>Otherwise it counts when its origin is one of the app's origins (an unmapped chunk next to a mapped
/// bundle is a genuinely missing map).</item>
/// <item>A release with no artifact at all has nothing to learn from yet, so every http(s) frame still counts:
/// that is the prompt to upload the first maps, and it narrows itself as soon as one is uploaded.</item>
/// </list>
/// </summary>
internal static class AppScripts
{
    /// <summary>The origins serving files that have a map uploaded for the release.</summary>
    internal static HashSet<string> Origins(IEnumerable<StackTraceParser.ParsedFrame> frames, IReadOnlySet<string> uploadedFiles) =>
        frames
            .Where(f => f.Minifiable && f.Origin is not null && f.View.File is { } file && uploadedFiles.Contains(file))
            .Select(f => f.Origin!)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>True when a minifiable frame is the app's own by the rule above.</summary>
    internal static bool IsAppScript(
        StackTraceParser.ParsedFrame frame, IReadOnlySet<string> uploadedFiles, IReadOnlySet<string> appOrigins,
        bool releaseHasArtifacts) =>
        frame.Minifiable
        && (!releaseHasArtifacts
            || (frame.View.File is { } file && uploadedFiles.Contains(file))
            || (frame.Origin is { } origin && appOrigins.Contains(origin)));
}

public static class StackTraceSymbolication
{
    /// <summary>
    /// The release an Issue's latest occurrence came from: the occurrence's own version when the store reports
    /// it, else the Issue's last-seen version. Null when neither resolves inside <paramref name="projectId"/>.
    /// </summary>
    public static async Task<ReleaseScope?> ResolveReleaseAsync(
        Guid projectId, Issue issue, ExceptionDetail? exception,
        Func<Guid, CancellationToken, Task<ServiceVersion?>> versionById,
        Func<Guid, long, CancellationToken, Task<ServiceVersion?>> versionBySequence,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(issue);
        ServiceVersion? version = null;
        if (exception?.VersionId is { } id && id != Guid.Empty)
            version = await versionById(id, ct);
        version ??= await versionBySequence(issue.ServiceId, issue.LastSeenVersionSequence, ct);
        if (version is null || version.ProjectId != projectId)
            return null;
        return new ReleaseScope(projectId, version.ServiceId, version.Id, version.VersionString);
    }

    /// <summary><see cref="ResolveReleaseAsync(Guid, Issue, ExceptionDetail?, Func{Guid, CancellationToken, Task{ServiceVersion?}}, Func{Guid, long, CancellationToken, Task{ServiceVersion?}}, CancellationToken)"/> over Marten.</summary>
    public static Task<ReleaseScope?> ResolveReleaseAsync(
        Guid projectId, Issue issue, ExceptionDetail? exception, IQuerySession session, CancellationToken ct = default) =>
        ResolveReleaseAsync(projectId, issue, exception,
            (id, c) => session.LoadAsync<ServiceVersion>(id, c),
            (service, sequence, c) => session.Query<ServiceVersion>()
                .FirstOrDefaultAsync(v => v.ProjectId == projectId && v.ServiceId == service && v.Sequence == sequence, c),
            ct);

    /// <summary>Parses <paramref name="raw"/> and de-minifies its browser frames against <paramref name="release"/>.</summary>
    public static async Task<StackTraceView> BuildAsync(
        string? errorType, string? message, string? raw, ReleaseScope? release, ISymbolicator symbolicator,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(symbolicator);
        var parsed = StackTraceParser.ParseFrames(raw);
        var frames = parsed.Select(p => p.View).ToList();
        var rawSource = string.IsNullOrEmpty(raw) ? null : "raw";
        var candidates = Enumerable.Range(0, parsed.Count).Where(i => parsed[i].Minifiable).ToList();
        if (release is null || candidates.Count == 0)
            return new StackTraceView(errorType, message, false, rawSource, frames, raw, release?.VersionId, release?.Version, []);

        var minified = candidates
            .Select(i => new MinifiedFrame(frames[i].File!, frames[i].Line!.Value, frames[i].Column!.Value))
            .ToList();
        var result = await symbolicator.SymbolicateStackAsync(release.ProjectId, release.ServiceId, release.VersionId, minified, ct);

        var originals = new OriginalFrame?[frames.Count];
        for (var k = 0; k < candidates.Count; k++)
            originals[candidates[k]] = result.Frames[k];

        for (var i = 0; i < frames.Count; i++)
        {
            if (originals[i] is not { } original)
                continue;
            frames[i] = Symbolicated(frames[i], original, i + 1 < frames.Count ? originals[i + 1] : null);
        }

        // Only the app's own scripts can be "missing" a map (TOBS-80): a third-party script never will have one.
        var candidateFrames = candidates.Select(i => parsed[i]).ToList();
        var missingFiles = new HashSet<string>(result.MissingFiles, StringComparer.Ordinal);
        var uploaded = candidateFrames.Select(f => f.View.File!).Where(f => !missingFiles.Contains(f)).ToHashSet(StringComparer.Ordinal);
        var releaseHasArtifacts = result.ReleaseHasArtifacts || uploaded.Count > 0;
        var appOrigins = AppScripts.Origins(candidateFrames, uploaded);
        var missing = result.MissingFiles
            .Where(file => candidateFrames.Any(f => f.View.File == file && AppScripts.IsAppScript(f, uploaded, appOrigins, releaseHasArtifacts)))
            .ToList();

        var symbolicated = Array.Exists(originals, o => o is not null);
        var source = symbolicated ? "source map " + string.Join(", ", result.ArtifactFiles) : rawSource;
        return new StackTraceView(errorType, message, symbolicated, source, frames, raw, release.VersionId, release.Version, missing);
    }

    private static StackFrameView Symbolicated(StackFrameView minified, OriginalFrame original, OriginalFrame? caller)
    {
        // A source map names the identifier at a generated position, which at a call site is the callee. So this
        // frame's own function is the name recorded at its caller's position (the next frame out); without one,
        // the minified name is the best we have.
        var function = caller?.Name is { Length: > 0 } name ? name : minified.Function;
        var context = original.Context is { } c ? new SourceContextView(c.StartLine, c.Lines) : null;
        return new StackFrameView(
            function, CleanSource(original.Source), original.Line, StackTraceParser.IsInApp(function, original.Source),
            original.Column, true, $"{minified.File}:{minified.Line}:{minified.Column}", context);
    }

    /// <summary>
    /// A readable original path: bundler scheme prefixes ("webpack://app/") and leading "./" or "../" segments
    /// are dropped, so "webpack://app/./src/cart.ts" reads "src/cart.ts".
    /// </summary>
    public static string CleanSource(string source)
    {
        var s = source;
        var scheme = s.IndexOf("://", StringComparison.Ordinal);
        if (scheme > 0)
        {
            var slash = s.IndexOf('/', scheme + 3);
            s = slash >= 0 ? s[(slash + 1)..] : s[(scheme + 3)..];
        }
        while (s.StartsWith("./", StringComparison.Ordinal) || s.StartsWith("../", StringComparison.Ordinal))
            s = s[(s.IndexOf('/') + 1)..];
        s = s.TrimStart('/');
        return s.Length > 0 ? s : source;
    }
}
