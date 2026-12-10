namespace Tamp.Observer.Symbolication;

/// <summary>
/// Which stored artifact, in which revision, a cached parse came from: the artifact id plus its upload time.
/// Re-uploading a release file keeps the artifact id and stamps a new upload time, so a replaced map is a new key
/// and the stale parse is never served. The time is kept to the millisecond so a listing that reads it back at
/// database precision still matches the full document.
/// </summary>
public readonly record struct SourceMapCacheKey(Guid ArtifactId, long UploadedAtUnixMs)
{
    public static SourceMapCacheKey For(Guid artifactId, DateTimeOffset uploadedAtUtc) =>
        new(artifactId, uploadedAtUtc.ToUnixTimeMilliseconds());
}

/// <summary>
/// A source map parsed and validated outside the cache (the upload gate), so it can be handed to
/// <see cref="SourceMapCache.Put"/> once it is stored rather than parsed again by the first view (TOBS-231).
/// </summary>
public sealed class ParsedSourceMap
{
    internal ParsedSourceMap(SourceMap map) => Map = map;

    internal SourceMap Map { get; }

    /// <summary>The parse's own estimate of the memory it holds, what the cache charges for it.</summary>
    public long ApproximateBytes => Map.ApproximateBytes;
}

/// <summary>What one load of an artifact produced: null for an artifact that is gone, otherwise the revision actually
/// read and its parse, or a null map when that content does not decode.</summary>
internal sealed record SourceMapLoad(SourceMapCacheKey Key, SourceMap? Map);

/// <summary>
/// A bounded, least-recently-used cache of parsed source maps, so viewing an Issue does not reload and re-decode its
/// maps every time (TOBS-80). Bounded by approximate size, not entry count: one map can be a few kilobytes or tens
/// of megabytes, so a count bound says nothing about memory. Each entry is charged the parsed map's
/// <see cref="SourceMap.ApproximateBytes"/>; adding past <see cref="CapacityBytes"/> evicts the least recently used
/// entries first, and a map larger than the whole budget is not cached at all. A capacity of zero turns it off.
/// <para>
/// Loads are shared (TOBS-231): concurrent lookups of the same uncached revision wait on one load and one parse
/// instead of each doing their own, whether or not the result fits the budget. The shared load runs on no caller's
/// cancellation token, so a caller that gives up stops waiting without failing the load for the others; a load that
/// fails is not remembered, so the next lookup tries again. A map parsed elsewhere (the upload) is added with
/// <see cref="Put"/>, and <see cref="Invalidate"/> drops an artifact that was deleted.
/// </para>
/// Thread-safe; one instance is shared by the process.
/// </summary>
public sealed class SourceMapCache
{
    /// <summary>The default budget, 128 MiB of parsed maps.</summary>
    public const long DefaultCapacityBytes = 128L * 1024 * 1024;

    private readonly Lock _gate = new();
    private readonly Dictionary<SourceMapCacheKey, LinkedListNode<Entry>> _entries = [];
    private readonly Dictionary<Guid, SourceMapCacheKey> _byArtifact = [];
    private readonly LinkedList<Entry> _recency = new();
    private readonly Dictionary<SourceMapCacheKey, Task<SourceMapLoad?>> _loading = [];
    private long _hits;
    private long _misses;
    private long _loads;

    private sealed record Entry(SourceMapCacheKey Key, SourceMap Map, long Bytes);

