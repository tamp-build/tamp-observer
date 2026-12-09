using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// Fast-lane tests for the issue triage surface (TOBS-26) over the real pipeline: the Editor gate on every
/// mutation, the outcome-to-status mapping, Area-name validation, and the shape of the views a bulk caller loops
/// over. Persistence itself is proven against Postgres in IssueTriageStoreTests.
/// </summary>
public sealed class IssueTriageApiTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly Guid KnownIssue = Guid.NewGuid();

    [Fact]
    public async Task Viewer_reads_triage_but_cannot_change_it()
    {
        using var app = new TriageApiFactory(Role.Viewer);
        using var client = Client(app);

        var view = await client.GetFromJsonAsync<IssueTriageView>($"/api/projects/{Project}/issues/{KnownIssue}/triage");
        Assert.Equal(KnownIssue, view!.IssueId);
        Assert.Null(view.AssigneeEmail);
        Assert.Empty(view.Areas);
        Assert.Null(view.UpdatedAtUtc);

        var area = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(
            $"/api/projects/{Project}/issues/{KnownIssue}/assignee", new AssignIssueRequest("dev@example.com"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsync(
            $"/api/projects/{Project}/issues/{KnownIssue}/areas/{area}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync(
            $"/api/projects/{Project}/issues/{KnownIssue}/areas/{area}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(
            $"/api/projects/{Project}/areas", new CreateAreaRequest("billing"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/projects/{Project}/assignees")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/projects/{Project}/areas")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/projects/{Project}/issues/triage")).StatusCode);
    }

    [Fact]
    public async Task Editor_assigns_tags_and_untags()
    {
        using var app = new TriageApiFactory(Role.Editor);
        using var client = Client(app);

        var area = await (await client.PostAsJsonAsync($"/api/projects/{Project}/areas", new CreateAreaRequest(" Billing ")))
            .Content.ReadFromJsonAsync<AreaView>();
        Assert.Equal("billing", area!.Name);

        var assigned = await (await client.PutAsJsonAsync(
                $"/api/projects/{Project}/issues/{KnownIssue}/assignee", new AssignIssueRequest("dev@example.com")))
            .Content.ReadFromJsonAsync<IssueTriageView>();
        Assert.Equal("dev@example.com", assigned!.AssigneeEmail);

        var tagged = await (await client.PutAsync($"/api/projects/{Project}/issues/{KnownIssue}/areas/{area.Id}", null))
            .Content.ReadFromJsonAsync<IssueTriageView>();
        Assert.Equal([new AreaView(area.Id, "billing")], tagged!.Areas);
        Assert.Equal("editor@test.local", tagged.UpdatedBy);

        var listed = await client.GetFromJsonAsync<List<IssueTriageView>>($"/api/projects/{Project}/issues/triage");
        Assert.Equal(KnownIssue, Assert.Single(listed!).IssueId);

        var untagged = await (await client.DeleteAsync($"/api/projects/{Project}/issues/{KnownIssue}/areas/{area.Id}"))
            .Content.ReadFromJsonAsync<IssueTriageView>();
        Assert.Empty(untagged!.Areas);

        // A blank email unassigns.
        var cleared = await (await client.PutAsJsonAsync(
                $"/api/projects/{Project}/issues/{KnownIssue}/assignee", new AssignIssueRequest("  ")))
            .Content.ReadFromJsonAsync<IssueTriageView>();
        Assert.Null(cleared!.AssigneeEmail);
    }

    [Fact]
    public async Task Outcomes_map_to_status_codes()
    {
        using var app = new TriageApiFactory(Role.Editor);
        using var client = Client(app);

        var stranger = await client.PutAsJsonAsync(
            $"/api/projects/{Project}/issues/{KnownIssue}/assignee", new AssignIssueRequest("stranger@example.com"));
        Assert.Equal(HttpStatusCode.BadRequest, stranger.StatusCode);
        // A validation problem keyed by the request field that named the assignee (TOBS-160).
        Assert.Equal(new Dictionary<string, string[]> { ["email"] = [IssueTriageEndpoints.UnknownAssignee] }, await ErrorsAsync(stranger));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(
            $"/api/projects/{Project}/issues/{Guid.NewGuid()}/assignee", new AssignIssueRequest(null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync(
            $"/api/projects/{Project}/issues/{KnownIssue}/areas/{Guid.NewGuid()}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(
            $"/api/projects/{Project}/issues/{Guid.NewGuid()}/triage")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(
            $"/api/projects/{Project}/issues/{Guid.NewGuid()}/environments?start=0&end=10")).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("semi;colon")]
    public async Task Invalid_area_names_are_rejected(string name)
    {
        using var app = new TriageApiFactory(Role.Editor);
        using var client = Client(app);

        var response = await client.PostAsJsonAsync($"/api/projects/{Project}/areas", new CreateAreaRequest(name));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        // A validation problem keyed by the request field (TOBS-160), and nothing was added.
        Assert.Equal(new Dictionary<string, string[]> { ["name"] = [IssueTriageEndpoints.AreaNameRule] }, await ErrorsAsync(response));
        Assert.Empty((await client.GetFromJsonAsync<List<AreaView>>($"/api/projects/{Project}/areas"))!);
    }

    [Fact]
    public async Task Area_name_and_assignee_refusals_are_documented_as_validation_problems()
    {
        using var app = new TriageApiFactory(Role.Viewer);
        using var client = Client(app);

        using var doc = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var paths = doc.RootElement.GetProperty("paths");

        foreach (var (path, verb) in new[]
                 {
                     ("/api/projects/{projectId}/areas", "post"),
                     ("/api/projects/{projectId}/issues/{issueId}/assignee", "put"),
                 })
        {
            var content = paths.GetProperty(path).GetProperty(verb).GetProperty("responses").GetProperty("400").GetProperty("content");
            Assert.True(content.TryGetProperty("application/problem+json", out _), $"{verb} {path}");
        }
    }

    /// <summary>The errors of a 400 validation problem, by key.</summary>
    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;
    }

    [Fact]
    public async Task Assignees_are_the_admitted_identities_sorted()
    {
        using var app = new TriageApiFactory(Role.Editor);
        using var client = Client(app);

        var list = await client.GetFromJsonAsync<List<AssigneeView>>($"/api/projects/{Project}/assignees");

        Assert.Equal(["dev@example.com", "lead@example.com"], list!.Select(a => a.Email));
    }

    [Fact]
    public async Task Environment_breakdown_comes_from_the_read_store()
    {
        using var app = new TriageApiFactory(Role.Viewer);
        using var client = Client(app);

        var counts = await client.GetFromJsonAsync<List<EnvironmentCount>>(
            $"/api/projects/{Project}/issues/{KnownIssue}/environments?start=0&end=10");

        Assert.Equal(TriageApiFactory.Breakdown, counts);
    }

    [Fact]
    public async Task Versions_carry_their_first_seen_time()
    {
        // The deploy marker on the occurrences chart reads it; the contract has to expose it.
        using var app = new TriageApiFactory(Role.Viewer);
        using var client = Client(app);

        using var doc = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var props = doc.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("VersionSummary").GetProperty("properties");

        Assert.True(props.TryGetProperty("firstSeenAtUtc", out _));
    }

    [Fact]
    public void View_drops_area_ids_with_no_area_behind_them()
    {
        var known = Guid.NewGuid();
        var triage = new IssueTriage { Id = KnownIssue, ProjectId = Project, AreaIds = [Guid.NewGuid(), known] };

        var view = IssueTriageEndpoints.ToView(KnownIssue, triage, new Dictionary<Guid, string> { [known] = "auth" });

        Assert.Equal([new AreaView(known, "auth")], view.Areas);
    }

    private static HttpClient Client(TriageApiFactory app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, app.Role.ToString().ToLowerInvariant());
        return client;
    }

    /// <summary>The real pipeline with the triage-facing stores replaced by in-memory doubles.</summary>
    internal sealed class TriageApiFactory(Role role) : WebApplicationFactory<Program>
    {
        public static readonly IReadOnlyList<EnvironmentCount> Breakdown =
            [new EnvironmentCount(Guid.NewGuid(), 7), new EnvironmentCount(null, 2)];

        public Role Role { get; } = role;

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseSetting(HealthWatchSettings.EnabledKey, "0"); // TOBS-131: no background database work
            builder.UseSetting(ObserverSchemaStartup.EnabledKey, "0"); // TOBS-152: no schema apply either
            builder.UseSetting(ReplayRetentionSettings.EnabledKey, "0");
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                services.AddSingleton<Marten.IDocumentStore>(_ => Storage.Postgres.ObserverStore.For(ApiFactory.UnreachableDb));
                services.AddSingleton<IObservabilityStore>(new BreakdownStore(Breakdown));
                services.AddSingleton<IAllowedIdentityStore>(new Admitted(Role));
                services.AddSingleton<IIssueStore>(new OneIssueStore());
                services.AddSingleton<IIssueTriageStore>(new InMemoryTriageStore());
                services.AddSingleton<IProjectDirectory>(new FakeProjectDirectory());
            });
        }
    }

    private sealed class BreakdownStore(IReadOnlyList<EnvironmentCount> breakdown) : IObservabilityStore
    {
        private readonly FakeObservabilityStore _inner = new();
        public Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(
            Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default) => Task.FromResult(breakdown);
        public Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default) => _inner.GetLatencyPercentilesAsync(query, ct);
        public Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default) => _inner.GetTopOperationsAsync(query, limit, ct);
        public Task<TraceView> GetTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) => _inner.GetTraceAsync(projectId, traceId, ct);
        public Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default) => _inner.GetLogsAsync(query, ct);
        public Task<LogTailPage> TailLogsAsync(LogTailQuery query, CancellationToken ct = default) => _inner.TailLogsAsync(query, ct);
        public Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default) => _inner.GetLatestOccurrenceAsync(projectId, fingerprint, ct);
        public Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default) => _inner.GetSpanSeriesAsync(query, buckets, ct);
        public Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(Guid projectId, TimeWindow window, int buckets, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => _inner.GetIssueSeriesAsync(projectId, window, buckets, environmentId, versionId, ct);
        public Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default) => _inner.GetLatestExceptionAsync(projectId, fingerprint, ct);
        public Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default) => _inner.GetLatestOccurrenceBySessionAsync(projectId, sessionId, ct);
        public Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) => _inner.GetLatestOccurrenceByTraceAsync(projectId, traceId, ct);
        public Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default) => _inner.GetOperationSeriesAsync(query, buckets, limit, ct);
        public Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default) => _inner.GetOperationIssuesAsync(query, ct);
        public Task<IReadOnlyDictionary<string, long>> GetEnvironmentFingerprintCountsAsync(Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default) => _inner.GetEnvironmentFingerprintCountsAsync(projectId, environmentIds, ct);
        public Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => _inner.GetLatestMetricsAsync(projectId, window, environmentId, versionId, ct);
        public Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => _inner.GetMetricSeriesAsync(projectId, name, window, buckets, serviceId, environmentId, versionId, ct);
        public Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default) => _inner.GetIngestHealthSeriesAsync(window, buckets, ct);
        public Task<IReadOnlyList<string>?> GetExceptionStacktracesAsync(Guid projectId, Guid versionId, int limit = 200, CancellationToken ct = default) => _inner.GetExceptionStacktracesAsync(projectId, versionId, limit, ct);
        public Task<IReadOnlyList<IssueOccurrence>> GetOccurrencesBySessionAsync(Guid projectId, string sessionId, int limit = 100, CancellationToken ct = default) => _inner.GetOccurrencesBySessionAsync(projectId, sessionId, limit, ct);
        public Task<long?> GetIssueSessionCountAsync(Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => _inner.GetIssueSessionCountAsync(projectId, window, environmentId, versionId, ct);
        public Task<IReadOnlyDictionary<string, int>?> GetSessionIssueCountsAsync(Guid projectId, IReadOnlyCollection<string> sessionIds, CancellationToken ct = default) => _inner.GetSessionIssueCountsAsync(projectId, sessionIds, ct);
    }

    /// <summary>Every caller is admitted with the factory's role; two identities are on the list.</summary>
    private sealed class Admitted(Role role) : IAllowedIdentityStore
    {
        public Task<AllowedIdentity?> FindAsync(string email, CancellationToken ct = default) =>
            Task.FromResult<AllowedIdentity?>(new AllowedIdentity { Email = email, Role = role });
        public Task AddAsync(string email, Role r, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<AllowedIdentity>> ListAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AllowedIdentity>>(
                [new AllowedIdentity { Email = "lead@example.com" }, new AllowedIdentity { Email = "dev@example.com" }]);
    }

    private sealed class OneIssueStore : IIssueStore
    {
        private static readonly Issue Known = new() { Id = KnownIssue, ProjectId = Project, Fingerprint = "fp", Title = "boom" };
        public Task<IReadOnlyList<Issue>> ListAsync(Guid projectId, IssueStatus? status = null, Guid? serviceId = null, int limit = 100, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Issue>>([Known]);
        public Task<IReadOnlyList<Issue>> QueryAsync(IssueFilter filter, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Issue>>(filter.ProjectId == Project ? [Known] : []);
        public Task<Issue?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default) =>
            Task.FromResult(projectId == Project && issueId == KnownIssue ? Known : null);
        public Task<Issue?> GetByFingerprintAsync(Guid projectId, string fingerprint, CancellationToken ct = default) =>
            Task.FromResult<Issue?>(null);
        public Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(Guid projectId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(IssueFilter filter, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> SetStatusAsync(Guid projectId, Guid issueId, IssueStatus status, long? resolvedInVersionSequence = null, CancellationToken ct = default) =>
            Task.FromResult(false);
    }

    /// <summary>A minimal in-memory triage store with the real store's validation rules.</summary>
    private sealed class InMemoryTriageStore : IIssueTriageStore
    {
        private static readonly string[] AdmittedEmails = ["dev@example.com", "lead@example.com"];
        private readonly Dictionary<Guid, IssueTriage> _triage = [];
        private readonly List<Area> _areas = [];

        public Task<IssueTriage?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default) =>
            Task.FromResult(_triage.GetValueOrDefault(issueId));

        public Task<IReadOnlyList<IssueTriage>> ListAsync(Guid projectId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<IssueTriage>>(_triage.Values.Where(t => t.ProjectId == projectId).ToList());

        public Task<TriageResult> AssignAsync(Guid projectId, Guid issueId, string? assigneeEmail, string? actor, CancellationToken ct = default)
        {
            if (issueId != KnownIssue)
                return Task.FromResult(TriageResult.Of(TriageOutcome.IssueNotFound));
            if (assigneeEmail is not null && !AdmittedEmails.Contains(assigneeEmail))
                return Task.FromResult(TriageResult.Of(TriageOutcome.UnknownAssignee));
            return Mutate(projectId, issueId, actor, t => t.AssigneeEmail = assigneeEmail);
        }

        public Task<TriageResult> AddAreaAsync(Guid projectId, Guid issueId, Guid areaId, string? actor, CancellationToken ct = default)
        {
            if (issueId != KnownIssue)
                return Task.FromResult(TriageResult.Of(TriageOutcome.IssueNotFound));
            if (!_areas.Any(a => a.Id == areaId))
                return Task.FromResult(TriageResult.Of(TriageOutcome.UnknownArea));
            return Mutate(projectId, issueId, actor, t => { if (!t.AreaIds.Contains(areaId)) t.AreaIds.Add(areaId); });
        }

        public Task<TriageResult> RemoveAreaAsync(Guid projectId, Guid issueId, Guid areaId, string? actor, CancellationToken ct = default) =>
            issueId != KnownIssue
                ? Task.FromResult(TriageResult.Of(TriageOutcome.IssueNotFound))
                : Mutate(projectId, issueId, actor, t => t.AreaIds.Remove(areaId));

        public Task<IReadOnlyList<Area>> ListAreasAsync(Guid projectId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Area>>(_areas.Where(a => a.ProjectId == projectId).ToList());

        public Task<Area> EnsureAreaAsync(Guid projectId, string normalizedName, CancellationToken ct = default)
        {
            var area = _areas.FirstOrDefault(a => a.ProjectId == projectId && a.Name == normalizedName);
            if (area is null)
                _areas.Add(area = new Area { Id = Guid.NewGuid(), ProjectId = projectId, Name = normalizedName });
            return Task.FromResult(area);
        }

        private Task<TriageResult> Mutate(Guid projectId, Guid issueId, string? actor, Action<IssueTriage> apply)
        {
            if (!_triage.TryGetValue(issueId, out var t))
                _triage[issueId] = t = new IssueTriage { Id = issueId, ProjectId = projectId };
            apply(t);
            t.UpdatedAtUtc = DateTimeOffset.UtcNow;
            t.UpdatedBy = actor;
            return Task.FromResult(new TriageResult(TriageOutcome.Ok, t));
        }
    }
}
