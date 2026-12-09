namespace Tamp.Observer.Symbolication;

/// <summary>
/// A bounded in-memory cache of parsed source maps (TOBS-80). Each entry is keyed by the artifact id plus the
/// artifact's upload time, so replacing an artifact (same id, new upload time) never serves the old parse, and
/// the replaced entry is dropped as soon as the new one is stored. The bound is a byte budget over the maps'
/// stored (JSON) sizes; a parsed map costs a small multiple of that, so size the budget accordingly. Least
/// recently used entries are evicted first; a map larger than the whole budget is never cached. A budget of
/// zero disables caching. Thread-safe.
/// </summary>
public sealed class ParsedMapCache
{
    /// <summary>The default budget: 64 MiB of stored map JSON.</summary>
    public const long DefaultMaxBytes = 64L * 1024 * 1024;

    private readonly object _gate = new();
    private readonly Dictionary<Guid, Entry> _byId = [];
    private readonly LinkedList<Guid> _lru = new();
    private long _bytes;

    public ParsedMapCache(long maxBytes = DefaultMaxBytes) =>
        MaxBytes = maxBytes < 0 ? 0 : maxBytes;

    /// <summary>The byte budget; zero means caching is off.</summary>
    public long MaxBytes { get; }

    /// <summary>The number of maps currently cached.</summary>
    public int Count
    {
        get { lock (_gate) return _byId.Count; }
    }

    /// <summary>The summed stored size of the cached maps.</summary>
    public long Bytes
    {
        get { lock (_gate) return _bytes; }
    }

    internal bool TryGet(Guid artifactId, DateTimeOffset uploadedAtUtc, out SourceMap map)
    {
        lock (_gate)
        {
            if (_byId.TryGetValue(artifactId, out var e) && e.UploadedAtUtc == uploadedAtUtc)
            {
                _lru.Remove(e.Node);
                _lru.AddFirst(e.Node);
                map = e.Map;
                return true;
            }
        }
        map = null!;
        return false;
    }

    internal void Put(Guid artifactId, DateTimeOffset uploadedAtUtc, long bytes, SourceMap map)
    {
        if (MaxBytes == 0 || bytes > MaxBytes || artifactId == Guid.Empty)
            return;
        lock (_gate)
        {
            Remove(artifactId);
            var node = _lru.AddFirst(artifactId);
            _byId[artifactId] = new Entry(uploadedAtUtc, bytes, map, node);
            _bytes += bytes;
            while (_bytes > MaxBytes && _lru.Last is { } oldest)
                Remove(oldest.Value);
        }
    }

    private void Remove(Guid artifactId)
    {
        if (!_byId.Remove(artifactId, out var e))
            return;
        _lru.Remove(e.Node);
        _bytes -= e.Bytes;
    }

    private sealed record Entry(DateTimeOffset UploadedAtUtc, long Bytes, SourceMap Map, LinkedListNode<Guid> Node);
}
