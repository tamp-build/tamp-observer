using System.Text.Json;

namespace Tamp.Observer.Symbolication;

/// <summary>
/// A parsed Source Map v3 (ADR 0017), decoded in-house from the base64-VLQ mappings. Resolves a generated
/// (line, column) to the original source position. Zero-based throughout, matching the spec.
/// </summary>
internal sealed class SourceMap
{
    private const string Base64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    private readonly string[] _sources;
    private readonly string?[] _sourcesContent;
    private readonly string[] _names;
    private readonly List<Segment>[] _lines;
    private readonly string[]?[] _contentLines;

    private readonly record struct Segment(int GenCol, int SrcIdx, int OrigLine, int OrigCol, int NameIdx, bool HasSource, bool HasName);

    private SourceMap(string[] sources, string?[] sourcesContent, string[] names, List<Segment>[] lines)
    {
        _sources = sources;
        _sourcesContent = sourcesContent;
        _names = names;
        _lines = lines;
        _contentLines = new string[]?[sources.Length];
        ApproximateBytes = Estimate(sources, sourcesContent, names, lines);
    }

    /// <summary>
    /// A rough estimate of the memory this parsed map holds, used to bound the parsed-map cache. Strings count
    /// two bytes a character plus object overhead; embedded source is counted twice because
    /// <see cref="ContextAround"/> also keeps it split into lines once a frame lands in it; each decoded mapping
    /// segment and each generated line's segment list count their in-memory size.
    /// </summary>
    public long ApproximateBytes { get; }

    private const int StringOverhead = 24;
    private const int SegmentBytes = 24;
    private const int ListOverhead = 56;

    private static long Estimate(string[] sources, string?[] sourcesContent, string[] names, List<Segment>[] lines)
    {
        static long Chars(string? s) => s is null ? 0 : StringOverhead + 2L * s.Length;
        long bytes = 0;
        foreach (var s in sources)
            bytes += Chars(s);
        foreach (var s in sourcesContent)
            bytes += 2 * Chars(s);
        foreach (var s in names)
            bytes += Chars(s);
        foreach (var line in lines)
            bytes += ListOverhead + (long)SegmentBytes * line.Capacity;
        return bytes;
    }

    public static SourceMap Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("a source map must be a JSON object");
        if (!root.TryGetProperty("version", out var ver) || ver.ValueKind != JsonValueKind.Number || ver.GetInt32() != 3)
            throw new FormatException("only Source Map v3 is supported");

