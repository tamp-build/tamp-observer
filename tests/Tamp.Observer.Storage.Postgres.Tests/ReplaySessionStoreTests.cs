using Tamp.Observer.Tests.Shared;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// Proves replay session metadata persists and lists over Marten (ADR 0010): chunk upserts converge on one row
/// per (project, session), and a project's sessions list most-recent-first.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReplaySessionStoreTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private Marten.IDocumentStore _store = null!;
    private MartenReplaySessionStore _sessions = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        _sessions = new MartenReplaySessionStore(_store);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task Upsert_converges_on_one_row_and_lists()
    {
        var project = Guid.NewGuid();
        var sessionId = Guid.NewGuid().ToString();

        var first = new ReplaySession
        {
            Id = Guid.NewGuid(),
            SessionId = sessionId,
            ProjectId = project,
            StartedAtUtc = DateTimeOffset.UtcNow,
            LastEventAtUtc = DateTimeOffset.UtcNow,
            ChunkCount = 1,
            EventCount = 2,
            PayloadBytes = 100,
            Attributes = new Dictionary<string, string> { ["tamp.identity.mode"] = "off" },
        };
        await _sessions.UpsertAsync(first);

        // Second chunk: same row advances, not a new one.
        var found = await _sessions.FindAsync(project, sessionId);
        Assert.NotNull(found);
        found!.ChunkCount += 1;
        found.EventCount += 3;
        found.PayloadBytes += 50;
        found.LastEventAtUtc = DateTimeOffset.UtcNow;
        await _sessions.UpsertAsync(found);

        var list = await _sessions.ListAsync(project);
        Assert.Single(list);
        Assert.Equal(sessionId, list[0].SessionId);
        Assert.Equal(5, list[0].EventCount);
        Assert.Equal(150, list[0].PayloadBytes);
        Assert.Equal(2, list[0].ChunkCount);
        Assert.Equal("off", list[0].Attributes!["tamp.identity.mode"]);
    }

    [Fact]
    public async Task Concurrent_advances_converge_on_one_session_and_lose_no_count()
    {
        // TOBS-125: chunks of one session arriving together, the first of them racing to create it.
        var project = Guid.NewGuid();
        var sessionId = Guid.NewGuid().ToString();
        const int chunks = 12;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var advances = Enumerable.Range(1, chunks).Select(n => Task.Run(async () =>
        {
            await start.Task;
            return await _sessions.AdvanceAsync(project, sessionId, current =>
            {
                var s = current ?? new ReplaySession { Id = Guid.NewGuid(), SessionId = sessionId, ProjectId = project };
                s.ChunkCount += 1;
                s.EventCount += n;
                return s;
            });
        })).ToArray();
        start.SetResult();
        await Task.WhenAll(advances);

        var stored = await _sessions.FindAsync(project, sessionId);
        Assert.NotNull(stored);
        Assert.Equal(chunks, stored!.ChunkCount);
        Assert.Equal(Enumerable.Range(1, chunks).Sum(), stored.EventCount);
        Assert.Single(await _sessions.ListAsync(project));
    }

    [Fact]
    public async Task An_advance_that_keeps_failing_for_another_reason_is_not_retried()
    {
        var calls = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sessions.AdvanceAsync(Guid.NewGuid(), Guid.NewGuid().ToString(), _ =>
        {
            calls += 1;
            throw new InvalidOperationException("not a race");
        }));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task The_list_keeps_only_the_sessions_stamped_with_the_filters_labels()
    {
        // TOBS-141: the filter bar's environment and version, as the labels the capture stamped.
        var project = Guid.NewGuid();
        var t = DateTimeOffset.UtcNow;
        async Task Save(string id, Dictionary<string, string> attrs, int minutes) => await _sessions.UpsertAsync(new ReplaySession
        {
            Id = Guid.NewGuid(), SessionId = id, ProjectId = project, StartedAtUtc = t, LastEventAtUtc = t.AddMinutes(minutes),
            Attributes = attrs,
        });
        await Save("staging-5", new() { ["deployment.environment"] = "staging", ["service.version"] = "5.0.1" }, 3);
        await Save("staging-4", new() { ["deployment.environment"] = "staging", ["service.version"] = "4.9.0" }, 2);
        await Save("prod-5", new() { ["deployment.environment"] = "prod", ["service.version"] = "5.0.1" }, 1);
        await Save("unlabelled", [], 0);

        async Task<string> Ids(ReplaySessionFilter? f) => string.Join(",", (await _sessions.ListAsync(project, 50, f)).Select(r => r.SessionId));
        Assert.Equal("staging-5,staging-4,prod-5,unlabelled", await Ids(null));
        Assert.Equal("staging-5,staging-4", await Ids(new ReplaySessionFilter("staging")));
        Assert.Equal("staging-5,prod-5", await Ids(new ReplaySessionFilter(Version: "5.0.1")));
        Assert.Equal("staging-5", await Ids(new ReplaySessionFilter("staging", "5.0.1")));
        Assert.Equal("", await Ids(new ReplaySessionFilter("Staging")));  // labels match exactly, as stamped
        Assert.Equal("", await Ids(new ReplaySessionFilter("qa")));
    }

    [Fact]
    public async Task A_version_matches_the_sessions_of_its_own_service_not_every_service_sharing_its_string()
    {
        // TOBS-161: two Services can both ship "5.0.1"; the filter's Version is one of them.
        var project = Guid.NewGuid();
        var t = DateTimeOffset.UtcNow;
        async Task Save(string id, Dictionary<string, string> attrs, int minutes) => await _sessions.UpsertAsync(new ReplaySession
        {
            Id = Guid.NewGuid(), SessionId = id, ProjectId = project, StartedAtUtc = t, LastEventAtUtc = t.AddMinutes(minutes),
            Attributes = attrs,
        });
        await Save("web-5", new() { ["service.version"] = "5.0.1", ["service.name"] = "web" }, 3);
        await Save("admin-5", new() { ["service.version"] = "5.0.1", ["service.name"] = "admin" }, 2);
        await Save("unstated-5", new() { ["service.version"] = "5.0.1" }, 1);
        await Save("web-4", new() { ["service.version"] = "4.0.0", ["service.name"] = "web" }, 0);

        async Task<string> Ids(ReplaySessionFilter f) => string.Join(",", (await _sessions.ListAsync(project, 50, f)).Select(r => r.SessionId));
        // Only web has a "5.0.1": a session that did not state its Service can only be web's.
        Assert.Equal("web-5,unstated-5", await Ids(new ReplaySessionFilter(Version: "5.0.1", Service: "web")));
        // Another Service shares the string: a session that did not say which is not counted as web's.
        Assert.Equal("web-5", await Ids(new ReplaySessionFilter(Version: "5.0.1", Service: "web", UnstampedServiceMatches: false)));
        Assert.Equal("admin-5", await Ids(new ReplaySessionFilter(Version: "5.0.1", Service: "admin", UnstampedServiceMatches: false)));
        Assert.Equal("", await Ids(new ReplaySessionFilter(Version: "4.0.0", Service: "admin")));

        // The store and the rule every store applies agree.
        foreach (var f in new[] { new ReplaySessionFilter(Version: "5.0.1", Service: "web"),
                     new ReplaySessionFilter(Version: "5.0.1", Service: "web", UnstampedServiceMatches: false) })
        {
            var all = await _sessions.ListAsync(project, 50);
            Assert.Equal(string.Join(",", all.Where(r => f.Matches(r.Attributes)).Select(r => r.SessionId)), await Ids(f));
        }
    }
}
