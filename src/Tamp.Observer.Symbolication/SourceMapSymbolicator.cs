using Tamp.Observer.Domain;

namespace Tamp.Observer.Symbolication;

/// <summary>
/// Symbolicates JavaScript frames via stored Source Map v3 artifacts (ADR 0017). Storage-agnostic: it
/// depends only on <see cref="ISymbolArtifactStore"/>, so it is unit-testable with an in-memory store.
/// Parsed maps are kept in a <see cref="SourceMapCache"/> keyed by artifact id and upload time (TOBS-80): a stack
/// costs one metadata listing of the release's artifacts, and a map's content is loaded and decoded only when that
/// revision of it is not already cached. Without a cache passed in, every call loads and parses afresh.
/// </summary>
public sealed class SourceMapSymbolicator(ISymbolArtifactStore artifacts, SourceMapCache? cache = null) : ISymbolicator
{
    private readonly SourceMapCache _cache = cache ?? new SourceMapCache(0);

    /// <summary>Lines of original source shown above and below the failing line (five lines in all).</summary>
    public const int ContextRadius = 2;

    public async Task<OriginalFrame?> SymbolicateAsync(
        Guid projectId, Guid serviceId, Guid versionId, MinifiedFrame frame, CancellationToken ct = default)
    {
        var result = await SymbolicateStackAsync(projectId, serviceId, versionId, [frame], ct);
        return result.Frames[0];
    }

    public async Task<StackSymbolication> SymbolicateStackAsync(
        Guid projectId, Guid serviceId, Guid versionId, IReadOnlyList<MinifiedFrame> frames, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(frames);

        // What the release has, without content: which files have a map, and which revision of each.
        var uploaded = new Dictionary<string, SymbolArtifactInfo>(StringComparer.Ordinal);
        foreach (var info in await artifacts.ListAsync(projectId, versionId, ct))
        {
            if (info.ServiceId == serviceId && info.VersionId == versionId)
                uploaded.TryAdd(info.GeneratedFile, info);
        }

        // At most one load and one decode per generated file, however many frames point into it, and none when the
        // cache already holds that revision of the map.
        var maps = new Dictionary<string, SourceMap?>(StringComparer.Ordinal);
        var present = new SortedSet<string>(StringComparer.Ordinal);
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in frames.Select(f => f.File).Distinct(StringComparer.Ordinal))
        {
            maps[file] = null;
            if (!uploaded.TryGetValue(file, out var info))
            {
                missing.Add(file);
                continue;
            }
            if (_cache.TryGet(SourceMapCacheKey.For(info.Id, info.UploadedAtUtc), out var cached))
            {
                maps[file] = cached;
                present.Add(file);
                continue;
            }
            var artifact = await artifacts.FindAsync(projectId, serviceId, versionId, file, ct);
            if (artifact is null || artifact.Kind != SymbolKind.JavaScriptSourceMap)
            {
                // Deleted between the listing and the load: it is missing now.
                missing.Add(file);
                continue;
            }
            // A corrupt map yields no symbolication, never a crash. It is uploaded, so it is not "missing".
            if (TryParse(artifact.Content) is not { } map)
                continue;
            // Keyed by what was actually loaded, so a replace racing this read caches the new revision correctly.
            _cache.Add(SourceMapCacheKey.For(artifact.Id, artifact.UploadedAtUtc), map);
            maps[file] = map;
            present.Add(file);
        }

        var resolved = frames.Select(f => maps[f.File] is { } map ? Resolve(map, f) : null).ToList();
        return new StackSymbolication(resolved, [.. present], [.. missing], uploaded.Count > 0);
    }

    /// <summary>True when <paramref name="json"/> decodes as a Source Map v3 (the upload gate).</summary>
    public static bool IsValidSourceMap(string json) => TryParse(json) is not null;

    private static SourceMap? TryParse(string json)
    {
        try
        {
            return SourceMap.Parse(json);
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static OriginalFrame? Resolve(SourceMap map, MinifiedFrame frame)
    {
        // Stack frames are 1-based; the source map is 0-based.
        if (!map.TryResolve(frame.Line - 1, frame.Column - 1, out var r, out var sourceIndex))
            return null;

        SourceContext? context = null;
        if (map.ContextAround(sourceIndex, r.Line, ContextRadius) is { } window)
            context = new SourceContext(window.StartLine + 1, window.Lines);

        return new OriginalFrame(r.Source, r.Line + 1, r.Column + 1, r.Name, context);
    }
}
