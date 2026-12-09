using Tamp.Observer.Tests.Shared;
using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// The per-project Issue short number (TOBS-65) against a real Postgres: assigned by the sink in the batch's own
/// transaction, unique and gapless per Project under concurrent writers, never lost or changed by the evaluator's
/// whole-document rewrite, and backfilled onto Issues written before numbering existed.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IssueShortIdTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenEventSink _sink = null!;
    private MartenIssueStore _issues = null!;

    public async Task InitializeAsync()
    {
        // A database of its own per test: the backfill and the ledger checks read every Issue stored.
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        _sink = new MartenEventSink(_store);
        _issues = new MartenIssueStore(_store);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task New_issues_are_numbered_from_one_per_project_in_first_seen_order()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var t0 = DateTimeOffset.UtcNow;
        var a1 = NewIssue(a, t0.AddSeconds(2));
        var a2 = NewIssue(a, t0);
        var b1 = NewIssue(b, t0);

        await _sink.WriteAsync(Batch(a1, a2, b1));
        var a3 = NewIssue(a, t0.AddSeconds(5));
        await _sink.WriteAsync(Batch(a3));

        // Within one batch, first seen decides; later batches continue the Project's sequence.
        Assert.Equal(2, await ShortIdOf(a1));
        Assert.Equal(1, await ShortIdOf(a2));
        Assert.Equal(3, await ShortIdOf(a3));
        Assert.Equal(1, await ShortIdOf(b1));
        // The in-memory Issue carries its number too, for whatever the evaluator does after the write.
        Assert.Equal(3, a3.ShortId);
        await AssertLedgerMatchesDocumentsAsync();
    }

    [Fact]
    public async Task Concurrent_writers_creating_issues_get_unique_gapless_numbers_per_project()
    {
        var projects = new[] { Guid.NewGuid(), Guid.NewGuid() };
        const int writers = 6;
        const int batchesPerWriter = 8;
        const int issuesPerBatch = 3;

        // Each writer is its own store and sink, as a separate evaluator replica would be. Every batch creates Issues
        // in both Projects, so writers also contend across Projects (taken in id order, so they cannot deadlock).
        // Each writer's pool is held to two connections (a batch's session, and the one-time schema check beside it),
        // so the test stays within the Docker host's connection allowance beside the suite's other classes (TOBS-158).
        var bounded = TestPostgres.WithMaxPoolSize(_conn, 2);
        var tasks = Enumerable.Range(0, writers).Select(w => Task.Run(async () =>
        {
            using var store = ObserverStore.For(bounded);
            var sink = new MartenEventSink(store);
            for (var i = 0; i < batchesPerWriter; i++)
            {
                var issues = projects.SelectMany(p => Enumerable.Range(0, issuesPerBatch).Select(_ => NewIssue(p, DateTimeOffset.UtcNow)))
                    .ToArray();
                await sink.WriteAsync(Batch(issues));
            }
        })).ToArray();
        await Task.WhenAll(tasks);

        const int perProject = writers * batchesPerWriter * issuesPerBatch;
        await using var q = _store.QuerySession();
        foreach (var project in projects)
        {
            var numbers = (await q.Query<Issue>().Where(i => i.ProjectId == project).ToListAsync())
                .Select(i => i.ShortId!.Value).Order().ToArray();
            Assert.Equal(Enumerable.Range(1, perProject).Select(n => (long)n), numbers);
        }
        await AssertLedgerMatchesDocumentsAsync();
    }

    [Fact]
    public async Task A_batch_that_fails_does_not_spend_its_number()
    {
        var project = Guid.NewGuid();
        var existing = NewIssue(project, DateTimeOffset.UtcNow);
        await _sink.WriteAsync(Batch(existing)); // ISS-1

        // A projection reads the Issue, a human changes it, and the projection's batch (which also creates an Issue)
        // is refused: nothing in it lands, its new number included.
        var (stale, version) = await ReadLikeTheProjectionAsync(existing.Id);
        Assert.True(await _issues.SetStatusAsync(project, existing.Id, IssueStatus.Ignored));
        var lost = NewIssue(project, DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<IssueWriteConflictException>(() => _sink.WriteAsync(
            new AdmittedBatch([], [], [], [], [], [stale, lost], IssueVersions: new Dictionary<Guid, Guid> { [stale.Id] = version })));

        var next = NewIssue(project, DateTimeOffset.UtcNow);
        await _sink.WriteAsync(Batch(next));

        Assert.Equal(2, await ShortIdOf(next));
        Assert.Null(await _issues.GetAsync(project, lost.Id));
        await AssertLedgerMatchesDocumentsAsync();
    }

    [Fact]
    public async Task The_evaluators_rewrite_keeps_the_number_and_a_dropped_number_comes_back_unchanged()
    {
        var project = Guid.NewGuid();
        var first = NewIssue(project, DateTimeOffset.UtcNow);
        var second = NewIssue(project, DateTimeOffset.UtcNow.AddSeconds(1));
        await _sink.WriteAsync(Batch(first, second));
        Assert.Equal(2, await ShortIdOf(second));

        // An ordinary re-projection: read, bump, write back at the version read.
        var (read, version) = await ReadLikeTheProjectionAsync(second.Id);
        read.Count += 1;
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [read], IssueVersions: new Dictionary<Guid, Guid> { [read.Id] = version }));
        Assert.Equal(2, await ShortIdOf(second));

        // Something rewrites the document without the field (an older build that does not know it): the next write
        // restores the number from the ledger rather than handing out a new one.
        await using (var s = _store.LightweightSession())
        {
            var doc = await s.LoadAsync<Issue>(second.Id);
            doc!.ShortId = null;
            s.Update(doc);
            await s.SaveChangesAsync();
        }
        var (dropped, droppedVersion) = await ReadLikeTheProjectionAsync(second.Id);
        Assert.Null(dropped.ShortId);
        dropped.Count += 1;
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [dropped], IssueVersions: new Dictionary<Guid, Guid> { [dropped.Id] = droppedVersion }));

        Assert.Equal(2, await ShortIdOf(second));
        var third = NewIssue(project, DateTimeOffset.UtcNow);
        await _sink.WriteAsync(Batch(third));
        Assert.Equal(3, await ShortIdOf(third));
        await AssertLedgerMatchesDocumentsAsync();
    }

    [Fact]
    public async Task Backfill_numbers_existing_issues_per_project_by_first_seen_then_id_and_is_idempotent()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var t0 = DateTimeOffset.UtcNow.AddDays(-3);
        // Issues as written before TOBS-65: no number. Two share a first-seen time, so the id breaks the tie.
        var tieLow = NewIssue(a, t0.AddHours(1), Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var tieHigh = NewIssue(a, t0.AddHours(1), Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var oldest = NewIssue(a, t0);
        var newest = NewIssue(a, t0.AddHours(5));
        var onlyB = NewIssue(b, t0.AddHours(2));
        await using (var s = _store.LightweightSession())
        {
            s.Insert(newest, tieHigh, onlyB, oldest, tieLow);
            await s.SaveChangesAsync();
        }

        Assert.Equal(5, await IssueShortIds.BackfillAsync(_store, _conn));

        Assert.Equal(1, await ShortIdOf(oldest));
        Assert.Equal(2, await ShortIdOf(tieLow));
        Assert.Equal(3, await ShortIdOf(tieHigh));
        Assert.Equal(4, await ShortIdOf(newest));
        Assert.Equal(1, await ShortIdOf(onlyB));

        // A second run finds nothing to do, and new Issues continue after the backfilled ones.
        Assert.Equal(0, await IssueShortIds.BackfillAsync(_store, _conn));
        var fresh = NewIssue(a, DateTimeOffset.UtcNow);
        await _sink.WriteAsync(Batch(fresh));
        Assert.Equal(5, await ShortIdOf(fresh));
        Assert.Equal(4, await ShortIdOf(newest));
        await AssertLedgerMatchesDocumentsAsync();
    }

    [Fact]
    public async Task Backfill_keeps_a_status_change_and_counts_written_while_it_runs()
    {
        var project = Guid.NewGuid();
        var issue = NewIssue(project, DateTimeOffset.UtcNow);
        await using (var s = _store.LightweightSession())
        {
            s.Insert(issue);
            await s.SaveChangesAsync();
        }

        // A projection read the Issue before the backfill numbered it; its write afterwards is refused (TOBS-73), and
        // the re-projection keeps both the number and the new count.
        var (stale, version) = await ReadLikeTheProjectionAsync(issue.Id);
        Assert.Equal(1, await IssueShortIds.BackfillAsync(_store, _conn));
        stale.Count += 1;
        await Assert.ThrowsAsync<IssueWriteConflictException>(() => _sink.WriteAsync(
            new AdmittedBatch([], [], [], [], [], [stale], IssueVersions: new Dictionary<Guid, Guid> { [stale.Id] = version })));

        var (fresh, freshVersion) = await ReadLikeTheProjectionAsync(issue.Id);
        fresh.Count += 1;
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [fresh], IssueVersions: new Dictionary<Guid, Guid> { [fresh.Id] = freshVersion }));
        Assert.True(await _issues.SetStatusAsync(project, issue.Id, IssueStatus.Resolved));

        var stored = await _issues.GetAsync(project, issue.Id);
        Assert.Equal(1, stored!.ShortId);
        Assert.Equal(2, stored.Count);
        Assert.Equal(IssueStatus.Resolved, stored.Status);
    }

    [Fact]
    public async Task Issues_resolve_by_short_id_within_their_project_only()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var a1 = NewIssue(a, DateTimeOffset.UtcNow);
        var a2 = NewIssue(a, DateTimeOffset.UtcNow.AddSeconds(1));
        var b1 = NewIssue(b, DateTimeOffset.UtcNow);
        await _sink.WriteAsync(Batch(a1, a2, b1));

        Assert.Equal(a2.Id, (await _issues.GetByShortIdAsync(a, 2))!.Id);
        Assert.Equal(b1.Id, (await _issues.GetByShortIdAsync(b, 1))!.Id);
        Assert.Null(await _issues.GetByShortIdAsync(b, 2));

        // The query filter: an id term narrows to those numbers, OR within the list, in this Project only.
        var hits = await _issues.QueryAsync(new IssueFilter(a, ShortIds: [1, 2, 9]));
        Assert.Equal(new[] { a1.Id, a2.Id }.Order(), hits.Select(i => i.Id).Order());
        Assert.Empty(await _issues.QueryAsync(new IssueFilter(b, ShortIds: [2])));
        Assert.Empty(await _issues.QueryAsync(new IssueFilter(a, ShortIds: [])));
    }

    [Fact]
    public async Task A_duplicate_number_in_a_project_is_refused_by_the_database()
    {
        var project = Guid.NewGuid();
        var first = NewIssue(project, DateTimeOffset.UtcNow);
        await _sink.WriteAsync(Batch(first));

        // The counter and ledger never produce a duplicate; the unique index makes one fail loudly if anything did.
        var forged = NewIssue(project, DateTimeOffset.UtcNow);
        forged.ShortId = first.ShortId;
        await using var s = _store.LightweightSession();
        s.Insert(forged);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => s.SaveChangesAsync());
        Assert.Contains(Chain(ex), e => e is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pe
            && pe.ConstraintName == "uq_issue_short_id");
    }

    private static IEnumerable<Exception> Chain(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            yield return ex;
    }

    private static AdmittedBatch Batch(params Issue[] issues) => new([], [], [], [], [], issues);

    private static Issue NewIssue(Guid projectId, DateTimeOffset firstSeen, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        ProjectId = projectId,
        ServiceId = Guid.NewGuid(),
        Fingerprint = Guid.NewGuid().ToString("N"),
        Title = "boom",
        Count = 1,
        FirstSeenAtUtc = firstSeen,
        LastSeenAtUtc = firstSeen,
        FirstSeenVersionSequence = 1,
        LastSeenVersionSequence = 1,
    };

    private async Task<long?> ShortIdOf(Issue issue)
    {
        await using var q = _store.QuerySession();
        return (await q.LoadAsync<Issue>(issue.Id))!.ShortId;
    }

    // Read an Issue the way the evaluator's projection does: through a lightweight session, recording its version.
    private async Task<(Issue Issue, Guid Version)> ReadLikeTheProjectionAsync(Guid id)
    {
        await using var s = _store.LightweightSession();
        var issue = await s.LoadAsync<Issue>(id);
        return (issue!, s.VersionFor(issue!)!.Value);
    }

    // Every numbered Issue document agrees with the ledger, and the ledger holds nothing else.
    private async Task AssertLedgerMatchesDocumentsAsync()
    {
        await using var q = _store.QuerySession();
        var docs = (await q.Query<Issue>().Where(i => i.ShortId != null).ToListAsync())
            .ToDictionary(i => i.Id, i => (i.ProjectId, i.ShortId!.Value));

        var ledger = new Dictionary<Guid, (Guid, long)>();
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            $"SELECT issue_id, project_id, short_id FROM {ObserverStoreConfiguration.SchemaName}.{IssueShortIds.LedgerTable}", conn);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            ledger[r.GetGuid(0)] = (r.GetGuid(1), r.GetInt64(2));

        Assert.Equal(ledger.OrderBy(kv => kv.Key), docs.OrderBy(kv => kv.Key));
    }
}
