using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// Proves Issue triage persists over Marten (TOBS-26): assignment only to admitted identities, Area tags only from
/// the project's vocabulary, every mutation idempotent, concurrent edits to one Issue all landing, and the triage
/// surviving the evaluator's whole-document Issue upsert.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IssueTriageStoreTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenIssueTriageStore _triage = null!;
    private MartenAllowedIdentityStore _allow = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        // At most four connections: the concurrent tests' eight writers still race on one Issue's triage (each load
        // and save is its own round trip), without opening a connection per writer beside the suite's other classes.
        _store = ObserverStore.For(TestPostgres.WithMaxPoolSize(_conn, 4));
        // The document tables exist before anything uses them, as in a running process, which applies the schema at
        // startup (TOBS-152). Left to be created lazily, the concurrent tests' first writers all asked Marten for the
        // same table at once: Marten creates it under an in-process lock it waits only 5 s for, and on a busy Docker
        // host the creation outlasted that, so a waiter threw TimeoutException, which no triage retry covers (TOBS-158).
        await _store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        _triage = new MartenIssueTriageStore(_store);
        _allow = new MartenAllowedIdentityStore(_store);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task Assigns_only_admitted_identities_and_unassigns()
    {
        var (project, issue) = await SeedIssue();
        await _allow.AddAsync("Dev@Example.com", Role.Editor);

        var unknown = await _triage.AssignAsync(project, issue, "stranger@example.com", "lead@example.com");
        Assert.Equal(TriageOutcome.UnknownAssignee, unknown.Outcome);
        Assert.Null(await _triage.GetAsync(project, issue));

        var ok = await _triage.AssignAsync(project, issue, "  dev@EXAMPLE.com ", "Lead@Example.com");
        Assert.Equal(TriageOutcome.Ok, ok.Outcome);
        var stored = await _triage.GetAsync(project, issue);
        Assert.Equal("dev@example.com", stored!.AssigneeEmail);
        Assert.Equal("lead@example.com", stored.UpdatedBy);
        Assert.Equal(project, stored.ProjectId);

        var cleared = await _triage.AssignAsync(project, issue, null, "lead@example.com");
        Assert.Equal(TriageOutcome.Ok, cleared.Outcome);
        Assert.Null((await _triage.GetAsync(project, issue))!.AssigneeEmail);
    }

    [Fact]
    public async Task Mutations_on_a_missing_or_foreign_issue_are_not_found()
    {
        var (project, issue) = await SeedIssue();
        var otherProject = Guid.NewGuid();
        var area = await _triage.EnsureAreaAsync(project, "billing");

        Assert.Equal(TriageOutcome.IssueNotFound, (await _triage.AssignAsync(project, Guid.NewGuid(), null, null)).Outcome);
        Assert.Equal(TriageOutcome.IssueNotFound, (await _triage.AssignAsync(otherProject, issue, null, null)).Outcome);
        Assert.Equal(TriageOutcome.IssueNotFound, (await _triage.AddAreaAsync(otherProject, issue, area.Id, null)).Outcome);
        Assert.Equal(TriageOutcome.IssueNotFound, (await _triage.RemoveAreaAsync(otherProject, issue, area.Id, null)).Outcome);
    }

    [Fact]
    public async Task Area_tags_come_from_the_project_vocabulary_and_are_idempotent()
    {
        var (project, issue) = await SeedIssue();
        var billing = await _triage.EnsureAreaAsync(project, "billing");
        var foreign = await _triage.EnsureAreaAsync(Guid.NewGuid(), "billing");

        Assert.Equal(TriageOutcome.UnknownArea, (await _triage.AddAreaAsync(project, issue, foreign.Id, null)).Outcome);
        Assert.Equal(TriageOutcome.UnknownArea, (await _triage.AddAreaAsync(project, issue, Guid.NewGuid(), null)).Outcome);

        var first = await _triage.AddAreaAsync(project, issue, billing.Id, "a@example.com");
        var stamp = first.Triage!.UpdatedAtUtc;
        var again = await _triage.AddAreaAsync(project, issue, billing.Id, "b@example.com");
        Assert.Equal(TriageOutcome.Ok, again.Outcome);
        var stored = await _triage.GetAsync(project, issue);
        Assert.Equal([billing.Id], stored!.AreaIds);
        // The repeat was a no-op: nothing was rewritten.
        Assert.Equal("a@example.com", stored.UpdatedBy);
        Assert.Equal(stamp.ToUnixTimeMilliseconds(), stored.UpdatedAtUtc.ToUnixTimeMilliseconds());

        Assert.Equal(TriageOutcome.Ok, (await _triage.RemoveAreaAsync(project, issue, billing.Id, null)).Outcome);
        Assert.Empty((await _triage.GetAsync(project, issue))!.AreaIds);
        // Removing what is not there is fine too.
        Assert.Equal(TriageOutcome.Ok, (await _triage.RemoveAreaAsync(project, issue, billing.Id, null)).Outcome);
    }

    [Fact]
    public async Task Removing_from_an_untriaged_issue_writes_nothing()
    {
        var (project, issue) = await SeedIssue();
        var result = await _triage.RemoveAreaAsync(project, issue, Guid.NewGuid(), null);
        Assert.Equal(TriageOutcome.Ok, result.Outcome);
        Assert.Null(await _triage.GetAsync(project, issue));
    }

    [Fact]
    public async Task Concurrent_tags_on_one_issue_all_land()
    {
        var (project, issue) = await SeedIssue();
        var areas = new List<Area>();
        for (var i = 0; i < 8; i++)
            areas.Add(await _triage.EnsureAreaAsync(project, $"area-{i}"));

        var results = await Task.WhenAll(areas.Select(a => _triage.AddAreaAsync(project, issue, a.Id, null)));

        Assert.All(results, r => Assert.Equal(TriageOutcome.Ok, r.Outcome));
        var stored = await _triage.GetAsync(project, issue);
        Assert.Equal(areas.Select(a => a.Id).Order(), stored!.AreaIds.Order());
    }

    [Fact]
    public async Task Area_vocabulary_is_per_project_and_idempotent_by_name()
    {
        var project = Guid.NewGuid();
        var a = await _triage.EnsureAreaAsync(project, "checkout");
        var b = await _triage.EnsureAreaAsync(project, "checkout");
        var c = await _triage.EnsureAreaAsync(project, "auth");
        await _triage.EnsureAreaAsync(Guid.NewGuid(), "elsewhere");

        Assert.Equal(a.Id, b.Id);
        var list = await _triage.ListAreasAsync(project);
        Assert.Equal(["auth", "checkout"], list.Select(x => x.Name));
        Assert.Equal(c.Id, list[0].Id);
    }

    [Fact]
    public async Task Concurrent_creates_of_one_area_name_converge()
    {
        var project = Guid.NewGuid();
        var created = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => _triage.EnsureAreaAsync(project, "payments")));
        Assert.Single(created.Select(a => a.Id).Distinct());
        Assert.Single(await _triage.ListAreasAsync(project));
    }

    [Fact]
    public async Task Triage_survives_the_projection_rewriting_the_issue_and_lists_per_project()
    {
        var (project, issue) = await SeedIssue();
        await _allow.AddAsync("dev@example.com", Role.Editor);
        await _triage.AssignAsync(project, issue, "dev@example.com", null);

        // The evaluator stores the whole Issue document back on every admit pass.
        await using (var s = _store.LightweightSession())
        {
            var doc = await s.LoadAsync<Issue>(issue);
            doc!.Count += 10;
            s.Store(doc);
            await s.SaveChangesAsync();
        }

        Assert.Equal("dev@example.com", (await _triage.GetAsync(project, issue))!.AssigneeEmail);
        var listed = await _triage.ListAsync(project);
        Assert.Equal(issue, Assert.Single(listed).Id);
        Assert.Empty(await _triage.ListAsync(Guid.NewGuid()));
        Assert.Null(await _triage.GetAsync(Guid.NewGuid(), issue));
    }

    /// <summary>TOBS-153: Areas created under a project that does not exist (the API allowed it before TOBS-146) are
    /// removed by the retention pass; the vocabulary of a real project is untouched, and a second pass removes
    /// nothing.</summary>
    [Fact]
    public async Task The_retention_pass_removes_areas_of_projects_that_do_not_exist()
    {
        var project = new Project { Id = Guid.NewGuid(), Key = "k-" + Guid.NewGuid().ToString("N"), Name = "real" };
        await using (var s = _store.LightweightSession())
        {
            s.Store(project);
            await s.SaveChangesAsync();
        }
        var kept = await _triage.EnsureAreaAsync(project.Id, "billing");
        var missingProject = Guid.NewGuid();
        await _triage.EnsureAreaAsync(missingProject, "billing");
        await _triage.EnsureAreaAsync(missingProject, "checkout");
        await RollupSchema.EnsureAsync(_conn);

        var status = await RetentionRunner.RunOnceAsync(_conn, _store,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1)), DateTimeOffset.UtcNow);

        Assert.Null(status.LastError);
        Assert.Empty(await _triage.ListAreasAsync(missingProject));
        Assert.Equal([kept.Id], (await _triage.ListAreasAsync(project.Id)).Select(a => a.Id));
        Assert.Equal(0, await OrphanAreas.RemoveAsync(_store)); // idempotent
        Assert.Equal([kept.Id], (await _triage.ListAreasAsync(project.Id)).Select(a => a.Id));
    }

    private async Task<(Guid Project, Guid Issue)> SeedIssue()
    {
        var project = Guid.NewGuid();
        var issue = new Issue
        {
            Id = Guid.NewGuid(),
            ProjectId = project,
            ServiceId = Guid.NewGuid(),
            Fingerprint = Guid.NewGuid().ToString("N"),
            Title = "boom",
            Count = 1,
        };
        await using var s = _store.LightweightSession();
        s.Store(issue);
        await s.SaveChangesAsync();
        return (project, issue.Id);
    }
}
