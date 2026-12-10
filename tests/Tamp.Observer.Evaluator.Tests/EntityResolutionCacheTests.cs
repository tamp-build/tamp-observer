using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>TOBS-236: the evaluator's cross-item resolution cache answers what it holds, misses what it does not, keeps
/// within its cap by dropping the least recently used entry, and stops answering for an entry past its time to
/// live.</summary>
public sealed class EntityResolutionCacheTests
{
    private static readonly Guid ProjectId = Guid.NewGuid();
    private static readonly Guid ServiceId = Guid.NewGuid();

    [Fact]
    public void A_held_entity_is_a_hit_and_one_never_added_is_a_miss()
    {
        var cache = new EntityResolutionCache();
        var project = new Project { Id = ProjectId, Key = "acme", Name = "acme" };
        var service = new Service { Id = ServiceId, ProjectId = ProjectId, ServiceName = "api" };
        var environment = new DeploymentEnvironment { Id = Guid.NewGuid(), ProjectId = ProjectId, Name = "prod" };
        var version = Version("v9", 2);
        cache.Add(project);
        cache.Add(service);
        cache.Add(environment);
        cache.Add(version);

        Assert.True(cache.TryGetProject("acme", out var p));
        Assert.Same(project, p);
        Assert.True(cache.TryGetService(ProjectId, "api", out var s));
        Assert.Same(service, s);
        Assert.True(cache.TryGetEnvironment(ProjectId, "prod", out var e));
        Assert.Same(environment, e);
        Assert.True(cache.TryGetVersion(ServiceId, "v9", out var v));
        Assert.Same(version, v);
        Assert.Equal(4, cache.Hits);
        Assert.Equal(0, cache.Misses);

        // Every part of the natural key counts: another project, service, case or kind is a different entity.
        Assert.False(cache.TryGetProject("ACME", out _));
        Assert.False(cache.TryGetService(Guid.NewGuid(), "api", out _));
        Assert.False(cache.TryGetEnvironment(ProjectId, "api", out _));
        Assert.False(cache.TryGetVersion(ServiceId, "v10", out _));
        Assert.Equal(4, cache.Misses);
    }

    [Fact]
    public void Past_the_cap_the_least_recently_used_entry_goes()
    {
        var cache = new EntityResolutionCache(new ResolutionCacheOptions(TimeSpan.FromMinutes(1), MaxEntries: 3));
        cache.Add(Version("v1", 1));
        cache.Add(Version("v2", 2));
        cache.Add(Version("v3", 3));
        // Using v1 makes v2 the least recently used.
        Assert.True(cache.TryGetVersion(ServiceId, "v1", out _));

        cache.Add(Version("v4", 4));

        Assert.Equal(3, cache.Count);
        Assert.Equal(1, cache.Evictions);
        Assert.False(cache.TryGetVersion(ServiceId, "v2", out _));
        Assert.True(cache.TryGetVersion(ServiceId, "v1", out _));
        Assert.True(cache.TryGetVersion(ServiceId, "v3", out _));
        Assert.True(cache.TryGetVersion(ServiceId, "v4", out _));
    }

    [Fact]
    public void Adding_an_entity_again_replaces_it_without_growing_the_cache()
    {
        var cache = new EntityResolutionCache(new ResolutionCacheOptions(TimeSpan.FromMinutes(1), MaxEntries: 2));
        cache.Add(Version("v1", 1));
        var renumbered = Version("v1", 5);
        cache.Add(renumbered);

        Assert.Equal(1, cache.Count);
        Assert.Equal(0, cache.Evictions);
        Assert.True(cache.TryGetVersion(ServiceId, "v1", out var v));
        Assert.Same(renumbered, v);
    }

    [Fact]
    public void An_entry_past_its_time_to_live_is_a_miss_and_is_dropped_however_often_it_was_used()
    {
        var clock = new ManualClock();
        var cache = new EntityResolutionCache(new ResolutionCacheOptions(TimeSpan.FromSeconds(60), 100), clock);
        cache.Add(new Project { Id = ProjectId, Key = "acme", Name = "acme" });

        // Use does not extend it: the time to live runs from when the store last confirmed the entry.
        for (var i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(11));
            Assert.True(cache.TryGetProject("acme", out _));
        }

        clock.Advance(TimeSpan.FromSeconds(5)); // 60 s after it was added
        Assert.False(cache.TryGetProject("acme", out _));
        Assert.Equal(0, cache.Count);

        // Read from the store again, it is held for another full time to live.
        cache.Add(new Project { Id = ProjectId, Key = "acme", Name = "acme" });
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.True(cache.TryGetProject("acme", out _));
    }

    [Fact]
    public void A_disabled_cache_holds_nothing()
    {
        var cache = new EntityResolutionCache(ResolutionCacheOptions.Disabled);
        cache.Add(Version("v1", 1));

        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGetVersion(ServiceId, "v1", out _));
        Assert.False(ResolutionCacheOptions.Disabled.Enabled);
        Assert.True(ResolutionCacheOptions.Default.Enabled);
    }

    [Fact]
    public void Clear_drops_every_entry()
    {
        var cache = new EntityResolutionCache();
        cache.Add(Version("v1", 1));
        cache.Add(new Project { Id = ProjectId, Key = "acme", Name = "acme" });

        cache.Clear();

        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGetProject("acme", out _));
    }

    private static ServiceVersion Version(string text, long sequence) => new()
    {
        Id = Guid.NewGuid(), ProjectId = ProjectId, ServiceId = ServiceId, VersionString = text, Sequence = sequence,
    };

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
