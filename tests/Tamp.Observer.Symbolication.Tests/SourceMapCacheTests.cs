using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Symbolication.Tests;

/// <summary>
/// The parsed-map cache (TOBS-80): a repeated stack is answered without loading the map again, a replaced map is
/// never served stale, and the cache stays inside its approximate size budget. Concurrent lookups share one load,
/// a map parsed at upload is put straight in, and a deleted artifact is dropped (TOBS-231). Fast lane, in-memory store.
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

    // ---- shared loads (TOBS-231) ----

    /// <summary>A store whose map reads wait for <see cref="Release"/>, and whose first <c>failures</c> reads throw,
    /// so a test can line callers up on one load before it finishes. Counts reads; thread-safe.</summary>
    private sealed class GatedStore(SymbolArtifact artifact, int failures = 0) : ISymbolArtifactStore
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _loads;
        private int _failures = failures;

        public SymbolArtifact Artifact { get; set; } = artifact;
        public int Loads => Volatile.Read(ref _loads);

        public void Release() => _gate.TrySetResult();

        public async Task<SymbolArtifact?> FindAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _loads);
            await _gate.Task.WaitAsync(ct);
            if (Interlocked.Decrement(ref _failures) >= 0)
                throw new InvalidOperationException("the database went away");
            return Artifact;
        }

        public Task SaveAsync(SymbolArtifact a, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<SymbolArtifactInfo>> ListAsync(Guid p, Guid? v = null, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SymbolArtifactInfo>>(
                [new SymbolArtifactInfo(Artifact.Id, Artifact.ServiceId, Artifact.VersionId, Artifact.GeneratedFile, Artifact.Bytes, Artifact.UploadedAtUtc, Artifact.UploadedBy)]);

        public Task<bool> DeleteAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default) => Task.FromResult(false);
    }

    private static SymbolArtifact NewArtifact(string content = MapA, Guid? id = null, DateTimeOffset? at = null) => new()
    {
        Id = id ?? Guid.NewGuid(), ProjectId = P, ServiceId = S, VersionId = V, Kind = SymbolKind.JavaScriptSourceMap,
        GeneratedFile = "app.min.js", Content = content, UploadedAtUtc = at ?? DateTimeOffset.UtcNow,
    };

    private static Task<OriginalFrame?> Resolve(SourceMapSymbolicator sut, CancellationToken ct) =>
        sut.SymbolicateAsync(P, S, V, new MinifiedFrame("app.min.js", 1, 1), ct);

    /// <summary>Waits (bounded) for a condition another thread makes true.</summary>
    private static async Task Eventually(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "timed out waiting");
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task Concurrent_first_views_of_an_uncached_map_share_one_load_and_one_parse()
    {
        var artifact = NewArtifact();
        var store = new GatedStore(artifact);
        var cache = new SourceMapCache();
        var sut = new SourceMapSymbolicator(store, cache);

        var views = Enumerable.Range(0, 8).Select(_ => Resolve(sut)).ToList();
        await Eventually(() => cache.Misses == 8 && store.Loads == 1);
        store.Release();
        var results = await Task.WhenAll(views);

        Assert.All(results, r => Assert.Equal("a.js", r!.Source));
        Assert.Equal(1, store.Loads);
        Assert.Equal((8L, 1L, 0L), (cache.Misses, cache.Loads, cache.Hits));
        Assert.Equal(0, cache.LoadsInFlight);
        Assert.True(cache.Contains(SourceMapCacheKey.For(artifact.Id, artifact.UploadedAtUtc)));

        // And the next view is a plain hit.
        Assert.Equal("a.js", (await Resolve(sut))!.Source);
        Assert.Equal((1L, 1L), (cache.Loads, cache.Hits));
    }

    [Fact]
    public async Task Concurrent_views_share_one_load_even_with_the_cache_turned_off()
    {
        var store = new GatedStore(NewArtifact());
        var cache = new SourceMapCache(0);
        var sut = new SourceMapSymbolicator(store, cache);

        var views = Enumerable.Range(0, 4).Select(_ => Resolve(sut)).ToList();
        await Eventually(() => cache.Misses == 4 && store.Loads == 1);
        store.Release();
        await Task.WhenAll(views);

        Assert.Equal(1, store.Loads);
        Assert.Equal(0, cache.Count);
        // Nothing is kept, so a later view loads again.
        await Resolve(sut);
        Assert.Equal(2, store.Loads);
    }

    [Fact]
    public async Task A_failed_load_fails_its_waiters_and_is_not_remembered()
    {
        var store = new GatedStore(NewArtifact(), failures: 1);
        var cache = new SourceMapCache();
        var sut = new SourceMapSymbolicator(store, cache);

        var views = Enumerable.Range(0, 3).Select(_ => Resolve(sut)).ToList();
        await Eventually(() => cache.Misses == 3 && store.Loads == 1);
        store.Release();
        foreach (var view in views)
            await Assert.ThrowsAsync<InvalidOperationException>(() => view);
        Assert.Equal(0, cache.LoadsInFlight);
        Assert.Equal(0, cache.Count);

        // The next view tries again, and that load succeeds and is cached.
        Assert.Equal("a.js", (await Resolve(sut))!.Source);
        Assert.Equal((2, 2L), (store.Loads, cache.Loads));
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task A_canceled_waiter_stops_waiting_without_canceling_the_load_for_the_others()
    {
        var artifact = NewArtifact();
        var store = new GatedStore(artifact);
        var cache = new SourceMapCache();
        var sut = new SourceMapSymbolicator(store, cache);
        using var leaving = new CancellationTokenSource();

        // The caller that started the load is the one that gives up.
        var first = Resolve(sut, leaving.Token);
        var second = Resolve(sut);
        await Eventually(() => cache.Misses == 2 && store.Loads == 1);
        await leaving.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(second.IsCompleted);
        store.Release();
        Assert.Equal("a.js", (await second)!.Source);
        Assert.Equal(1, store.Loads);
        Assert.True(cache.Contains(SourceMapCacheKey.For(artifact.Id, artifact.UploadedAtUtc)));
    }

    [Fact]
    public async Task A_load_every_waiter_gave_up_on_still_finishes_and_is_cached()
    {
        var store = new GatedStore(NewArtifact());
        var cache = new SourceMapCache();
        var sut = new SourceMapSymbolicator(store, cache);
        using var leaving = new CancellationTokenSource();

        var only = Resolve(sut, leaving.Token);
        await Eventually(() => store.Loads == 1);
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => only);
        store.Release();
        await Eventually(() => cache.Count == 1);

        Assert.Equal("a.js", (await Resolve(sut))!.Source);
        Assert.Equal((1, 1L), (store.Loads, cache.Hits));
    }

    [Fact]
    public async Task An_older_revision_read_in_flight_never_displaces_a_newer_one_put_meanwhile()
    {
        var old = NewArtifact(MapA, at: DateTimeOffset.UtcNow.AddMinutes(-5));
        var store = new GatedStore(old);
        var cache = new SourceMapCache();
        var sut = new SourceMapSymbolicator(store, cache);

        // A view starts loading the old revision; the re-upload lands and is put before that load finishes.
        var view = Resolve(sut);
        await Eventually(() => store.Loads == 1);
        var replaced = NewArtifact(MapB, id: old.Id, at: DateTimeOffset.UtcNow);
        cache.Put(SourceMapCacheKey.For(replaced.Id, replaced.UploadedAtUtc), SourceMapSymbolicator.TryParseSourceMap(MapB)!);
        store.Release();
        Assert.Equal("a.js", (await view)!.Source);
        await Eventually(() => cache.LoadsInFlight == 0);

        Assert.False(cache.Contains(SourceMapCacheKey.For(old.Id, old.UploadedAtUtc)));
        Assert.True(cache.Contains(SourceMapCacheKey.For(replaced.Id, replaced.UploadedAtUtc)));
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task A_load_in_flight_when_its_artifact_is_invalidated_answers_its_waiters_but_caches_nothing()
    {
        var artifact = NewArtifact();
        var store = new GatedStore(artifact);
        var cache = new SourceMapCache();
        var sut = new SourceMapSymbolicator(store, cache);

        var view = Resolve(sut);
        await Eventually(() => store.Loads == 1);
        cache.Invalidate(artifact.Id);
        store.Release();

        Assert.Equal("a.js", (await view)!.Source);
        Assert.Equal((0, 0L), (cache.Count, cache.SizeBytes));
    }

    // ---- maps parsed elsewhere (the upload) and invalidation ----

    [Fact]
    public async Task A_put_map_is_served_without_a_load()
    {
        var store = new Store();
        var artifact = store.Put("app.min.js", MapA);
        var cache = new SourceMapCache();
        var parsed = SourceMapSymbolicator.TryParseSourceMap(MapA)!;

        cache.Put(SourceMapCacheKey.For(artifact.Id, artifact.UploadedAtUtc), parsed);
        var r = await Resolve(new SourceMapSymbolicator(store, cache));

        Assert.Equal("a.js", r!.Source);
        Assert.Equal(0, store.Loads);
        Assert.Equal((1L, 0L, 0L), (cache.Hits, cache.Misses, cache.Loads));
        Assert.Equal(parsed.ApproximateBytes, cache.SizeBytes);
    }

    [Fact]
    public void A_put_replaces_the_older_revision_and_respects_the_budget()
    {
        var id = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;
        var parsed = SourceMapSymbolicator.TryParseSourceMap(MapA)!;
        var cache = new SourceMapCache();
        cache.Put(SourceMapCacheKey.For(id, at.AddMinutes(-1)), parsed);

        cache.Put(SourceMapCacheKey.For(id, at), SourceMapSymbolicator.TryParseSourceMap(MapB)!);
        // A late put of an older revision is ignored.
        cache.Put(SourceMapCacheKey.For(id, at.AddMinutes(-1)), parsed);

        Assert.True(cache.Contains(SourceMapCacheKey.For(id, at)));
        Assert.Equal(1, cache.Count);

        var tiny = new SourceMapCache(1);
        tiny.Put(SourceMapCacheKey.For(id, at), parsed);
        Assert.Equal((0, 0L), (tiny.Count, tiny.SizeBytes));
    }

    [Fact]
    public void Invalidate_drops_the_artifact_and_its_charge()
    {
        var keep = SourceMapCacheKey.For(Guid.NewGuid(), DateTimeOffset.UtcNow);
        var drop = SourceMapCacheKey.For(Guid.NewGuid(), DateTimeOffset.UtcNow);
        var cache = new SourceMapCache();
        cache.Put(keep, SourceMapSymbolicator.TryParseSourceMap(MapA)!);
        cache.Put(drop, SourceMapSymbolicator.TryParseSourceMap(MapB)!);
        var before = cache.SizeBytes;

        cache.Invalidate(drop.ArtifactId);
        cache.Invalidate(Guid.NewGuid()); // unknown: a no-op

        Assert.True(cache.Contains(keep));
        Assert.False(cache.Contains(drop));
        Assert.Equal(1, cache.Count);
        Assert.InRange(cache.SizeBytes, 1, before - 1);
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
