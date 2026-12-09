using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// Proves the two writers of an Issue cannot overwrite each other (TOBS-73): the sink writes an Issue only at the
/// version the projection read it at and otherwise refuses the whole batch, and a human status change retries on
/// top of whatever the projection wrote in between.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IssueStatusConcurrencyTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenEventSink _sink = null!;
    private MartenIssueStore _issues = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync(); // a refused batch is checked by counting every stored span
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
    public async Task The_sink_refuses_an_issue_changed_since_it_was_read_and_writes_nothing()
    {
        var seeded = await SeedIssueAsync();
        var (stale, version) = await ReadLikeTheProjectionAsync(seeded.Id);

        // A human resolves the Issue after the projection read it.
        Assert.True(await _issues.SetStatusAsync(seeded.ProjectId, seeded.Id, IssueStatus.Resolved));

        stale.Count += 1;
        var span = new IngestedSpan
        {
            ProjectId = seeded.ProjectId, ServiceId = seeded.ServiceId, TraceId = "t", SpanId = "s", Name = "op",
            ReceiptId = "r", ReceivedAt = DateTimeOffset.UtcNow,
        };
        var batch = new AdmittedBatch([], [], [], [span], [], [stale], IssueVersions: new Dictionary<Guid, Guid> { [stale.Id] = version });

        var ex = await Assert.ThrowsAsync<IssueWriteConflictException>(() => _sink.WriteAsync(batch));
        Assert.True(MartenWriteConflicts.IsWriteConflict(ex.InnerException!));

        await using var q = _store.QuerySession();
        var stored = await q.LoadAsync<Issue>(seeded.Id);
        Assert.Equal(IssueStatus.Resolved, stored!.Status);
        Assert.Equal(1, stored.Count);
        Assert.Empty(await q.Query<IngestedSpan>().ToListAsync());
    }

    [Fact]
    public async Task The_sink_writes_an_issue_still_at_the_version_it_was_read_at_and_new_issues_unconditionally()
    {
        var seeded = await SeedIssueAsync();
        var (read, version) = await ReadLikeTheProjectionAsync(seeded.Id);
        read.Count += 4;
        var fresh = NewIssue(seeded.ProjectId);

        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [read, fresh],
            IssueVersions: new Dictionary<Guid, Guid> { [read.Id] = version }));

        await using (var q = _store.QuerySession())
        {
            Assert.Equal(5, (await q.LoadAsync<Issue>(seeded.Id))!.Count);
            Assert.NotNull(await q.LoadAsync<Issue>(fresh.Id));
        }

        // The version it was read at is now spent: writing from it again is a conflict.
        read.Count += 1;
        await Assert.ThrowsAsync<IssueWriteConflictException>(() => _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [read],
            IssueVersions: new Dictionary<Guid, Guid> { [read.Id] = version })));
    }

    [Fact]
    public async Task The_sink_refuses_an_existing_issue_written_without_its_version()
    {
        var seeded = await SeedIssueAsync();
        await using (var q = _store.QuerySession())
        {
            // A query-only session records no version, so this Issue reaches the sink with none.
            var unversioned = await q.LoadAsync<Issue>(seeded.Id);
            Assert.Null(q.VersionFor(unversioned!));
            unversioned!.Status = IssueStatus.Ignored;
            await Assert.ThrowsAsync<IssueWriteConflictException>(() =>
                _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [unversioned])));
        }

        Assert.Equal(IssueStatus.Unresolved, (await _issues.GetAsync(seeded.ProjectId, seeded.Id))!.Status);
    }

    [Fact]
    public async Task A_status_change_keeps_counts_the_projection_writes_concurrently()
    {
        var seeded = await SeedIssueAsync();
        const int passes = 25;

        // Projection passes: read at a version, bump the count, write at that version, re-read on a conflict.
        var ingest = Task.Run(async () =>
        {
            for (var i = 0; i < passes; i++)
            {
                await WriteConflictRetry.RunAsync(async _ =>
                {
                    var (issue, version) = await ReadLikeTheProjectionAsync(seeded.Id);
                    issue.Count += 1;
                    await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [issue],
                        IssueVersions: new Dictionary<Guid, Guid> { [issue.Id] = version }));
                    return true;
                }, e => e is IssueWriteConflictException, 50);
            }
        });
        var human = Task.Run(async () =>
        {
            IssueStatus[] cycle = [IssueStatus.Resolved, IssueStatus.Unresolved, IssueStatus.Ignored];
            for (var i = 0; i < 21; i++)
                Assert.True(await _issues.SetStatusAsync(seeded.ProjectId, seeded.Id, cycle[i % cycle.Length]));
        });
        await Task.WhenAll(ingest, human);

        await using var q = _store.QuerySession();
        var stored = await q.LoadAsync<Issue>(seeded.Id);
        Assert.Equal(1 + passes, stored!.Count);
        Assert.Equal(IssueStatus.Ignored, stored.Status);
        var counts = await q.Query<Issue>().Where(i => i.ProjectId == seeded.ProjectId).Select(i => i.Status).ToListAsync();
        Assert.Equal([IssueStatus.Ignored], counts);
    }

    [Fact]
    public async Task Status_changes_record_the_resolving_version_and_miss_foreign_issues()
    {
        var seeded = await SeedIssueAsync();

        Assert.False(await _issues.SetStatusAsync(Guid.NewGuid(), seeded.Id, IssueStatus.Resolved));
        Assert.False(await _issues.SetStatusAsync(seeded.ProjectId, Guid.NewGuid(), IssueStatus.Resolved));

        Assert.True(await _issues.SetStatusAsync(seeded.ProjectId, seeded.Id, IssueStatus.Resolved));
        Assert.Equal(4L, (await _issues.GetAsync(seeded.ProjectId, seeded.Id))!.ResolvedInVersionSequence);
        Assert.True(await _issues.SetStatusAsync(seeded.ProjectId, seeded.Id, IssueStatus.Unresolved));
        Assert.Null((await _issues.GetAsync(seeded.ProjectId, seeded.Id))!.ResolvedInVersionSequence);
    }

    [Fact]
    public async Task Counts_by_status_are_computed_in_the_database_per_project()
    {
        var project = Guid.NewGuid();
        var statuses = new[]
        {
            IssueStatus.Unresolved, IssueStatus.Unresolved, IssueStatus.Unresolved,
            IssueStatus.Resolved, IssueStatus.Regressed, IssueStatus.Regressed,
        };
        await using (var s = _store.LightweightSession())
        {
            foreach (var status in statuses)
            {
                var issue = NewIssue(project);
                issue.Status = status;
                s.Insert(issue);
            }
            s.Insert(NewIssue(Guid.NewGuid())); // another project: must not be counted
            await s.SaveChangesAsync();
        }

        var counts = await _issues.CountByStatusAsync(project);

        Assert.Equal(3, counts.GetValueOrDefault(IssueStatus.Unresolved));
        Assert.Equal(1, counts.GetValueOrDefault(IssueStatus.Resolved));
        Assert.Equal(2, counts.GetValueOrDefault(IssueStatus.Regressed));
        Assert.Equal(0, counts.GetValueOrDefault(IssueStatus.Ignored));
        Assert.Equal(6, counts.Values.Sum());
        Assert.Equal(0, (await _issues.CountByStatusAsync(Guid.NewGuid())).Values.Sum());
    }

    private static Issue NewIssue(Guid projectId) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = projectId,
        ServiceId = Guid.NewGuid(),
        Fingerprint = Guid.NewGuid().ToString("N"),
        Title = "boom",
        Count = 1,
        FirstSeenVersionSequence = 4,
        LastSeenVersionSequence = 4,
    };

    private async Task<Issue> SeedIssueAsync()
    {
        var issue = NewIssue(Guid.NewGuid());
        await using var s = _store.LightweightSession();
        s.Insert(issue);
        await s.SaveChangesAsync();
        return issue;
    }

    /// <summary>Read an Issue the way the evaluator's projection does: a lightweight session used only to read, with
    /// the version it was read at.</summary>
    private async Task<(Issue Issue, Guid Version)> ReadLikeTheProjectionAsync(Guid id)
    {
        await using var q = _store.LightweightSession();
        var issue = await q.Query<Issue>().SingleAsync(i => i.Id == id);
        var version = q.VersionFor(issue);
        Assert.NotNull(version);
        return (issue, version.Value);
    }
}
