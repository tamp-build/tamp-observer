using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// Per-event entity resolution (ADR 0004 provision-then-admit; ADR 0007 discovery under a trusted
/// Project). Reads existing entities through a query session and assigns ids to newly discovered ones,
/// collecting them so the evaluator can hand a resolved batch to the write sink (ADR 0006). An in-event
/// cache dedupes repeated resolution across resources in the same event.
/// <para>
/// Project is the trust root and is never provisioned here: an unknown key resolves to null and the caller quarantines.
/// Across events, resolution goes through <paramref name="cache"/>, the evaluator's cross-item cache (ADR 0004 section 3,
/// ADR 0008 section 4, TOBS-236): an entity found in the store is cached at once, and one created here only once the
/// batch carrying it has committed (<see cref="Committed"/>), so the cache never holds an id the store does not. Two
/// evaluators creating the same entity at once are settled by the natural-key unique indexes: the loser's batch is
/// refused as a whole (<see cref="Tamp.Observer.Storage.Abstractions.EntityProvisionConflictException"/>), and the
/// caller re-projects with a new resolver, which finds the winner's id. Never two ids for one entity. Staleness is
/// bounded by the cache's time to live, not invalidated: nothing in the system changes or deletes a resolved identity,
/// and the one that can change, a Project, changes only out of band, in the database (see
/// <see cref="EntityResolutionCache"/>).
/// </para>
/// <para>
/// A new version's sequence comes from <paramref name="sequences"/>, the per-Service counter (TOBS-136), and is recorded
/// in <paramref name="reservedSequences"/>, which the caller keeps across re-projections of one event so a retry does not
/// take a second number for the same version. Single-threaded: one resolver per attempt at one event.
/// </para>
/// </summary>
public sealed class BatchResolver(
    IQuerySession read,
    VersionSequenceAllocator sequences,
    IDictionary<(Guid Service, string Version), long> reservedSequences,
    EntityResolutionCache cache)
{
    private readonly List<Service> _newServices = [];
    private readonly List<DeploymentEnvironment> _newEnvironments = [];
    private readonly List<ServiceVersion> _newVersions = [];

    private readonly Dictionary<(Guid Project, string Name), Service> _serviceCache = [];
    private readonly Dictionary<(Guid Project, string Name), DeploymentEnvironment> _environmentCache = [];
    private readonly Dictionary<(Guid Service, string Version), ServiceVersion> _versionCache = [];

    public IReadOnlyList<Service> NewServices => _newServices;
    public IReadOnlyList<DeploymentEnvironment> NewEnvironments => _newEnvironments;
    public IReadOnlyList<ServiceVersion> NewVersions => _newVersions;

    /// <summary>Find the trust-root Project by key. Null means unknown (never auto-created).</summary>
    public async Task<Project?> FindProjectByKeyAsync(string projectKey, CancellationToken ct)
    {
        if (cache.TryGetProject(projectKey, out var cached))
            return cached;
        var project = await read.Query<Project>().SingleOrDefaultAsync(p => p.Key == projectKey, ct);
        // Not found is not cached: a Project created for this key is admitted from its next item on.
        if (project is not null)
            cache.Add(project);
        return project;
    }

    /// <summary>The batch carrying <see cref="NewServices"/>, <see cref="NewEnvironments"/> and
    /// <see cref="NewVersions"/> committed: they are in the store now, so the cross-item cache may hold them.</summary>
    public void Committed()
    {
        foreach (var service in _newServices)
            cache.Add(service);
        foreach (var environment in _newEnvironments)
            cache.Add(environment);
        foreach (var version in _newVersions)
            cache.Add(version);
    }

    public async Task<Service> ResolveServiceAsync(Guid projectId, string serviceName, string? ns, DateTimeOffset firstSeen, CancellationToken ct)
    {
        var key = (projectId, serviceName);
        if (_serviceCache.TryGetValue(key, out var cached))
            return cached;
        if (cache.TryGetService(projectId, serviceName, out cached))
        {
            _serviceCache[key] = cached;
            return cached;
        }

        var existing = await read.Query<Service>()
            .SingleOrDefaultAsync(s => s.ProjectId == projectId && s.ServiceName == serviceName, ct);
        if (existing is not null)
        {
            _serviceCache[key] = existing;
            cache.Add(existing);
            return existing;
        }

        var created = new Service
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ServiceName = serviceName,
            Namespace = ns,
            FirstSeenAtUtc = firstSeen,
        };
        _serviceCache[key] = created;
        _newServices.Add(created);
        return created;
    }

    public async Task<DeploymentEnvironment> ResolveEnvironmentAsync(Guid projectId, string name, DateTimeOffset firstSeen, CancellationToken ct)
    {
        var key = (projectId, name);
        if (_environmentCache.TryGetValue(key, out var cached))
            return cached;
        if (cache.TryGetEnvironment(projectId, name, out cached))
        {
            _environmentCache[key] = cached;
            return cached;
        }

        var existing = await read.Query<DeploymentEnvironment>()
            .SingleOrDefaultAsync(e => e.ProjectId == projectId && e.Name == name, ct);
        if (existing is not null)
        {
            _environmentCache[key] = existing;
            cache.Add(existing);
            return existing;
        }

        var created = new DeploymentEnvironment
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            Name = name,
            FirstSeenAtUtc = firstSeen,
        };
        _environmentCache[key] = created;
        _newEnvironments.Add(created);
        return created;
    }

    public async Task<ServiceVersion> ResolveVersionAsync(Guid projectId, Guid serviceId, string? versionString, DateTimeOffset firstSeen, CancellationToken ct)
    {
        // A blank service.version names no version, exactly like a missing one (TOBS-156).
        var isSynthetic = Synthetic.IsUnversioned(versionString);
        var effective = Synthetic.VersionOrUnversioned(versionString);

        var key = (serviceId, effective);
        if (_versionCache.TryGetValue(key, out var cached))
            return cached;
        if (cache.TryGetVersion(serviceId, effective, out cached))
        {
            _versionCache[key] = cached;
            return cached;
        }

        var existing = await read.Query<ServiceVersion>()
            .SingleOrDefaultAsync(v => v.ServiceId == serviceId && v.VersionString == effective, ct);
        if (existing is not null)
        {
            _versionCache[key] = existing;
            cache.Add(existing);
            return existing;
        }

        // Next per-service sequence (ADR 0008), from the Service's counter (TOBS-136): one atomic statement, so writers
        // first-seeing different versions of a Service at once still get distinct, ordered numbers. A number this event
        // already took for the version, on an attempt that was then refused and re-projected, is used again.
        if (!reservedSequences.TryGetValue(key, out var sequence))
        {
            sequence = await sequences.NextAsync(serviceId, ct);
            reservedSequences[key] = sequence;
        }

        var created = new ServiceVersion
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            ServiceId = serviceId,
            VersionString = effective,
            Sequence = sequence,
            IsSynthetic = isSynthetic,
            FirstSeenAtUtc = firstSeen,
        };
        _versionCache[key] = created;
        _newVersions.Add(created);
        return created;
    }
}
