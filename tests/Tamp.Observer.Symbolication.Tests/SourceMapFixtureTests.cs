using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Symbolication.Tests;

/// <summary>
/// Symbolication against a real esbuild source map (Fixtures/README.txt says how it was made). The minified
/// positions are the ones Node actually reported when the bundle threw, so these pin the decoder to what a
/// real toolchain emits, not to a hand-written mapping.
/// </summary>
public sealed class SourceMapFixtureTests
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly Guid P = Guid.NewGuid(), S = Guid.NewGuid(), V = Guid.NewGuid();

    private sealed class Artifacts(params SymbolArtifact[] items) : ISymbolArtifactStore
    {
        public int Lookups { get; private set; }

        public Task<SymbolArtifact?> FindAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default)
        {
            Lookups++;
            return Task.FromResult(items.FirstOrDefault(a =>
                a.ProjectId == p && a.ServiceId == s && a.VersionId == v && a.GeneratedFile == file));
        }

        public Task SaveAsync(SymbolArtifact artifact, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<SymbolArtifactInfo>> ListAsync(Guid p, Guid? v = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SymbolArtifactInfo>>(items
                .Where(a => a.ProjectId == p && (v is null || a.VersionId == v))
                .Select(a => new SymbolArtifactInfo(a.Id, a.ServiceId, a.VersionId, a.GeneratedFile, a.Bytes, a.UploadedAtUtc, a.UploadedBy))
                .ToList());
        public Task<bool> DeleteAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default) => Task.FromResult(false);
    }

    private static SymbolArtifact Map(string file = "app.min.js", string? content = null, Guid? version = null) => new()
    {
        ProjectId = P,
        ServiceId = S,
        VersionId = version ?? V,
        Kind = SymbolKind.JavaScriptSourceMap,
        GeneratedFile = file,
        Content = content ?? File.ReadAllText(Path.Combine(FixtureDir, "app.min.js.map")),
    };

    [Fact]
    public async Task Throw_site_resolves_to_original_line_with_five_lines_of_context()
    {
        var sut = new SourceMapSymbolicator(new Artifacts(Map()));

        var f = await sut.SymbolicateAsync(P, S, V, new MinifiedFrame("app.min.js", 1, 555));

        Assert.NotNull(f);
        Assert.Equal("checkout.js", f!.Source);
        Assert.Equal(5, f.Line);
        Assert.Equal(11, f.Column);
        Assert.NotNull(f.Context);
        Assert.Equal(3, f.Context!.StartLine);
        Assert.Equal(5, f.Context.Lines.Count);
        Assert.Equal("    throw new TypeError(\"quantity is not a number: \" + raw);", f.Context.Lines[5 - f.Context.StartLine]);
    }

    [Fact]
    public async Task Call_sites_resolve_with_the_callee_name()
    {
        var sut = new SourceMapSymbolicator(new Artifacts(Map()));

        var r = await sut.SymbolicateStackAsync(P, S, V,
            [new MinifiedFrame("app.min.js", 1, 631), new MinifiedFrame("app.min.js", 1, 688)]);

        Assert.Equal(("checkout.js", 11, 15, "parseQuantity"), (r.Frames[0]!.Source, r.Frames[0]!.Line, r.Frames[0]!.Column, r.Frames[0]!.Name));
        Assert.Equal(("checkout.js", 18, 14, "lineTotal"), (r.Frames[1]!.Source, r.Frames[1]!.Line, r.Frames[1]!.Column, r.Frames[1]!.Name));
    }

    [Fact]
    public async Task Stack_reports_present_and_missing_artifacts_and_loads_only_mapped_files_once()
    {
        var store = new Artifacts(Map());
        var sut = new SourceMapSymbolicator(store);

        var r = await sut.SymbolicateStackAsync(P, S, V,
        [
            new MinifiedFrame("app.min.js", 1, 555),
            new MinifiedFrame("app.min.js", 1, 631),
            new MinifiedFrame("vendor.min.js", 3, 17),
        ]);

        // The listing says vendor.min.js has no map, so only app.min.js is loaded, once for both its frames.
        Assert.Equal(1, store.Lookups);
        Assert.NotNull(r.Frames[0]);
        Assert.NotNull(r.Frames[1]);
        Assert.Null(r.Frames[2]);
        Assert.Equal(["app.min.js"], r.ArtifactFiles);
        Assert.Equal(["vendor.min.js"], r.MissingFiles);
    }

    [Fact]
    public async Task Map_for_another_version_does_not_apply()
    {
        var sut = new SourceMapSymbolicator(new Artifacts(Map(version: Guid.NewGuid())));

        var r = await sut.SymbolicateStackAsync(P, S, V, [new MinifiedFrame("app.min.js", 1, 555)]);

        Assert.Null(r.Frames[0]);
        Assert.Equal(["app.min.js"], r.MissingFiles);
    }

    [Fact]
    public async Task Corrupt_artifact_is_neither_present_nor_missing()
    {
        var sut = new SourceMapSymbolicator(new Artifacts(Map(content: """{"version":3,"mappings":"g"}""")));

        var r = await sut.SymbolicateStackAsync(P, S, V, [new MinifiedFrame("app.min.js", 1, 1)]);

        Assert.Null(r.Frames[0]);
        Assert.Empty(r.ArtifactFiles);
        Assert.Empty(r.MissingFiles);
    }

    [Fact]
    public async Task Position_outside_the_mappings_is_unresolved()
    {
        var sut = new SourceMapSymbolicator(new Artifacts(Map()));

        Assert.Null(await sut.SymbolicateAsync(P, S, V, new MinifiedFrame("app.min.js", 9, 1)));
        Assert.Null(await sut.SymbolicateAsync(P, S, V, new MinifiedFrame("app.min.js", 1, 1)));
    }

    [Fact]
    public async Task Map_without_sources_content_resolves_without_context()
    {
        const string noContent = """{"version":3,"sources":["a.ts"],"names":["go"],"mappings":"AAAAA"}""";
        var sut = new SourceMapSymbolicator(new Artifacts(Map(content: noContent)));

        var f = await sut.SymbolicateAsync(P, S, V, new MinifiedFrame("app.min.js", 1, 1));

        Assert.NotNull(f);
        Assert.Null(f!.Context);
    }

    [Fact]
    public async Task Source_root_prefixes_relative_sources_only()
    {
        const string rooted = """{"version":3,"sourceRoot":"src","sources":["a.ts","https://cdn.test/b.js"],"names":[],"mappings":"AAAA,CCAA"}""";
        var sut = new SourceMapSymbolicator(new Artifacts(Map(content: rooted)));

        var r = await sut.SymbolicateStackAsync(P, S, V,
            [new MinifiedFrame("app.min.js", 1, 1), new MinifiedFrame("app.min.js", 1, 2)]);

        Assert.Equal("src/a.ts", r.Frames[0]!.Source);
        Assert.Equal("https://cdn.test/b.js", r.Frames[1]!.Source);
    }

    [Theory]
    [InlineData("""{"version":3,"sources":[],"names":[],"mappings":""}""", true)]
    [InlineData("""{"version":2,"sources":[],"names":[],"mappings":""}""", false)]
    [InlineData("""{"version":3,"sources":[]}""", false)]
    [InlineData("""[1,2,3]""", false)]
    [InlineData("""{"version":3,"mappings":"A!"}""", false)]
    [InlineData("not json", false)]
    public void Upload_gate_accepts_only_source_map_v3(string json, bool valid) =>
        Assert.Equal(valid, SourceMapSymbolicator.IsValidSourceMap(json));

    /// <summary>One position of Fixtures/unmapped.expected.json: what Mozilla's source-map library answered for it
    /// (line 1-based, columns 0-based, all null when it reported the position unmapped).</summary>
    private sealed record ReferencePosition(
        int Line, int Column, string? Source, int? OriginalLine, int? OriginalColumn, string? Name);

    [Fact]
    public async Task Unmapped_ranges_resolve_exactly_as_the_reference_library_does()
    {
        // TOBS-130: a 1-field segment starts an unmapped range. A position inside it must come back unsymbolicated,
        // not as the mapped segment before it. The expected answers were generated by Mozilla's source-map library
        // for the same map (Fixtures/README.txt).
        var sut = new SourceMapSymbolicator(new Artifacts(Map(content: File.ReadAllText(Path.Combine(FixtureDir, "unmapped.min.js.map")))));
        var expected = System.Text.Json.JsonSerializer.Deserialize<List<ReferencePosition>>(
            File.ReadAllText(Path.Combine(FixtureDir, "unmapped.expected.json")),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.Contains(expected, p => p.Source is null);
        Assert.Contains(expected, p => p.Source is not null);

        var mismatches = new List<string>();
        foreach (var p in expected)
        {
            // A stack frame's column is 1-based; the reference library's columns are 0-based.
            var f = await sut.SymbolicateAsync(P, S, V, new MinifiedFrame("app.min.js", p.Line, p.Column + 1));
            var want = p.Source is null ? "unmapped" : $"{p.Source}:{p.OriginalLine}:{p.OriginalColumn + 1} {p.Name}";
            var got = f is null ? "unmapped" : $"{f.Source}:{f.Line}:{f.Column} {f.Name}";
            if (want != got)
                mismatches.Add($"{p.Line}:{p.Column} want {want}, got {got}");
        }

        Assert.Empty(mismatches);
    }

    [Theory]
    // Segments sharing a generated column, in either order: the mapped one, at the lowest original position, wins.
    // Each expectation is what Mozilla's source-map library answers for the same mappings.
    [InlineData("A,AAAA", 1, 1)]
    [InlineData("AAAA,A", 1, 1)]
    [InlineData("AAAA,AACA", 1, 1)]
    [InlineData("AACA,AADA", 1, 1)]
    [InlineData("AAAA,AACA,A", 6, 1)]
    public async Task Segments_at_one_column_resolve_as_the_reference_library_does(string mappings, int column, int expectedLine)
    {
        var map = $$"""{"version":3,"sources":["a.js"],"names":[],"mappings":"{{mappings}}"}""";
        var sut = new SourceMapSymbolicator(new Artifacts(Map(content: map)));

        var f = await sut.SymbolicateAsync(P, S, V, new MinifiedFrame("app.min.js", 1, column));

        Assert.NotNull(f);
        Assert.Equal(("a.js", expectedLine, 1), (f!.Source, f.Line, f.Column));
    }

    [Fact]
    public void Real_fixture_passes_the_upload_gate() =>
        Assert.True(SourceMapSymbolicator.IsValidSourceMap(File.ReadAllText(Path.Combine(FixtureDir, "app.min.js.map"))));
}
