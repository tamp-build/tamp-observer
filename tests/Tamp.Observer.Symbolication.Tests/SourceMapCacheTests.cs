using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Symbolication.Tests;

/// <summary>
/// The parsed-map cache (TOBS-80): a repeated stack is answered without loading the map again, a replaced map is
/// never served stale, and the cache stays inside its approximate size budget. Fast lane, in-memory store.
/// </summary>
public sealed class SourceMapCacheTests
{
    private static readonly Guid P = Guid.NewGuid(), S = Guid.NewGuid(), V = Guid.NewGuid();

    // Two maps for "app.min.js" that resolve line 1 column 1 to different original files.
    private const string MapA = """{"version":3,"sources":["a.js"],"names":[],"mappings":"AAAA"}""";
    private const string MapB = """{"version":3,"sources":["b.js"],"names":[],"mappings":"AAAA"}""";

    /// <summary>One artifact per release file, like the real store; counts content loads.</summary>
    private sealed class Store : ISymbolArtifactStore
    {
        public List<SymbolArtifact> Items { get; } = [];
        public int Loads { get; private set; }

        public Task<SymbolArtifact?> FindAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default)
        {
            Loads++;
            return Task.FromResult(Items.FirstOrDefault(a => a.ProjectId == p && a.ServiceId == s && a.VersionId == v && a.GeneratedFile == file));
        }

        public Task SaveAsync(SymbolArtifact artifact, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<SymbolArtifactInfo>> ListAsync(Guid p, Guid? v = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SymbolArtifactInfo>>(Items
                .Where(a => a.ProjectId == p && (v is null || a.VersionId == v))
                .Select(a => new SymbolArtifactInfo(a.Id, a.ServiceId, a.VersionId, a.GeneratedFile, a.Bytes, a.UploadedAtUtc, a.UploadedBy))
                .ToList());

        public Task<bool> DeleteAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default) => Task.FromResult(false);

        public SymbolArtifact Put(string file, string content, Guid? id = null, DateTimeOffset? at = null)
        {
            Items.RemoveAll(a => a.GeneratedFile == file);
            var artifact = new SymbolArtifact
            {
                Id = id ?? Guid.NewGuid(), ProjectId = P, ServiceId = S, VersionId = V, Kind = SymbolKind.JavaScriptSourceMap,
                GeneratedFile = file, Content = content, UploadedAtUtc = at ?? DateTimeOffset.UtcNow,
            };
            Items.Add(artifact);
            return artifact;
        }
    }

    private static Task<OriginalFrame?> Resolve(SourceMapSymbolicator sut, string file = "app.min.js") =>
        sut.SymbolicateAsync(P, S, V, new MinifiedFrame(file, 1, 1));

    [Fact]
    public async Task A_repeated_stack_is_answered_from_the_cache_without_loading_the_map()
    {
        var store = new Store();
        var artifact = store.Put("app.min.js", MapA);
        var cache = new SourceMapCache();
        var sut = new SourceMapSymbolicator(store, cache);

        var first = await Resolve(sut);
        var second = await Resolve(sut);

        Assert.Equal("a.js", first!.Source);
        Assert.Equal("a.js", second!.Source);
        Assert.Equal(1, store.Loads);
        Assert.Equal((1L, 1L), (cache.Misses, cache.Hits));
        Assert.True(cache.Contains(SourceMapCacheKey.For(artifact.Id, artifact.UploadedAtUtc)));
    }