        var sourceRoot = root.TryGetProperty("sourceRoot", out var sr) && sr.ValueKind == JsonValueKind.String
            ? sr.GetString() ?? "" : "";
        var sources = root.TryGetProperty("sources", out var s) && s.ValueKind == JsonValueKind.Array
            ? s.EnumerateArray().Select(x => WithRoot(sourceRoot, x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "")).ToArray()
            : [];
        // sourcesContent is optional and index-aligned with sources; entries may be null.
        var sourcesContent = new string?[sources.Length];
        if (root.TryGetProperty("sourcesContent", out var sc) && sc.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var x in sc.EnumerateArray())
            {
                if (i >= sources.Length)
                    break;
                sourcesContent[i++] = x.ValueKind == JsonValueKind.String ? x.GetString() : null;
            }
        }
        var names = root.TryGetProperty("names", out var n) && n.ValueKind == JsonValueKind.Array
            ? n.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : [];
        if (!root.TryGetProperty("mappings", out var m) || m.ValueKind != JsonValueKind.String)
            throw new FormatException("a source map needs a string 'mappings' field");
        var mappings = m.GetString() ?? "";

        var lineStrings = mappings.Split(';');
        var lines = new List<Segment>[lineStrings.Length];

        // srcIdx / origLine / origCol / nameIdx are deltas across the whole mappings; genCol resets per line.
        int srcIdx = 0, origLine = 0, origCol = 0, nameIdx = 0;
        for (var l = 0; l < lineStrings.Length; l++)
        {
            var segments = new List<Segment>();
            var genCol = 0;
            foreach (var seg in lineStrings[l].Split(','))
            {
                if (seg.Length == 0)
                    continue;
                var f = DecodeVlq(seg);
                genCol += f[0];
                if (f.Count >= 4)
                {
                    srcIdx += f[1];
                    origLine += f[2];
                    origCol += f[3];
                    if (f.Count >= 5)
                    {
                        nameIdx += f[4];
                        segments.Add(new Segment(genCol, srcIdx, origLine, origCol, nameIdx, true, true));
                    }
                    else
                    {
                        segments.Add(new Segment(genCol, srcIdx, origLine, origCol, 0, true, false));
                    }
                }
                else
                {
                    segments.Add(new Segment(genCol, 0, 0, 0, 0, false, false));
                }
            }
            lines[l] = segments;
        }

        return new SourceMap(sources, sourcesContent, names, lines);
    }

    private static string WithRoot(string sourceRoot, string source)
    {
        if (sourceRoot.Length == 0 || source.Contains("://", StringComparison.Ordinal) || source.StartsWith('/'))
            return source;
        return sourceRoot.EndsWith('/') ? sourceRoot + source : sourceRoot + "/" + source;
    }

    /// <summary>
    /// The original source lines around a zero-based line: <paramref name="radius"/> above and below, clamped
    /// to the file. Null when the map does not embed that source's content.
    /// </summary>
    public (int StartLine, IReadOnlyList<string> Lines)? ContextAround(int sourceIndex, int line, int radius)
    {
        if (sourceIndex < 0 || sourceIndex >= _sources.Length || _sourcesContent[sourceIndex] is not { } content)
            return null;
        var all = _contentLines[sourceIndex] ??= content.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        if (line < 0 || line >= all.Length)
            return null;
        var start = Math.Max(0, line - radius);
        var end = Math.Min(all.Length - 1, line + radius);
        var window = new List<string>(end - start + 1);
        for (var i = start; i <= end; i++)
            window.Add(all[i]);
        return (start, window);
    }

    public bool TryResolve(int generatedLine, int generatedColumn, out (string Source, int Line, int Column, string? Name) result) =>
        TryResolve(generatedLine, generatedColumn, out result, out _);

    public bool TryResolve(
        int generatedLine, int generatedColumn, out (string Source, int Line, int Column, string? Name) result, out int sourceIndex)
    {
        result = default;
        sourceIndex = -1;
        if (generatedLine < 0 || generatedLine >= _lines.Length)
            return false;

        // The segment that covers the target is the one with the greatest generated column at or before it, mapped or
        // not. A 1-field segment has no source: it starts an unmapped range, so a position inside that range is
        // unsymbolicated rather than credited to the mapped segment before it (TOBS-130). Where several segments
        // share that column, a mapped one wins and the lowest original position among them, as Mozilla's
        // source-map library resolves the same map.
        var line = _lines[generatedLine];
        var coverCol = -1;
        foreach (var seg in line)
            if (seg.GenCol <= generatedColumn && seg.GenCol > coverCol)
                coverCol = seg.GenCol;

        Segment? best = null;
        foreach (var seg in line)
        {
            if (seg.GenCol != coverCol || !seg.HasSource)
                continue;
            if (best is not { } b || (seg.SrcIdx, seg.OrigLine, seg.OrigCol).CompareTo((b.SrcIdx, b.OrigLine, b.OrigCol)) < 0)
                best = seg;
        }

        if (best is not { } match || match.SrcIdx < 0 || match.SrcIdx >= _sources.Length)
            return false;

        string? name = match.HasName && match.NameIdx >= 0 && match.NameIdx < _names.Length ? _names[match.NameIdx] : null;
        result = (_sources[match.SrcIdx], match.OrigLine, match.OrigCol, name);
        sourceIndex = match.SrcIdx;
        return true;
    }

    private static List<int> DecodeVlq(string segment)
    {
        var values = new List<int>();
        var i = 0;
        while (i < segment.Length)
        {
            int value = 0, shift = 0;
            bool continuation;
            do
            {
                if (i >= segment.Length)
                    throw new FormatException("truncated base64-VLQ value");
                var digit = Base64.IndexOf(segment[i++]);
                if (digit < 0)
                    throw new FormatException($"invalid base64-VLQ character '{segment[i - 1]}'");
                continuation = (digit & 32) != 0;
                value += (digit & 31) << shift;
                shift += 5;
            }
            while (continuation);

            // Lowest bit is the sign.
            values.Add((value & 1) != 0 ? -(value >> 1) : value >> 1);
        }
        return values;
    }
}
