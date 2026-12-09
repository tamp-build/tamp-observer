using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// The issue-list query (TOBS-32) evaluated by the Marten store against a real Postgres: every constraint of
/// <see cref="IssueFilter"/> narrows the set in the database, so filtering reaches issues beyond any loaded page.
/// Also the top-issue-per-operation read over error spans. Each test scopes to a unique ProjectId.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IssueQueryIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();
    private IDocumentStore _store = null!;
    private MartenIssueStore _issues = null!;
    private MartenObservabilityStore _reads = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var conn = _postgres.GetConnectionString();
        await RollupSchema.EnsureAsync(conn);
        _store = ObserverStore.For(conn);
        _issues = new MartenIssueStore(_store);
        _reads = new MartenObservabilityStore(_store, conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await _postgres.DisposeAsync();
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static Issue NewIssue(
        Guid project, Guid service, string fp, string title, string? type, IssueStatus status,
        long count, int lastSeenHours, int firstSeenHours, params long[] versions) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = project,
        ServiceId = service,
        Fingerprint = fp,
        Title = title,
        ErrorType = type,
        Status = status,
        Count = count,
        FirstSeenAtUtc = T0.AddHours(firstSeenHours),
        LastSeenAtUtc = T0.AddHours(lastSeenHours),
        FirstSeenVersionSequence = versions.Min(),
        LastSeenVersionSequence = versions.Max(),
        AffectedVersionSequences = [.. versions],
    };

    private async Task Seed(params Issue[] issues)
    {
        await using var s = _store.LightweightSession();
        s.Store(issues);
        await s.SaveChangesAsync();
    }

    [Fact]
    public async Task Every_constraint_narrows_in_the_store()
    {
        var project = Guid.NewGuid();
        var api = Guid.NewGuid();
        var worker = Guid.NewGuid();
        var a = NewIssue(project, api, "aa11", "Statement timeout on primary", "NpgsqlException", IssueStatus.Unresolved, 50, 5, 1, 1, 2);
        var b = NewIssue(project, api, "bb22", "Object reference not set", "NullReferenceException", IssueStatus.Regressed, 900, 3, 0, 1, 3);
        var c = NewIssue(project, worker, "cc33", "Bad gateway", null, IssueStatus.Resolved, 10, 9, 2, 2);
        var d = NewIssue(project, worker, "dd44", "TIMEOUT waiting for lock", "TimeoutException", IssueStatus.Ignored, 5, 1, 4, 1);
        var other = NewIssue(Guid.NewGuid(), api, "aa11", "Statement timeout on primary", "NpgsqlException", IssueStatus.Unresolved, 1, 1, 1, 1);
        await Seed(a, b, c, d, other);

        async Task<string[]> Fps(IssueFilter f) => (await _issues.QueryAsync(f)).Select(i => i.Fingerprint).ToArray();

        // No constraint: the whole project, last seen first; other projects never leak in.
        Assert.Equal(["cc33", "aa11", "bb22", "dd44"], await Fps(new IssueFilter(project)));

        // Statuses OR together.
        Assert.Equal(["aa11", "bb22"], await Fps(new IssueFilter(project, Statuses: [IssueStatus.Unresolved, IssueStatus.Regressed])));

        // Services.
        Assert.Equal(["cc33", "dd44"], await Fps(new IssueFilter(project, ServiceIds: [worker])));

        // Versions are (service, sequence) pairs: sequence 2 on api is a, sequence 2 on worker is c.
        Assert.Equal(["aa11"], await Fps(new IssueFilter(project, Versions: [new IssueVersionRef(api, 2)])));
        Assert.Equal(["cc33", "aa11"], await Fps(new IssueFilter(project, Versions: [new IssueVersionRef(api, 2), new IssueVersionRef(worker, 2)])));

        // Free text: case-insensitive over title and type, AND across terms; a fingerprint prefix also matches.
        Assert.Equal(["aa11", "dd44"], await Fps(new IssueFilter(project, Text: ["timeout"])));
        Assert.Equal(["aa11"], await Fps(new IssueFilter(project, Text: ["timeout", "npgsql"])));
        Assert.Equal(["bb22"], await Fps(new IssueFilter(project, Text: ["bb2"])));

        // Fingerprints.
        Assert.Equal(["cc33", "dd44"], await Fps(new IssueFilter(project, Fingerprints: ["dd44", "cc33"])));

        // Constraints AND together.
        Assert.Equal(["dd44"], await Fps(new IssueFilter(project, Statuses: [IssueStatus.Ignored], ServiceIds: [worker], Text: ["lock"])));

        // An empty constraint matches nothing rather than everything.
        Assert.Empty(await Fps(new IssueFilter(project, ServiceIds: [])));
    }

    [Fact]
    public async Task Area_matches_triage_tags_with_the_namespace_as_fallback_for_untagged_issues()
    {
        var project = Guid.NewGuid();
        var billingSvc = Guid.NewGuid();
        var edgeSvc = Guid.NewGuid();
        var billing = new Area { Id = Guid.NewGuid(), ProjectId = project, Name = "billing" };
        var payments = new Area { Id = Guid.NewGuid(), ProjectId = project, Name = "payments" };
        var gone = Guid.NewGuid(); // a tag whose Area is no longer in the vocabulary
        var tagged = NewIssue(project, edgeSvc, "t1", "tagged billing on edge", null, IssueStatus.Unresolved, 1, 5, 0, 1);
        var fallback = NewIssue(project, billingSvc, "f1", "untagged on billing", null, IssueStatus.Unresolved, 1, 4, 0, 1);
        var retagged = NewIssue(project, billingSvc, "r1", "tagged payments on billing", null, IssueStatus.Resolved, 1, 3, 0, 1);
        var staleTag = NewIssue(project, billingSvc, "s1", "only a stale tag on billing", null, IssueStatus.Unresolved, 1, 2, 0, 1);
        var plain = NewIssue(project, edgeSvc, "p1", "untagged on edge", null, IssueStatus.Unresolved, 1, 1, 0, 1);
        var otherProject = NewIssue(Guid.NewGuid(), billingSvc, "o1", "elsewhere", null, IssueStatus.Unresolved, 1, 6, 0, 1);
        await Seed(tagged, fallback, retagged, staleTag, plain, otherProject);
        await using (var s = _store.LightweightSession())
        {
            s.Store(billing, payments);
            s.Store(
                new IssueTriage { Id = tagged.Id, ProjectId = project, AreaIds = [billing.Id] },
                new IssueTriage { Id = retagged.Id, ProjectId = project, AreaIds = [payments.Id] },
                new IssueTriage { Id = staleTag.Id, ProjectId = project, AreaIds = [gone] },
                // Assigned but never tagged: still untagged, so the namespace speaks for it.
                new IssueTriage { Id = plain.Id, ProjectId = project, AssigneeEmail = "dev@example.com" });
            await s.SaveChangesAsync();
        }

        async Task<string[]> Fps(IssueAreaFilter areas, IssueStatus[]? statuses = null) =>
            (await _issues.QueryAsync(new IssueFilter(project, Statuses: statuses, Areas: areas))).Select(i => i.Fingerprint).ToArray();

        // The tag alone.
        Assert.Equal(["t1"], await Fps(new IssueAreaFilter([billing.Id], [])));
        // Tag plus namespace fallback: the retagged issue is out (its tag speaks for it), the stale-tagged one is in.
        Assert.Equal(["t1", "f1", "s1"], await Fps(new IssueAreaFilter([billing.Id], [billingSvc])));
        // The namespace alone, with no matching vocabulary Area.
        Assert.Equal(["p1"], await Fps(new IssueAreaFilter([], [edgeSvc])));
        // Several Areas OR together.
        Assert.Equal(["t1", "r1"], await Fps(new IssueAreaFilter([billing.Id, payments.Id], [])));
        // Other constraints AND with it.
        Assert.Equal(["r1"], await Fps(new IssueAreaFilter([payments.Id], [billingSvc]), [IssueStatus.Resolved]));
        // Names that matched nothing match nothing.
        Assert.Empty(await Fps(new IssueAreaFilter([], [])));
        Assert.Empty(await Fps(new IssueAreaFilter([Guid.NewGuid()], [])));
    }

    [Fact]
    public async Task Sort_and_limit_apply_before_paging()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await Seed(
            NewIssue(project, svc, "p1", "one", null, IssueStatus.Unresolved, 5, 1, 1, 1),
            NewIssue(project, svc, "p2", "two", null, IssueStatus.Unresolved, 500, 2, 0, 1),
            NewIssue(project, svc, "p3", "three", null, IssueStatus.Unresolved, 50, 3, 2, 1));

        async Task<string[]> Fps(IssueSort sort, int limit) =>
            (await _issues.QueryAsync(new IssueFilter(project, Sort: sort, Limit: limit))).Select(i => i.Fingerprint).ToArray();

        Assert.Equal(["p3", "p2", "p1"], await Fps(IssueSort.LastSeen, 10));
        Assert.Equal(["p3", "p1", "p2"], await Fps(IssueSort.FirstSeen, 10));
        Assert.Equal(["p2", "p3"], await Fps(IssueSort.Events, 2));
    }

    [Fact]
    public async Task Top_issue_per_operation_counts_fingerprinted_error_spans_in_the_window()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await StoreSpan(project, svc, "GET /a", 1000, "fp1");
        await StoreSpan(project, svc, "GET /a", 1100, "fp2");
        await StoreSpan(project, svc, "GET /a", 1200, "fp2");
        await StoreSpan(project, svc, "GET /a", 1300, null);        // a healthy span carries no fingerprint
        await StoreSpan(project, svc, "GET /b", 1400, "fp3");
        await StoreSpan(project, svc, "GET /b", 9000, "fp1");       // outside the window
        await StoreSpan(project, Guid.NewGuid(), "GET /c", 1500, "fp4");

        var all = await _reads.GetOperationIssuesAsync(new SpanQuery(project, new TimeWindow(1000, 2000)));
        Assert.Equal(
            [new OperationIssue("GET /a", "fp2", 2), new OperationIssue("GET /b", "fp3", 1), new OperationIssue("GET /c", "fp4", 1)],
            all);

        var oneService = await _reads.GetOperationIssuesAsync(new SpanQuery(project, new TimeWindow(1000, 2000), svc));
        Assert.Equal(2, oneService.Count);
    }

    private async Task StoreSpan(Guid project, Guid service, string name, long start, string? fingerprint)
    {
        await using var s = _store.LightweightSession();
        s.Store(new IngestedSpan
        {
            ProjectId = project,
            ServiceId = service,
            VersionId = Guid.NewGuid(),
            TraceId = Guid.NewGuid().ToString("N"),
            SpanId = Guid.NewGuid().ToString("N")[..16],
            Name = name,
            StartUnixNano = start,
            EndUnixNano = start + 10,
            DurationNano = 10,
            StatusCode = fingerprint is null ? 0 : 2,
            Fingerprint = fingerprint,
            ReceiptId = Guid.NewGuid().ToString("N"),
            ReceivedAt = DateTimeOffset.UtcNow,
        });
        await s.SaveChangesAsync();
    }
}