    [Fact]
    public async Task A_replaced_map_is_reloaded_and_its_old_parse_dropped()
    {
        var store = new Store();
        var old = store.Put("app.min.js", MapA, at: DateTimeOffset.UtcNow.AddMinutes(-5));
        var cache = new SourceMapCache();
        var sut = new SourceMapSymbolicator(store, cache);
        Assert.Equal("a.js", (await Resolve(sut))!.Source);

        // Re-uploading keeps the artifact id and stamps a new upload time.
        var replaced = store.Put("app.min.js", MapB, id: old.Id, at: DateTimeOffset.UtcNow);
        var after = await Resolve(sut);
        var again = await Resolve(sut);

        Assert.Equal("b.js", after!.Source);
        Assert.Equal("b.js", again!.Source);
        Assert.Equal(2, store.Loads);
        Assert.False(cache.Contains(SourceMapCacheKey.For(old.Id, old.UploadedAtUtc)));
        Assert.True(cache.Contains(SourceMapCacheKey.For(replaced.Id, replaced.UploadedAtUtc)));
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task A_deleted_map_is_missing_even_though_its_parse_is_cached()
    {
        var store = new Store();
        store.Put("app.min.js", MapA);
        var sut = new SourceMapSymbolicator(store, new SourceMapCache());
        Assert.NotNull(await Resolve(sut));

        store.Items.Clear();
        var r = await sut.SymbolicateStackAsync(P, S, V, [new MinifiedFrame("app.min.js", 1, 1)]);

        Assert.Null(r.Frames[0]);
        Assert.Equal(["app.min.js"], r.MissingFiles);
        Assert.False(r.ReleaseHasArtifacts);
    }

    [Fact]
    public async Task Least_recently_used_maps_are_evicted_to_stay_inside_the_budget()
    {
        // Size one parse, then give the cache room for two of them but not three.
        var probe = new SourceMapCache();
        var probeStore = new Store();
        probeStore.Put("a.min.js", MapA);
        await Resolve(new SourceMapSymbolicator(probeStore, probe), "a.min.js");
        var one = probe.SizeBytes;
        Assert.True(one > 0);

        var store = new Store();
        var a = store.Put("a.min.js", MapA);
        var b = store.Put("b.min.js", MapA);
        var c = store.Put("c.min.js", MapA);
        var cache = new SourceMapCache(2 * one + one / 2);
        var sut = new SourceMapSymbolicator(store, cache);

        await Resolve(sut, "a.min.js");
        await Resolve(sut, "b.min.js");
        await Resolve(sut, "a.min.js"); // a is now the most recently used
        await Resolve(sut, "c.min.js"); // evicts b

        Assert.True(cache.Contains(SourceMapCacheKey.For(a.Id, a.UploadedAtUtc)));
        Assert.False(cache.Contains(SourceMapCacheKey.For(b.Id, b.UploadedAtUtc)));
        Assert.True(cache.Contains(SourceMapCacheKey.For(c.Id, c.UploadedAtUtc)));
        Assert.True(cache.SizeBytes <= cache.CapacityBytes);
    }

    [Fact]
    public async Task A_map_larger_than_the_whole_budget_is_not_cached()
    {
        var store = new Store();
        store.Put("app.min.js", MapA);
        var cache = new SourceMapCache(1);
        var sut = new SourceMapSymbolicator(store, cache);

        await Resolve(sut);
        await Resolve(sut);

        Assert.Equal(0, cache.Count);
        Assert.Equal(2, store.Loads);
    }

    [Fact]
    public async Task Without_a_cache_every_stack_loads_the_map()
    {
        var store = new Store();
        store.Put("app.min.js", MapA);
        var sut = new SourceMapSymbolicator(store);

        await Resolve(sut);
        await Resolve(sut);

        Assert.Equal(2, store.Loads);
    }

    [Fact]
    public void Cache_key_matches_at_millisecond_precision()
    {
        var id = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 9, 10, 0, 0, 123, TimeSpan.Zero).AddTicks(4567);

        Assert.Equal(SourceMapCacheKey.For(id, at), SourceMapCacheKey.For(id, at.AddTicks(-4567)));
        Assert.NotEqual(SourceMapCacheKey.For(id, at), SourceMapCacheKey.For(id, at.AddMilliseconds(1)));
    }

    [Fact]
    public void A_negative_budget_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new SourceMapCache(-1));
}
