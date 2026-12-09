using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-141: the filter bar's environment and version reach every read that can be narrowed by them, as the
/// <c>environment</c> and <c>version</c> ids the project's catalog lists. An id that is not the project's is a 400
/// naming the parameter, before anything is read. The reads served from the rollup take them too, since the rollup is
/// keyed by the Environment and Version (TOBS-161).
/// </summary>
public sealed class ReadScopeEndpointTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly Guid Service = Guid.NewGuid();

    private static async Task<JsonElement> ValidationErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("errors").Clone();
    }

    private static Issue NewIssue(string fingerprint, IssueStatus status = IssueStatus.Unresolved, long[]? versions = null) => new()
    {
        Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Service, Fingerprint = fingerprint, Title = fingerprint,
        Status = status, AffectedVersionSequences = [.. versions ?? []],
    };

    // Every read that takes the scope, with the rest of its query valid.
    public static TheoryData<string> ScopedReads => new()
    {
        "latency?start=0&end=10",
        "operations/issues?start=0&end=10",
        "metrics?start=0&end=10",
        "metrics/series?start=0&end=10&name=up",
        "logs?start=0&end=10",
        "logs/tail",
        "issues",
        "issues/counts",
        "sessions",
        "series?start=0&end=10",
        "operations?start=0&end=10",
        "operations/series?start=0&end=10",
        "issues/series?start=0&end=10",
        "issues/sessions?start=0&end=10",
        "releases",
    };

    [Theory]
    [MemberData(nameof(ScopedReads))]
    public async Task An_environment_that_is_not_the_projects_is_a_bad_request_naming_it(string read)
    {
        using var app = new ApiFactory();
        // Real, but another project's: it means nothing in this one.
        var elsewhere = app.Catalog.AddEnvironment(Guid.NewGuid(), "staging");
        using var client = app.CreateAuthedClient();

        var errors = await ValidationErrorsAsync(await client.GetAsync(
            $"/api/projects/{Project}/{read}{(read.Contains('?') ? '&' : '?')}environment={elsewhere.Id}"));

        Assert.True(errors.TryGetProperty("environment", out _));
        Assert.False(errors.TryGetProperty("version", out _));
        Assert.Null(app.Store.LastSpanQuery);
        Assert.Null(app.Store.LastWindow);
        Assert.Null(app.Store.LastLogQuery);
        Assert.Null(app.Store.LastMetricScope);
        Assert.Null(app.Store.LastOperationIssuesQuery);
        Assert.Null(app.Issues.LastFilter);
        Assert.Null(app.Issues.LastCountFilter);
    }

    [Theory]
    [MemberData(nameof(ScopedReads))]
    public async Task An_unknown_version_is_a_bad_request_naming_it(string read)
    {
        using var app = new ApiFactory();
        var env = app.Catalog.AddEnvironment(Project, "staging");
        using var client = app.CreateAuthedClient();

        var errors = await ValidationErrorsAsync(await client.GetAsync(
            $"/api/projects/{Project}/{read}{(read.Contains('?') ? '&' : '?')}environment={env.Id}&version={Guid.NewGuid()}"));

        Assert.True(errors.TryGetProperty("version", out _));
        Assert.False(errors.TryGetProperty("environment", out _));
    }

    [Theory]
    [InlineData("series?start=10&end=20&buckets=4")]
    [InlineData("operations?start=10&end=20")]
    [InlineData("operations/series?start=10&end=20&buckets=4")]
    public async Task The_span_rollup_reads_are_narrowed_by_the_scope(string read)
    {
        // TOBS-161: they used to refuse it (TOBS-141), the rollup having no environment or version dimension.
        using var app = new ApiFactory();
        var env = app.Catalog.AddEnvironment(Project, "staging");
        var ver = app.Catalog.AddVersion(Project, Service, "1.0.0", 1);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/{read}&service={Service}&environment={env.Id}&version={ver.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new SpanQuery(Project, new TimeWindow(10, 20), Service, env.Id, ver.Id), app.Store.LastSpanQuery);

        await client.GetAsync($"/api/projects/{Project}/{read}");
        Assert.Equal(new SpanQuery(Project, new TimeWindow(10, 20)), app.Store.LastSpanQuery);
    }

    [Theory]
    [InlineData("issues/series?start=10&end=20")]
    [InlineData("issues/sessions?start=10&end=20")]
    public async Task The_issue_rollup_reads_are_narrowed_by_the_scope(string read)
    {
        using var app = new ApiFactory();
        var env = app.Catalog.AddEnvironment(Project, "prod");
        var ver = app.Catalog.AddVersion(Project, Service, "2.0.0", 4);
        using var client = app.CreateAuthedClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/projects/{Project}/{read}&environment={env.Id}")).StatusCode);
        Assert.Equal((env.Id, (Guid?)null), app.Store.LastIssueScope);
        Assert.Equal(new TimeWindow(10, 20), app.Store.LastWindow);

        await client.GetAsync($"/api/projects/{Project}/{read}&version={ver.Id}");
        Assert.Equal(((Guid?)null, ver.Id), app.Store.LastIssueScope);

        await client.GetAsync($"/api/projects/{Project}/{read}");
        Assert.Equal(((Guid?)null, (Guid?)null), app.Store.LastIssueScope);
    }

    [Fact]
    public async Task Latency_and_the_top_issue_per_operation_are_narrowed_by_the_scope()
    {
        using var app = new ApiFactory();
        var env = app.Catalog.AddEnvironment(Project, "staging");
        var ver = app.Catalog.AddVersion(Project, Service, "1.2.3", 7);
        using var client = app.CreateAuthedClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(
            $"/api/projects/{Project}/latency?start=10&end=20&service={Service}&environment={env.Id}&version={ver.Id}")).StatusCode);
        Assert.Equal(new SpanQuery(Project, new TimeWindow(10, 20), Service, env.Id, ver.Id), app.Store.LastSpanQuery);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(
            $"/api/projects/{Project}/operations/issues?start=10&end=20&environment={env.Id}")).StatusCode);
        Assert.Equal(new SpanQuery(Project, new TimeWindow(10, 20), null, env.Id), app.Store.LastOperationIssuesQuery);
    }

    [Fact]
    public async Task Metric_reads_are_narrowed_by_the_scope()
    {
        using var app = new ApiFactory();
        var env = app.Catalog.AddEnvironment(Project, "prod");
        var ver = app.Catalog.AddVersion(Project, Service, "2.0.0", 3);
        using var client = app.CreateAuthedClient();

        await client.GetAsync($"/api/projects/{Project}/metrics?start=0&end=10&environment={env.Id}");
        Assert.Equal((env.Id, (Guid?)null), app.Store.LastMetricScope);

        await client.GetAsync($"/api/projects/{Project}/metrics/series?start=0&end=10&name=up&version={ver.Id}");
        Assert.Equal(((Guid?)null, ver.Id), app.Store.LastMetricScope);
        Assert.Equal("up", app.Store.LastMetricName);
    }

    [Fact]
    public async Task The_log_tail_follows_the_scope()
    {
        using var app = new ApiFactory();
        var env = app.Catalog.AddEnvironment(Project, "qa");
        var ver = app.Catalog.AddVersion(Project, Service, "3.1.0", 2);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/logs/tail?environment={env.Id}&version={ver.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var q = app.Store.LastTailQuery!;
        Assert.Equal(env.Id, q.EnvironmentId);
        Assert.Equal(ver.Id, q.VersionId);
        // The tier applies them through the same filters as the explorer.
        Assert.Equal((env.Id, ver.Id), (q.Filters.EnvironmentId, q.Filters.VersionId));
    }

    [Fact]
    public async Task The_issue_list_keeps_the_issues_with_an_occurrence_in_the_environment()
    {
        using var app = new ApiFactory();
        var staging = app.Catalog.AddEnvironment(Project, "staging");
        app.Store.EnvironmentFingerprints[staging.Id] = ["fp-staging"];
        app.Issues.Issues.AddRange([NewIssue("fp-staging"), NewIssue("fp-prod")]);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/issues?environment={staging.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["fp-staging"], app.Issues.LastFilter!.Fingerprints);
        Assert.Null(app.Issues.LastFilter.AffectedBy);
    }

    [Fact]
    public async Task The_issue_list_scope_ands_with_the_query_terms()
    {
        using var app = new ApiFactory();
        var staging = app.Catalog.AddEnvironment(Project, "staging");
        var ver = app.Catalog.AddVersion(Project, Service, "1.4.0", 9);
        app.Store.EnvironmentFingerprints[staging.Id] = ["fp-a", "fp-b"];
        using var client = app.CreateAuthedClient();

        // An env: term needs the catalog from Marten, so it is covered by the resolver tests and the Postgres suite.
        var scoped = await client.GetAsync($"/api/projects/{Project}/issues?environment={staging.Id}&version={ver.Id}&q=is:open");

        Assert.Equal(HttpStatusCode.OK, scoped.StatusCode);
        var f = app.Issues.LastFilter!;
        Assert.Equal(["fp-a", "fp-b"], f.Fingerprints);
        Assert.Equal(new IssueVersionRef(Service, 9), f.AffectedBy);
        Assert.Equal([IssueStatus.Unresolved, IssueStatus.Regressed], f.Statuses);
    }

    [Fact]
    public async Task A_scoped_issue_list_shows_and_ranks_each_issues_events_in_the_environment()
    {
        // TOBS-161: an issue's Events total is its occurrences in the filter bar's environment, and the events sort
        // ranks by those, not by the all-environment total.
        using var app = new ApiFactory();
        var staging = app.Catalog.AddEnvironment(Project, "staging");
        app.Store.EnvironmentFingerprints[staging.Id] = ["fp-busy-elsewhere", "fp-staging", "fp-staging", "fp-staging"];
        var busy = NewIssue("fp-busy-elsewhere");
        busy.Count = 1000;
        var local = NewIssue("fp-staging");
        local.Count = 5;
        var prodOnly = NewIssue("fp-prod");
        prodOnly.Count = 2000;
        app.Issues.Issues.AddRange([busy, local, prodOnly]);
        using var client = app.CreateAuthedClient();

        var ranked = await client.GetFromJsonAsync<List<IssueListItem>>(
            $"/api/projects/{Project}/issues?environment={staging.Id}&sort=events");
        Assert.Equal(["fp-staging", "fp-busy-elsewhere"], ranked!.Select(i => i.Fingerprint));
        Assert.Equal([3L, 1L], ranked!.Select(i => i.Count));

        // Limited after ranking: the store's own order would have kept the issue busy elsewhere.
        var top = await client.GetFromJsonAsync<List<IssueListItem>>(
            $"/api/projects/{Project}/issues?environment={staging.Id}&sort=events&limit=1");
        Assert.Equal("fp-staging", Assert.Single(top!).Fingerprint);

        // Unscoped, the totals stand.
        var all = await client.GetFromJsonAsync<List<IssueListItem>>($"/api/projects/{Project}/issues?sort=events");
        Assert.Equal([2000L, 1000L, 5L], all!.Select(i => i.Count));
        // The stored issues themselves are not changed by a scoped read.
        Assert.Equal(1000, busy.Count);
    }

    [Fact]
    public async Task Issue_counts_count_only_the_scoped_issues()
    {
        using var app = new ApiFactory();
        var staging = app.Catalog.AddEnvironment(Project, "staging");
        app.Store.EnvironmentFingerprints[staging.Id] = ["fp-1", "fp-3"];
        app.Issues.Issues.AddRange(
        [
            NewIssue("fp-1"), NewIssue("fp-2"), NewIssue("fp-3", IssueStatus.Regressed), NewIssue("fp-4", IssueStatus.Resolved),
        ]);
        using var client = app.CreateAuthedClient();

        var all = await client.GetFromJsonAsync<IssueCounts>($"/api/projects/{Project}/issues/counts");
        var scoped = await client.GetFromJsonAsync<IssueCounts>($"/api/projects/{Project}/issues/counts?environment={staging.Id}");

        Assert.Equal(new IssueCounts(2, 1, 1, 0, 4), all);
        Assert.Equal(new IssueCounts(1, 1, 0, 0, 2), scoped);
        Assert.Equal(["fp-1", "fp-3"], app.Issues.LastCountFilter!.Fingerprints);
    }

    [Fact]
    public async Task Sessions_are_kept_by_the_environment_and_version_their_capture_stamped()
    {
        using var app = new ApiFactory();
        var staging = app.Catalog.AddEnvironment(Project, "staging");
        var ver = app.Catalog.AddVersion(Project, Service, "5.0.1", 1);
        var t = DateTimeOffset.UtcNow;
        ReplaySession Session(string id, Dictionary<string, string> attrs) => new()
        {
            SessionId = id, ProjectId = Project, StartedAtUtc = t, LastEventAtUtc = t, Attributes = attrs,
        };
        await app.Replays.UpsertAsync(Session("s-staging", new() { ["deployment.environment"] = "staging", ["service.version"] = "5.0.1" }));
        await app.Replays.UpsertAsync(Session("s-staging-old", new() { ["deployment.environment"] = "staging", ["service.version"] = "4.9.0" }));
        await app.Replays.UpsertAsync(Session("s-prod", new() { ["deployment.environment"] = "prod" }));
        await app.Replays.UpsertAsync(Session("s-unlabelled", []));
        using var client = app.CreateAuthedClient();

        var byEnv = await client.GetFromJsonAsync<List<SessionListItem>>($"/api/projects/{Project}/sessions?environment={staging.Id}");
        var byBoth = await client.GetFromJsonAsync<List<SessionListItem>>(
            $"/api/projects/{Project}/sessions?environment={staging.Id}&version={ver.Id}");
        Assert.Equal(new ReplaySessionFilter("staging", "5.0.1"), app.Replays.LastListFilter);
        var all = await client.GetFromJsonAsync<List<SessionListItem>>($"/api/projects/{Project}/sessions");

        Assert.Equal(["s-staging", "s-staging-old"], byEnv!.Select(s => s.SessionId).Order());
        Assert.Equal("s-staging", Assert.Single(byBoth!).SessionId);
        Assert.Equal(4, all!.Count);
        Assert.Null(app.Replays.LastListFilter);
    }

    [Fact]
    public async Task A_sessions_version_is_matched_by_its_service_not_its_string_alone()
    {
        // TOBS-161: two Services share the version string 5.0.1. A session that stated its service matches only its
        // own Service's version, and one that stated none matches no version whose string is ambiguous.
        using var app = new ApiFactory();
        var other = Guid.NewGuid();
        app.Catalog.ServiceNames[Service] = "shop-web";
        app.Catalog.ServiceNames[other] = "admin-web";
        var shop = app.Catalog.AddVersion(Project, Service, "5.0.1", 1);
        var admin = app.Catalog.AddVersion(Project, other, "5.0.1", 1);
        var solo = app.Catalog.AddVersion(Project, Service, "6.0.0", 2);
        var t = DateTimeOffset.UtcNow;
        ReplaySession Session(string id, Dictionary<string, string> attrs) => new()
        {
            SessionId = id, ProjectId = Project, StartedAtUtc = t, LastEventAtUtc = t, Attributes = attrs,
        };
        await app.Replays.UpsertAsync(Session("s-shop", new() { ["service.name"] = "shop-web", ["service.version"] = "5.0.1" }));
        await app.Replays.UpsertAsync(Session("s-admin", new() { ["service.name"] = "admin-web", ["service.version"] = "5.0.1" }));
        await app.Replays.UpsertAsync(Session("s-unstated", new() { ["service.version"] = "5.0.1" }));
        await app.Replays.UpsertAsync(Session("s-unstated-6", new() { ["service.version"] = "6.0.0" }));
        await app.Replays.UpsertAsync(Session("s-shop-6", new() { ["service.name"] = "shop-web", ["service.version"] = "6.0.0" }));
        using var client = app.CreateAuthedClient();

        async Task<IEnumerable<string>> Ids(ServiceVersion v) =>
            (await client.GetFromJsonAsync<List<SessionListItem>>($"/api/projects/{Project}/sessions?version={v.Id}"))!
                .Select(s => s.SessionId).Order(StringComparer.Ordinal);

        Assert.Equal(["s-shop"], await Ids(shop));
        Assert.Equal(new ReplaySessionFilter(null, "5.0.1", "shop-web", UnstampedServiceMatches: false), app.Replays.LastListFilter);
        Assert.Equal(["s-admin"], await Ids(admin));
        // Only one Service has 6.0.0, so a session that did not state its Service is that Service's.
        Assert.Equal(["s-shop-6", "s-unstated-6"], await Ids(solo));
    }
}
