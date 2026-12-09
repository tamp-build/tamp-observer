using Tamp.Observer.Domain;
using Tamp.Observer.Symbolication;
using Xunit;

namespace Tamp.Observer.Symbolication.Tests;

/// <summary>
/// Pure unit tests for source-map symbolication (ADR 0017) with an in-memory artifact store. Fast lane.
/// The map has two generated lines; mappings decode to deterministic positions:
///   line 0 segment [0,0,0,0,0] -> source app.js (0,0) name "greet"
///   line 1 segment [0,0,1,0]   -> source app.js (1,0) no name
/// </summary>
public sealed class SourceMapSymbolicatorTests
{
    private const string Map = """{"version":3,"file":"app.min.js","sources":["app.js"],"names":["greet"],"mappings":"AAAAA;AACA"}""";

    private sealed class InMemoryArtifacts : ISymbolArtifactStore
    {
        public SymbolArtifact? Artifact { get; init; }
        public Task<SymbolArtifact?> FindAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default) =>
            Task.FromResult(Artifact is not null && Artifact.GeneratedFile == file ? Artifact : null);
        public Task SaveAsync(SymbolArtifact artifact, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<SymbolArtifactInfo>> ListAsync(Guid p, Guid? v = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SymbolArtifactInfo>>([]);
        public Task<bool> DeleteAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default) => Task.FromResult(false);
    }

    private static SymbolArtifact Artifact(string content = Map) => new()
    {
        ProjectId = Guid.NewGuid(),
        ServiceId = Guid.NewGuid(),
        VersionId = Guid.NewGuid(),
        Kind = SymbolKind.JavaScriptSourceMap,
        GeneratedFile = "app.min.js",
        Content = content,
    };

    [Fact]
    public async Task Resolves_first_line_frame_with_name()
    {
        var art = Artifact();
        var sut = new SourceMapSymbolicator(new InMemoryArtifacts { Artifact = art });

        var original = await sut.SymbolicateAsync(art.ProjectId, art.ServiceId, art.VersionId, new MinifiedFrame("app.min.js", 1, 1));

        Assert.NotNull(original);
        Assert.Equal("app.js", original!.Source);
        Assert.Equal(1, original.Line);
        Assert.Equal(1, original.Column);
        Assert.Equal("greet", original.Name);
    }

    [Fact]
    public async Task Resolves_second_line_frame_without_name()
    {
        var art = Artifact();
        var sut = new SourceMapSymbolicator(new InMemoryArtifacts { Artifact = art });

        var original = await sut.SymbolicateAsync(art.ProjectId, art.ServiceId, art.VersionId, new MinifiedFrame("app.min.js", 2, 1));

        Assert.NotNull(original);
        Assert.Equal("app.js", original!.Source);
        Assert.Equal(2, original.Line);
        Assert.Null(original.Name);
    }

