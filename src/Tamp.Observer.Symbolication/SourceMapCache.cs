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
/// A bounded, least-recently-used cache of parsed source maps, so viewing an Issue does not reload and re-decode its
/// maps every time (TOBS-80). Bounded by approximate size, not entry count: one map can be a few kilobytes or tens
/// of megabytes, so a count bound says nothing about memory. Each entry is charged the parsed map's
/// <see cref="SourceMap.ApproximateBytes"/>; adding past <see cref="CapacityBytes"/> evicts the least recently used
/// entries first, and a map larger than the whole budget is not cached at all. A capacity of zero turns it off.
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
    private long _hits;
    private long _misses;

    private sealed record Entry(SourceMapCacheKey Key, SourceMap Map, long Bytes);

    public SourceMapCache(long capacityBytes = DefaultCapacityBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacityBytes);
        CapacityBytes = capacityBytes;
    }

    /// <summary>The approximate parsed size the cache may hold.</summary>
    public long CapacityBytes { get; }

    /// <summary>The approximate parsed size it holds now.</summary>
    public long SizeBytes { get; private set; }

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

    /// <summary>Lookups that had to load and parse the map.</summary>
    public long Misses => Interlocked.Read(ref _misses);

    internal bool TryGet(SourceMapCacheKey key, out SourceMap map)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                _recency.Remove(node);
                _recency.AddFirst(node);
                map = node.Value.Map;
                Interlocked.Increment(ref _hits);
                return true;
            }
            Interlocked.Increment(ref _misses);
            map = null!;
            return false;
        }
    }

    internal void Add(SourceMapCacheKey key, SourceMap map)
    {
        var bytes = Math.Max(1, map.ApproximateBytes);
        lock (_gate)
        {
            // A replaced artifact's older parse can never be asked for again: drop it now rather than wait for LRU.
            if (_byArtifact.TryGetValue(key.ArtifactId, out var previous) && previous != key)
                Remove(previous);
            if (_entries.ContainsKey(key) || bytes > CapacityBytes)
                return;
            while (SizeBytes + bytes > CapacityBytes && _recency.Last is { } oldest)
                Remove(oldest.Value.Key);
            var node = _recency.AddFirst(new Entry(key, map, bytes));
            _entries[key] = node;
            _byArtifact[key.ArtifactId] = key;
            SizeBytes += bytes;
        }
    }

    /// <summary>True when a parse for <paramref name="key"/> is held (for tests and diagnostics).</summary>
    public bool Contains(SourceMapCacheKey key)
    {
        lock (_gate)
            return _entries.ContainsKey(key);
    }

    private void Remove(SourceMapCacheKey key)
    {
        if (!_entries.Remove(key, out var node))
            return;
        _recency.Remove(node);
        SizeBytes -= node.Value.Bytes;
        if (_byArtifact.TryGetValue(key.ArtifactId, out var current) && current == key)
            _byArtifact.Remove(key.ArtifactId);
    }
}