    public SourceMapCache(long capacityBytes = DefaultCapacityBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacityBytes);
        CapacityBytes = capacityBytes;
    }

    /// <summary>The approximate parsed size the cache may hold.</summary>
    public long CapacityBytes { get; }

    /// <summary>The approximate parsed size it holds now.</summary>
    public long SizeBytes
    {
        get
        {
            lock (_gate)
                return _sizeBytes;
        }
    }

    private long _sizeBytes;

    public int Count
    {
        get
        {
            lock (_gate)
                return _entries.Count;
        }
    }

    /// <summary>Lookups answered from the cache.</summary>
    public long Hits => Interlocked.Read(ref _hits);

    /// <summary>Lookups that found no parse held and waited for a load, their own or one already in flight.</summary>
    public long Misses => Interlocked.Read(ref _misses);

    /// <summary>Loads actually started: each is one read of the stored map and one parse. Lookups that joined a load
    /// already in flight are misses but not loads.</summary>
    public long Loads => Interlocked.Read(ref _loads);

    /// <summary>Loads in flight now (for tests and diagnostics).</summary>
    public int LoadsInFlight
    {
        get
        {
            lock (_gate)
                return _loading.Count;
        }
    }

    /// <summary>True when a parse for <paramref name="key"/> is held (for tests and diagnostics).</summary>
    public bool Contains(SourceMapCacheKey key)
    {
        lock (_gate)
            return _entries.ContainsKey(key);
    }

    /// <summary>
    /// Holds a map that was parsed elsewhere, under the revision it was stored as. Call it only once the artifact is
    /// committed, so a failed save never leaves a parse behind. It replaces an older revision of the same artifact,
    /// stops an older revision's load in flight from caching what it reads, and is charged and evicted like any
    /// other entry (a map larger than the budget is not held).
    /// </summary>
    public void Put(SourceMapCacheKey key, ParsedSourceMap parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        lock (_gate)
        {
            foreach (var loading in _loading.Keys.Where(k => k.ArtifactId == key.ArtifactId && k.UploadedAtUnixMs < key.UploadedAtUnixMs).ToList())
                _loading.Remove(loading);
            AddLocked(key, parsed.Map);
        }
    }

    /// <summary>
    /// Forgets an artifact (it was deleted): its parse is dropped and a load of it in flight will not cache what it
    /// reads. Callers already waiting on that load still get its answer.
    /// </summary>
    public void Invalidate(Guid artifactId)
    {
        lock (_gate)
        {
            if (_byArtifact.TryGetValue(artifactId, out var key))
                RemoveLocked(key);
            foreach (var loading in _loading.Keys.Where(k => k.ArtifactId == artifactId).ToList())
                _loading.Remove(loading);
        }
    }

    /// <summary>
    /// The parse for <paramref name="key"/>: from the cache, from a load of it already in flight, or from a new load
    /// that later lookups share. <paramref name="load"/> reads and parses the stored artifact; the revision it reports
    /// having read is what gets cached, so a replace racing the read caches the new revision under its own key.
    /// <paramref name="ct"/> only stops this caller waiting.
    /// </summary>
    internal Task<SourceMapLoad?> GetOrLoadAsync(
        SourceMapCacheKey key, Func<CancellationToken, Task<SourceMapLoad?>> load, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(load);
        TaskCompletionSource<SourceMapLoad?>? started = null;
        Task<SourceMapLoad?> shared;
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                _recency.Remove(node);
                _recency.AddFirst(node);
                Interlocked.Increment(ref _hits);
                return Task.FromResult<SourceMapLoad?>(new SourceMapLoad(key, node.Value.Map));
            }
            Interlocked.Increment(ref _misses);
            if (_loading.TryGetValue(key, out var inFlight))
                shared = inFlight;
            else
            {
                Interlocked.Increment(ref _loads);
                started = new TaskCompletionSource<SourceMapLoad?>(TaskCreationOptions.RunContinuationsAsynchronously);
                shared = started.Task;
                _loading[key] = shared;
                // A load that fails after every waiter gave up is still observed, so it is not reported as unobserved.
                _ = shared.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        if (started is not null)
            _ = Task.Run(() => RunLoadAsync(key, load, started), CancellationToken.None);
        return shared.WaitAsync(ct);
    }

    private async Task RunLoadAsync(
        SourceMapCacheKey key, Func<CancellationToken, Task<SourceMapLoad?>> load, TaskCompletionSource<SourceMapLoad?> completion)
    {
        SourceMapLoad? result;
        try
        {
            result = await load(CancellationToken.None);
        }
        catch (Exception ex)
        {
            lock (_gate)
                StopTracking(key, completion.Task);
            completion.SetException(ex);
            return;
        }
        lock (_gate)
        {
            // Only a load still registered caches its result: Put of a newer revision or Invalidate unregisters it.
            if (StopTracking(key, completion.Task) && result?.Map is { } map)
                AddLocked(result.Key, map);
        }
        completion.SetResult(result);
    }

    private bool StopTracking(SourceMapCacheKey key, Task<SourceMapLoad?> task)
    {
        if (!_loading.TryGetValue(key, out var current) || current != task)
            return false;
        _loading.Remove(key);
        return true;
    }

    private void AddLocked(SourceMapCacheKey key, SourceMap map)
    {
        var bytes = Math.Max(1, map.ApproximateBytes);
        if (_byArtifact.TryGetValue(key.ArtifactId, out var previous) && previous != key)
        {
            // An older revision read before a replace never displaces the newer one.
            if (previous.UploadedAtUnixMs > key.UploadedAtUnixMs)
                return;
            // A replaced artifact's older parse can never be asked for again: drop it now rather than wait for LRU.
            RemoveLocked(previous);
        }
        if (_entries.ContainsKey(key) || bytes > CapacityBytes)
            return;
        while (_sizeBytes + bytes > CapacityBytes && _recency.Last is { } oldest)
            RemoveLocked(oldest.Value.Key);
        var node = _recency.AddFirst(new Entry(key, map, bytes));
        _entries[key] = node;
        _byArtifact[key.ArtifactId] = key;
        _sizeBytes += bytes;
    }

    private void RemoveLocked(SourceMapCacheKey key)
    {
        if (!_entries.Remove(key, out var node))
            return;
        _recency.Remove(node);
        _sizeBytes -= node.Value.Bytes;
        if (_byArtifact.TryGetValue(key.ArtifactId, out var current) && current == key)
            _byArtifact.Remove(key.ArtifactId);
    }
}