    [Fact]
    public async Task Returns_null_when_no_artifact()
    {
        var sut = new SourceMapSymbolicator(new InMemoryArtifacts { Artifact = null });
        Assert.Null(await sut.SymbolicateAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new MinifiedFrame("missing.js", 1, 1)));
    }

    [Fact]
    public async Task Returns_null_on_corrupt_map()
    {
        var art = Artifact(content: "not a source map");
        var sut = new SourceMapSymbolicator(new InMemoryArtifacts { Artifact = art });
        Assert.Null(await sut.SymbolicateAsync(art.ProjectId, art.ServiceId, art.VersionId, new MinifiedFrame("app.min.js", 1, 1)));
    }

    // ---- parsed-map cache (TOBS-80) ----

    private const string OtherMap = """{"version":3,"file":"app.min.js","sources":["other.js"],"names":["other"],"mappings":"AAAAA;AACA"}""";

    /// <summary>A store that lists artifact metadata without content and counts content loads, like the real one.</summary>
    private sealed class CountingArtifacts : ISymbolArtifactStore
    {
        public SymbolArtifact? Artifact { get; set; }
        public int Finds { get; private set; }
        public Task<SymbolArtifact?> FindAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default)
        {
            Finds++;
            return Task.FromResult(Artifact is not null && Artifact.GeneratedFile == file ? Artifact : null);
        }
        public Task SaveAsync(SymbolArtifact artifact, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<SymbolArtifactInfo>> ListAsync(Guid p, Guid? v = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SymbolArtifactInfo>>(Artifact is { } a
                ? [new SymbolArtifactInfo(a.Id, a.ServiceId, a.VersionId, a.GeneratedFile, a.Bytes, a.UploadedAtUtc, null)]
                : []);
        public Task<bool> DeleteAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default) => Task.FromResult(false);
    }

    private static SymbolArtifact Stored(string content, DateTimeOffset uploaded, Guid? id = null)
    {
        var a = Artifact(content);
        a.Id = id ?? Guid.NewGuid();
        a.UploadedAtUtc = uploaded;
        a.Bytes = content.Length;
        return a;
    }

    [Fact]
    public async Task Second_symbolication_of_the_same_artifact_is_served_from_the_cache()
    {
        var art = Stored(Map, DateTimeOffset.UnixEpoch);
        var store = new CountingArtifacts { Artifact = art };
        var cache = new ParsedMapCache();
        var sut = new SourceMapSymbolicator(store, cache);
        var frame = new MinifiedFrame("app.min.js", 1, 1);

        var first = await sut.SymbolicateAsync(art.ProjectId, art.ServiceId, art.VersionId, frame);
        var second = await sut.SymbolicateAsync(art.ProjectId, art.ServiceId, art.VersionId, frame);

        Assert.Equal(first, second);
        Assert.Equal("app.js", second!.Source);
        Assert.Equal(1, store.Finds); // the map content was loaded and parsed once
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task Replacing_the_artifact_invalidates_the_cached_parse()
    {
        var id = Guid.NewGuid();
        var art = Stored(Map, DateTimeOffset.UnixEpoch, id);
        var store = new CountingArtifacts { Artifact = art };
        var cache = new ParsedMapCache();
        var sut = new SourceMapSymbolicator(store, cache);
        var frame = new MinifiedFrame("app.min.js", 1, 1);
        Assert.Equal("app.js", (await sut.SymbolicateAsync(art.ProjectId, art.ServiceId, art.VersionId, frame))!.Source);

        // Same artifact id (the store keeps it on replace), new content and upload time.
        var replacement = Stored(OtherMap, DateTimeOffset.UnixEpoch.AddMinutes(5), id);
        replacement.ProjectId = art.ProjectId; replacement.ServiceId = art.ServiceId; replacement.VersionId = art.VersionId;
        store.Artifact = replacement;
        var after = await sut.SymbolicateAsync(art.ProjectId, art.ServiceId, art.VersionId, frame);

        Assert.Equal("other.js", after!.Source);
        Assert.Equal(2, store.Finds);
        Assert.Equal(1, cache.Count); // the stale entry was replaced, not kept beside the new one
    }

    [Fact]
    public async Task Cache_is_bounded_and_evicts_the_least_recently_used_map()
    {
        var cache = new ParsedMapCache(maxBytes: Map.Length * 2);
        var a = Stored(Map, DateTimeOffset.UnixEpoch);
        var b = Stored(Map, DateTimeOffset.UnixEpoch);
        var c = Stored(Map, DateTimeOffset.UnixEpoch);
        foreach (var x in new[] { a, b, c })
            cache.Put(x.Id, x.UploadedAtUtc, x.Bytes, SourceMap.Parse(Map));

        Assert.Equal(2, cache.Count);
        Assert.False(cache.TryGet(a.Id, a.UploadedAtUtc, out _)); // oldest was evicted
        Assert.True(cache.TryGet(b.Id, b.UploadedAtUtc, out _));
        Assert.True(cache.TryGet(c.Id, c.UploadedAtUtc, out _));
        Assert.True(cache.Bytes <= cache.MaxBytes);
    }

    [Fact]
    public void Cache_skips_maps_larger_than_the_budget_and_can_be_turned_off()
    {
        var big = Stored(Map, DateTimeOffset.UnixEpoch);
        var small = new ParsedMapCache(maxBytes: 10);
        small.Put(big.Id, big.UploadedAtUtc, big.Bytes, SourceMap.Parse(Map));
        var off = new ParsedMapCache(maxBytes: 0);
        off.Put(big.Id, big.UploadedAtUtc, 1, SourceMap.Parse(Map));

        Assert.Equal(0, small.Count);
        Assert.Equal(0, off.Count);
    }
}
