using System.Collections.Concurrent;
using Tamp.Observer.Tests.Shared;
using Marten;
using Marten.Services;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// The issue-list query (TOBS-32) evaluated by the Marten store against a real Postgres: every constraint of
/// <see cref="IssueFilter"/> narrows the set in the database, so filtering reaches issues beyond any loaded page.
/// Also the top-issue-per-operation read over error spans. Each test scopes to a unique ProjectId.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IssueQueryIntegrationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private IDocumentStore _store = null!;
    private MartenIssueStore _issues = null!;
    private MartenObservabilityStore _reads = null!;

    public async Task InitializeAsync()
    {
        // Every test scopes to its own ProjectId, so the class shares the server's database.
        var conn = pg.ConnectionString;
        await RollupSchema.EnsureAsync(conn);
        _store = ObserverStore.For(conn);
        _issues = new MartenIssueStore(_store);
        _reads = new MartenObservabilityStore(_store, conn);
    }

    public Task DisposeAsync()
    {
        _store.Dispose();
        return Task.CompletedTask;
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
    public async Task Free_text_is_literal_for_like_wildcards_backslash_and_quotes()
    {
        // TOBS-124: a '%', '_' or '\' in a term matches only itself, and a quote is a plain character. Each case's
        // decoy is what a wildcard or escape reading of the same term would also return.
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await Seed(
            NewIssue(project, svc, "pct1", "progress 100% done", null, IssueStatus.Unresolved, 1, 9, 0, 1),
            NewIssue(project, svc, "pct2", "progress 1000 done", null, IssueStatus.Unresolved, 1, 8, 0, 1),
            NewIssue(project, svc, "und1", "user_id missing", "Key_Error", IssueStatus.Unresolved, 1, 7, 0, 1),
            NewIssue(project, svc, "und2", "userXid missing", "KeyXError", IssueStatus.Unresolved, 1, 6, 0, 1),
            NewIssue(project, svc, "bsl1", @"path C:\temp\new", null, IssueStatus.Unresolved, 1, 5, 0, 1),
            NewIssue(project, svc, "bsl2", "path C:temp", null, IssueStatus.Unresolved, 1, 4, 0, 1),
            NewIssue(project, svc, "quo1", "it's \"quoted\"", null, IssueStatus.Unresolved, 1, 3, 0, 1),
            NewIssue(project, svc, "a_b%", "wildcards in the fingerprint", null, IssueStatus.Unresolved, 1, 2, 0, 1),
            NewIssue(project, svc, "axbyz", "a plain fingerprint", null, IssueStatus.Unresolved, 1, 1, 0, 1));

        async Task<string[]> Fps(string term) =>
            (await _issues.QueryAsync(new IssueFilter(project, Text: [term]))).Select(i => i.Fingerprint).ToArray();

        Assert.Equal(["pct1"], await Fps("100%"));
        Assert.Equal(["und1"], await Fps("user_id"));
        Assert.Equal(["und1"], await Fps("KEY_ERROR"));
        Assert.Equal(["bsl1"], await Fps(@"C:\t"));
        Assert.Equal(["bsl1"], await Fps(@"\"));
        Assert.Equal(["quo1"], await Fps("it's"));
        Assert.Equal(["quo1"], await Fps("\"quoted\""));
        Assert.Empty(await Fps("''"));
        // The fingerprint prefix is literal too.
        Assert.Equal(["a_b%"], await Fps("a_b%"));
    }

    [Fact]
    public async Task Area_match_runs_in_the_database_with_unchanged_results_over_many_triage_records()
    {
        // TOBS-124: the area: term used to load every triage document of the project. Now it is part of the Issue
        // query: no command reads triage documents as rows, and over a project with hundreds of triage records of
        // every shape the result equals what the previous in-memory rule computed.
        var recorder = new SqlRecorder();
        using var store = DocumentStore.For(o =>
        {
            ObserverStoreConfiguration.Configure(o, pg.ConnectionString);
            o.Logger(recorder);
        });
        var issues = new MartenIssueStore(store);

        var project = Guid.NewGuid();
        var services = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var areas = Enumerable.Range(0, 6)
            .Select(n => new Area { Id = Guid.NewGuid(), ProjectId = project, Name = $"area-{n}" }).ToArray();
        var gone = new[] { Guid.NewGuid(), Guid.NewGuid() }; // tags whose Area left the vocabulary
        var rng = new Random(124);
        var seeded = new List<Issue>();
        var triage = new List<IssueTriage>();
        for (var n = 0; n < 400; n++)
        {
            var issue = NewIssue(project, services[n % services.Length], $"fp-{n:D4}", $"issue {n}", null,
                IssueStatus.Unresolved, 1, n, 0, 1);
            seeded.Add(issue);
            List<Guid> Live(int count) => areas.OrderBy(_ => rng.Next()).Take(count).Select(a => a.Id).ToList();
            switch (n % 6)
            {
                case 0: break; // never triaged
                case 1: triage.Add(new IssueTriage { Id = issue.Id, ProjectId = project, AssigneeEmail = "dev@example.com" }); break;
                case 2: triage.Add(new IssueTriage { Id = issue.Id, ProjectId = project, AreaIds = Live(1) }); break;
                case 3: triage.Add(new IssueTriage { Id = issue.Id, ProjectId = project, AreaIds = Live(3) }); break;
                case 4: triage.Add(new IssueTriage { Id = issue.Id, ProjectId = project, AreaIds = [gone[n % 2]] }); break;
                default: triage.Add(new IssueTriage { Id = issue.Id, ProjectId = project, AreaIds = [gone[0], .. Live(1)] }); break;
            }
        }
        await using (var s = store.LightweightSession())
        {
            s.Store(seeded.ToArray());
            s.Store(areas);
            s.Store(triage.ToArray());
            // Another project's triage tagged with this project's Area ids never reaches this project's issues.
            var foreign = NewIssue(Guid.NewGuid(), services[0], "foreign", "elsewhere", null, IssueStatus.Unresolved, 1, 1, 0, 1);
            s.Store(foreign);
            s.Store(new IssueTriage { Id = foreign.Id, ProjectId = foreign.ProjectId, AreaIds = [.. areas.Select(a => a.Id)] });
            await s.SaveChangesAsync();
        }

        IssueAreaFilter[] filters =
        [
            new([areas[0].Id], []),
            new([areas[1].Id, areas[2].Id], []),
            new([areas[3].Id], [services[0]]),
            new([areas[4].Id, areas[5].Id], [services[1], services[2]]),
            new([], [services[3]]),
            new([gone[0]], []),
            new([gone[1]], [services[0], services[1]]),
            new([Guid.NewGuid()], []),
            new([.. areas.Select(a => a.Id)], [.. services]),
        ];

        var known = areas.Select(a => a.Id).ToHashSet();
        var byIssue = triage.ToDictionary(t => t.Id);
        foreach (var filter in filters)
        {
            // The rule as it ran in memory before TOBS-124.
            var expected = seeded.Where(i =>
                {
                    var live = byIssue.TryGetValue(i.Id, out var t) ? t.AreaIds.Where(known.Contains).ToList() : [];
                    return live.Exists(filter.AreaIds.Contains)
                        || (live.Count == 0 && filter.NamespaceServiceIds.Contains(i.ServiceId));
                })
                .Select(i => i.Fingerprint).Order(StringComparer.Ordinal).ToArray();

            recorder.Clear();
            var actual = (await issues.QueryAsync(new IssueFilter(project, Areas: filter, Limit: 1000)))
                .Select(i => i.Fingerprint).Order(StringComparer.Ordinal).ToArray();

            Assert.Equal(expected, actual);
            var sql = recorder.Commands.ToArray();
            Assert.DoesNotContain(sql, c => c.Contains("mt_doc_issuetriage as d", StringComparison.OrdinalIgnoreCase));
            Assert.Single(sql, c => c.Contains("mt_doc_issuetriage", StringComparison.OrdinalIgnoreCase)
                && c.Contains("mt_doc_issue as d", StringComparison.OrdinalIgnoreCase));
        }
        // Guard against a vacuous pass: the first filter matches something and leaves something out.
        var first = await issues.QueryAsync(new IssueFilter(project, Areas: filters[0], Limit: 1000));
        Assert.InRange(first.Count, 1, seeded.Count - 1);

        // The tag containment is indexed.
        await using var conn = new NpgsqlConnection(pg.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT indexdef FROM pg_indexes WHERE schemaname = 'observer' AND tablename = 'mt_doc_issuetriage'", conn);
        var indexes = new List<string>();
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                indexes.Add(reader.GetString(0));
        Assert.Contains(indexes, d => d.Contains("gin", StringComparison.OrdinalIgnoreCase)
            && d.Contains("'AreaIds'", StringComparison.Ordinal) && d.Contains("jsonb_path_ops", StringComparison.Ordinal));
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

    /// <summary>Records the SQL of every command the store's sessions run.</summary>
    private sealed class SqlRecorder : IMartenLogger, IMartenSessionLogger
    {
        public ConcurrentQueue<string> Commands { get; } = new();

        public void Clear() => Commands.Clear();

        public IMartenSessionLogger StartSession(IQuerySession session) => this;

        public void SchemaChange(string sql) { }

        public void OnBeforeExecute(NpgsqlCommand command) => Commands.Enqueue(command.CommandText);

        public void OnBeforeExecute(NpgsqlBatch batch)
        {
            foreach (var c in batch.BatchCommands)
                Commands.Enqueue(c.CommandText);
        }

        public void LogSuccess(NpgsqlCommand command) { }

        public void LogFailure(NpgsqlCommand command, Exception ex) { }

        public void LogSuccess(NpgsqlBatch batch) { }

        public void LogFailure(NpgsqlBatch batch, Exception ex) { }

        public void LogFailure(Exception ex, string message) { }

        public void RecordSavedChanges(IDocumentSession session, IChangeSet commit) { }
    }

    [Fact]
    public async Task Scoped_counts_count_exactly_what_the_scoped_list_shows()
    {
        // TOBS-141: the filter bar's environment (as its fingerprints) and version (as AffectedBy), counted per status.
        var project = Guid.NewGuid();
        var api = Guid.NewGuid();
        var worker = Guid.NewGuid();
        var a = NewIssue(project, api, "sc-a", "a", null, IssueStatus.Unresolved, 1, 1, 1, 1, 2);
        var b = NewIssue(project, api, "sc-b", "b", null, IssueStatus.Regressed, 1, 1, 1, 2, 3);
        var c = NewIssue(project, api, "sc-c", "c", null, IssueStatus.Resolved, 1, 1, 1, 3);
        var d = NewIssue(project, worker, "sc-d", "d", null, IssueStatus.Unresolved, 1, 1, 1, 2);
        await Seed(a, b, c, d, NewIssue(Guid.NewGuid(), api, "sc-a", "a", null, IssueStatus.Unresolved, 1, 1, 1, 2));

        async Task<(string List, int Unresolved, int Regressed, int Resolved)> Both(IssueFilter f)
        {
            var list = string.Join(",", (await _issues.QueryAsync(f)).Select(i => i.Fingerprint).Order());
            var counts = await _issues.CountByStatusAsync(f);
            return (list, counts[IssueStatus.Unresolved], counts[IssueStatus.Regressed], counts[IssueStatus.Resolved]);
        }

        Assert.Equal(("sc-a,sc-b,sc-c,sc-d", 2, 1, 1), await Both(new IssueFilter(project)));
        Assert.Equal(("sc-a,sc-c", 1, 0, 1), await Both(new IssueFilter(project, Fingerprints: ["sc-a", "sc-c"])));
        // api version 2: a and b; worker's version 2 (d) is another Service's release.
        Assert.Equal(("sc-a,sc-b", 1, 1, 0), await Both(new IssueFilter(project, AffectedBy: new IssueVersionRef(api, 2))));
        // AffectedBy ANDs with version: terms, which OR among themselves.
        var both = new IssueFilter(project, Versions: [new IssueVersionRef(api, 3), new IssueVersionRef(worker, 2)],
            AffectedBy: new IssueVersionRef(api, 2));
        Assert.Equal(("sc-b", 0, 1, 0), await Both(both));
        Assert.Equal(("", 0, 0, 0), await Both(new IssueFilter(project, Fingerprints: [])));
        // The counts ignore the list's statuses: every tab is counted.
        Assert.Equal(2, (await _issues.CountByStatusAsync(new IssueFilter(project, Statuses: [IssueStatus.Resolved])))[IssueStatus.Unresolved]);
    }
}
