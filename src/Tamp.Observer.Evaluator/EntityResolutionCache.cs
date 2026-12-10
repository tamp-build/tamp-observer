using Tamp.Observer.Domain;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// How the evaluator's cross-item resolution cache (<see cref="EntityResolutionCache"/>, TOBS-236) is bounded.
/// <paramref name="TimeToLive"/> is the longest an entry is used after it was read from, or written to, the store: the
/// bound on how stale a cached identity can be. <paramref name="MaxEntries"/> caps the entries across all four kinds;
/// past it the least recently used goes. A cap of 0 or a zero time to live turns the cache off, so every item looks its
/// entities up again, as before the cache existed.
/// </summary>
public sealed record ResolutionCacheOptions(TimeSpan TimeToLive, int MaxEntries)
{
    /// <summary>A minute, and 10,000 entries. A minute bounds how long an out-of-band change to a Project (a row deleted
    /// or its key edited in the database, the only ways one changes) goes unseen, while costing one lookup per identity
    /// per minute. 10,000 entries is a few MB, and more distinct Versions than a site deploys in the time to live.</summary>
    public static ResolutionCacheOptions Default { get; } = new(TimeSpan.FromMinutes(1), 10_000);

    /// <summary>No cross-item caching: every item resolves from the store.</summary>
    public static ResolutionCacheOptions Disabled { get; } = new(TimeSpan.Zero, 0);

    /// <summary>True when entries are kept at all.</summary>
    public bool Enabled => MaxEntries > 0 && TimeToLive > TimeSpan.Zero;
}

/// <summary>
/// The cross-item entity resolution cache ADR 0004 section 3 and ADR 0008 section 4 promise (TOBS-236): the Project,
/// Service, Environment and Version each natural key resolved to, kept across raw items so draining many items that
/// share their identities does not ask Postgres for them every time.
/// <para>
/// It holds only identities the store holds: one read from it, or one this evaluator created and whose batch then
/// committed. An entity created for a batch that did not commit is never cached, so a batch that lost a race to create
/// the same entity (another evaluator committed first; the natural-key unique index refused this one) re-resolves from
/// the store and finds the winner's id. Natural keys of Services, Environments and Versions are unique in the store and
/// nothing changes or deletes those entities, so an entry can only be stale through its Project, which an operator can
/// delete, or re-key, in the database. The time to live bounds that. Not found is never cached: a Project created for a
/// key that was being quarantined is admitted from its very next item.
/// </para>
/// <para>Thread-safe; bounded by <see cref="ResolutionCacheOptions.MaxEntries"/>, least recently used out first, and
/// an expired entry is dropped when next looked at.</para>
/// </summary>
public sealed class EntityResolutionCache
{
    private enum Kind : byte
    {
        Project,
        Service,
        Environment,
        Version,
    }

    // Scope is the owning id (Project for a Service or Environment, Service for a Version); Empty for a Project.
    private readonly record struct Key(Kind Kind, Guid Scope, string Name);

    private sealed record Entry(Key Key, object Value, DateTimeOffset ExpiresAt);

    private readonly ResolutionCacheOptions _options;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<Key, LinkedListNode<Entry>> _map = [];
    // Most recently used first.
    private readonly LinkedList<Entry> _recency = new();

    public EntityResolutionCache(ResolutionCacheOptions? options = null, TimeProvider? time = null)
    {
        _options = options ?? ResolutionCacheOptions.Default;
        ArgumentOutOfRangeException.ThrowIfNegative(_options.MaxEntries);
        _time = time ?? TimeProvider.System;
    }

    public ResolutionCacheOptions Options => _options;

    /// <summary>Entries held now, expired ones not yet dropped included.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
                return _map.Count;
        }
    }

    /// <summary>Lookups answered from the cache.</summary>
    public long Hits { get; private set; }

    /// <summary>Lookups the caller had to take to the store: not held, or expired.</summary>
    public long Misses { get; private set; }

    /// <summary>Entries dropped to stay within the cap.</summary>
    public long Evictions { get; private set; }

    public bool TryGetProject(string key, out Project project) =>
        TryGet(new Key(Kind.Project, Guid.Empty, key), out project);

    public bool TryGetService(Guid projectId, string serviceName, out Service service) =>
        TryGet(new Key(Kind.Service, projectId, serviceName), out service);

    public bool TryGetEnvironment(Guid projectId, string name, out DeploymentEnvironment environment) =>
        TryGet(new Key(Kind.Environment, projectId, name), out environment);

    public bool TryGetVersion(Guid serviceId, string versionString, out ServiceVersion version) =>
        TryGet(new Key(Kind.Version, serviceId, versionString), out version);

    /// <summary>Hold a Project the store returned.</summary>
    public void Add(Project project)
    {
        ArgumentNullException.ThrowIfNull(project);
        Set(new Key(Kind.Project, Guid.Empty, project.Key), project);
    }

    /// <summary>Hold a Service the store returned, or one whose creating batch committed.</summary>
    public void Add(Service service)
    {
        ArgumentNullException.ThrowIfNull(service);
        Set(new Key(Kind.Service, service.ProjectId, service.ServiceName), service);
    }

    /// <summary>Hold an Environment the store returned, or one whose creating batch committed.</summary>
    public void Add(DeploymentEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        Set(new Key(Kind.Environment, environment.ProjectId, environment.Name), environment);
    }

    /// <summary>Hold a Version the store returned, or one whose creating batch committed.</summary>
    public void Add(ServiceVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        Set(new Key(Kind.Version, version.ServiceId, version.VersionString), version);
    }

    /// <summary>Drop every entry.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _recency.Clear();
        }
    }

    private bool TryGet<T>(Key key, out T value)
        where T : class
    {
        value = null!;
        if (!_options.Enabled)
            return false;
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                if (node.Value.ExpiresAt > _time.GetUtcNow())
                {
                    _recency.Remove(node);
                    _recency.AddFirst(node);
                    Hits++;
                    value = (T)node.Value.Value;
                    return true;
                }

                _map.Remove(key);
                _recency.Remove(node);
            }

            Misses++;
            return false;
        }
    }

    private void Set(Key key, object value)
    {
        if (!_options.Enabled)
            return;
        lock (_gate)
        {
            if (_map.Remove(key, out var existing))
                _recency.Remove(existing);

            // The time to live runs from when the value was last confirmed by the store, never from when it was last
            // used: a hot entry is re-read once per time to live, which is what bounds its staleness.
            var node = _recency.AddFirst(new Entry(key, value, _time.GetUtcNow() + _options.TimeToLive));
            _map[key] = node;

            while (_map.Count > _options.MaxEntries && _recency.Last is { } oldest)
            {
                _recency.RemoveLast();
                _map.Remove(oldest.Value.Key);
                Evictions++;
            }
        }
    }
}
