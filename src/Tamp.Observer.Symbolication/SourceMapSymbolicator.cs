using Tamp.Observer.Domain;

namespace Tamp.Observer.Symbolication;

/// <summary>
/// Symbolicates JavaScript frames via stored Source Map v3 artifacts (ADR 0017). Storage-agnostic: it
/// depends only on <see cref="ISymbolArtifactStore"/>, so it is unit-testable with an in-memory store.
/// </summary>
public sealed class SourceMapSymbolicator(ISymbolArtifactStore artifacts) : ISymbolicator
{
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

        // One store lookup and one decode per generated file, however many frames point into it.
        var maps = new Dictionary<string, SourceMap?>(StringComparer.Ordinal);
        var present = new SortedSet<string>(StringComparer.Ordinal);
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in frames.Select(f => f.File).Distinct(StringComparer.Ordinal))
        {
            var artifact = await artifacts.FindAsync(projectId, serviceId, versionId, file, ct);
            if (artifact is null || artifact.Kind != SymbolKind.JavaScriptSourceMap)
            {
                missing.Add(file);
                maps[file] = null;
                continue;
            }
            // A corrupt map yields no symbolication, never a crash. It is uploaded, so it is not "missing".
            maps[file] = TryParse(artifact.Content);
            if (maps[file] is not null)
                present.Add(file);
        }

        var resolved = frames.Select(f => maps[f.File] is { } map ? Resolve(map, f) : null).ToList();
        return new StackSymbolication(resolved, [.. present], [.. missing]);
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
