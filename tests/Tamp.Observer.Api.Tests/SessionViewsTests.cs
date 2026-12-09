using System.Net;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The session-replay read views (TOBS-30): the session list carries each session's Issue count (or "unknown"
/// when the tier cannot answer), and a session's detail resolves its correlated server errors to Issues in time
/// order. Composed against store doubles so the logic is pinned without a database.
/// </summary>
public sealed class SessionViewsTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private const string SessionA = "11111111-1111-1111-1111-111111111111";
    private const string SessionB = "22222222-2222-2222-2222-222222222222";

    [Fact]
    public async Task List_attaches_issue_counts_and_zero_for_sessions_without_errors()
    {
        var store = new SessionStoreDouble { Counts = new Dictionary<string, int> { [SessionA] = 2 } };

        var list = await SessionViews.ListAsync(Project, 50, new ReplayStoreDouble(), store, default);

        Assert.Equal(2, list.Count);
        Assert.Equal(2, list.Single(s => s.SessionId == SessionA).IssueCount);
        Assert.Equal(0, list.Single(s => s.SessionId == SessionB).IssueCount);
        Assert.Equal("strict", list.Single(s => s.SessionId == SessionA).Attributes["tamp.masking.level"]);
        Assert.Empty(list.Single(s => s.SessionId == SessionB).Attributes);
        Assert.Equal([SessionA, SessionB], store.AskedFor);
    }

    [Fact]
    public async Task List_reports_unknown_counts_when_the_tier_cannot_answer()
    {
        var list = await SessionViews.ListAsync(Project, 50, new ReplayStoreDouble(), new SessionStoreDouble(), default);

        Assert.All(list, s => Assert.Null(s.IssueCount));
    }

    [Fact]
    public async Task List_is_empty_without_asking_for_counts()
    {
        var store = new SessionStoreDouble();

        var list = await SessionViews.ListAsync(Project, 50, new ReplayStoreDouble(empty: true), store, default);

        Assert.Empty(list);
        Assert.Null(store.AskedFor);
    }

    [Fact]
    public async Task List_never_asks_the_store_for_more_than_the_cap()
    {
        // TOBS-176: an in-process caller past the endpoint's check is bounded too.
        var replays = new ReplayStoreDouble();

        await SessionViews.ListAsync(Project, int.MaxValue, replays, new SessionStoreDouble(), default);

        Assert.Equal(IReplaySessionStore.MaxListLimit, replays.AskedLimit);
    }

    [Fact]
    public async Task Detail_is_null_for_an_unknown_session()
    {
        var view = await SessionViews.DetailAsync(
            Project, "nope", new ReplayStoreDouble(), new SessionStoreDouble(), new IssueStoreDouble(), default);

        Assert.Null(view);
    }

    [Fact]
    public async Task Detail_resolves_errors_to_issues_in_time_order()
    {
        var issueId = Guid.NewGuid();
        var issues = new IssueStoreDouble(new Issue
        {
            Id = issueId, ProjectId = Project, Fingerprint = "fp-1", Title = "Boom", ErrorType = "NullReference",
            ShortId = 1042,
        });
        var store = new SessionStoreDouble
        {
            Occurrences =
            [
                new IssueOccurrence("log", 3_000, null, null, SessionA, Guid.Empty, "fp-unknown"),
                new IssueOccurrence("span", 1_000, "trace-1", "span-1", SessionA, Guid.Empty, "fp-1"),
                new IssueOccurrence("span", 2_000, "trace-2", "span-2", SessionA, Guid.Empty, "fp-1"),
                new IssueOccurrence("log", 4_000, null, null, SessionA, Guid.Empty, null),
            ],
        };

        var view = await SessionViews.DetailAsync(Project, SessionA, new ReplayStoreDouble(), store, issues, default);

        Assert.NotNull(view);
        Assert.Equal(SessionA, view!.SessionId);
        Assert.Equal(3, view.ChunkCount);
        Assert.Equal("off", view.Attributes[ReplaySessionAttributes.Identity]); // stated attributes reach the read path
        Assert.Equal([1_000L, 2_000L, 3_000L, 4_000L], view.ServerErrors.Select(e => e.AtUnixNano));
        Assert.Equal(issueId, view.ServerErrors[0].IssueId);
        Assert.Equal("NullReference", view.ServerErrors[0].ErrorType);
        Assert.Equal(1042, view.ServerErrors[0].IssueShortId); // the overlay pill's ISS-1042 (TOBS-65)
        Assert.Equal("trace-1", view.ServerErrors[0].TraceId);
        Assert.Null(view.ServerErrors[2].IssueId); // fingerprint with no Issue (yet)
        Assert.Null(view.ServerErrors[2].IssueShortId);
        Assert.Null(view.ServerErrors[3].ErrorType);
        Assert.Equal(1, issues.LookupsFor("fp-1")); // resolved once, reused
        Assert.Equal(SessionViews.MaxServerErrors, store.AskedLimit);
    }

    [Fact]
    public async Task Detail_falls_back_to_the_issue_title_when_it_has_no_error_type()
    {
        var issues = new IssueStoreDouble(new Issue { Id = Guid.NewGuid(), ProjectId = Project, Fingerprint = "fp", Title = "Timeout" });
        var store = new SessionStoreDouble
        {
            Occurrences = [new IssueOccurrence("span", 1, "t", "s", SessionA, Guid.Empty, "fp")],
        };

        var view = await SessionViews.DetailAsync(Project, SessionA, new ReplayStoreDouble(), store, issues, default);

        Assert.Equal("Timeout", view!.ServerErrors.Single().ErrorType);
    }

    [Fact]
    public async Task Session_routes_require_authentication()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var detail = await client.GetAsync($"/api/projects/{Project}/sessions/{SessionA}");
        var list = await client.GetAsync($"/api/projects/{Project}/sessions");

        Assert.Equal(HttpStatusCode.Unauthorized, detail.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
    }

    [Fact]
    public async Task Session_detail_is_forbidden_when_not_admitted()
    {
        using var app = new ApiFactory(allowlisted: false);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "stranger");

        var response = await client.GetAsync($"/api/projects/{Project}/sessions/{SessionA}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private sealed class ReplayStoreDouble(bool empty = false) : IReplaySessionStore
    {
        private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        public Task UpsertAsync(ReplaySession session, CancellationToken ct = default) => Task.CompletedTask;

        public Task<ReplaySession> AdvanceAsync(
            Guid projectId, string sessionId, Func<ReplaySession?, ReplaySession> advance, CancellationToken ct = default) =>
            throw new InvalidOperationException();

        public Task<ReplaySession?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
            Task.FromResult(sessionId == SessionA
                ? new ReplaySession
                {
                    SessionId = SessionA, ProjectId = projectId, StartedAtUtc = T0, LastEventAtUtc = T0.AddMinutes(3),
                    ChunkCount = 3, EventCount = 214, PayloadBytes = 4096,
                    Attributes = new Dictionary<string, string> { ["tamp.identity.mode"] = "off" },
                }
                : null);

        public int? AskedLimit { get; private set; }

        public Task<IReadOnlyList<ReplaySessionSummary>> ListAsync(Guid projectId, int limit = 50, ReplaySessionFilter? filter = null, CancellationToken ct = default)
        {
            AskedLimit = limit;
            return Task.FromResult<IReadOnlyList<ReplaySessionSummary>>(empty
                ? []
                :
                [
                    new ReplaySessionSummary(SessionA, T0, T0.AddMinutes(3), 214, 4096, "/start", "UA", 3,
                        new Dictionary<string, string> { ["tamp.masking.level"] = "strict" }),
                    new ReplaySessionSummary(SessionB, T0, T0.AddMinutes(1), 10, 512, null, null),
                ]);
        }
    }

    private sealed class SessionStoreDouble : IObservabilityStore
    {
        public IReadOnlyDictionary<string, int>? Counts { get; init; }
        public IReadOnlyList<IssueOccurrence> Occurrences { get; init; } = [];
        public List<string>? AskedFor { get; private set; }
        public int AskedLimit { get; private set; }

        public Task<IReadOnlyList<IssueOccurrence>> GetOccurrencesBySessionAsync(Guid projectId, string sessionId, int limit = 100, CancellationToken ct = default)
        {
            AskedLimit = limit;
            return Task.FromResult(Occurrences);
        }

        public Task<long?> GetIssueSessionCountAsync(Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, int>?> GetSessionIssueCountsAsync(Guid projectId, IReadOnlyCollection<string> sessionIds, CancellationToken ct = default)
        {
            AskedFor = [.. sessionIds];
            return Task.FromResult(Counts);
        }

        public Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TraceView> GetTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LogTailPage> TailLogsAsync(LogTailQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(Guid projectId, TimeWindow window, int buckets, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, long>> GetEnvironmentFingerprintCountsAsync(Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>?> GetExceptionStacktracesAsync(Guid projectId, Guid versionId, int limit = 200, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class IssueStoreDouble(params Issue[] known) : IIssueStore
    {
        private readonly Dictionary<string, int> _lookups = [];

        public int LookupsFor(string fingerprint) => _lookups.GetValueOrDefault(fingerprint);

        public Task<IReadOnlyList<Issue>> QueryAsync(IssueFilter filter, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<Issue?> GetByFingerprintAsync(Guid projectId, string fingerprint, CancellationToken ct = default)
        {
            _lookups[fingerprint] = LookupsFor(fingerprint) + 1;
            return Task.FromResult(known.FirstOrDefault(i => i.Fingerprint == fingerprint));
        }

        public Task<IReadOnlyList<Issue>> ListAsync(Guid projectId, IssueStatus? status = null, Guid? serviceId = null, int limit = 100, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Issue>>([]);

        public Task<Issue?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default) => Task.FromResult<Issue?>(null);

        public Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(Guid projectId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(IssueFilter filter, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> SetStatusAsync(Guid projectId, Guid issueId, IssueStatus status, long? resolvedInVersionSequence = null, CancellationToken ct = default) =>
            Task.FromResult(false);
    }
}
