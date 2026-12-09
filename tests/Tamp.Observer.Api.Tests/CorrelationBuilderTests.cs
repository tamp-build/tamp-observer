using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// CorrelationBuilder is the walk behind the issue, trace and session correlation cards (ADR 0014): from one
/// occurrence it summarises the trace, the logs on that trace and the session replay. Every part degrades to
/// null rather than failing, so a regression shows up as a card that quietly says "nothing correlated" or a
/// trace summary with the wrong root or duration. These pin the walk against in-memory stores.
/// </summary>
public sealed class CorrelationBuilderTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly Guid Issue = Guid.NewGuid();
    private static readonly Guid SvcA = Guid.NewGuid();
    private static readonly Guid SvcB = Guid.NewGuid();

    private static IssueOccurrence Occ(string? traceId = "trace-1", string? sessionId = "sess-1") =>
        new("exception", 1_700_000_000_000_000_000, traceId, "span-9", sessionId, SvcA, "fp");

    private static IngestedSpan Span(string name, long start, long end, Guid svc, int status = 0) => new()
    {
        TraceId = "trace-1", SpanId = name, Name = name, ReceiptId = "r",
        StartUnixNano = start, EndUnixNano = end, DurationNano = end - start, ServiceId = svc, StatusCode = status,
    };

    private static IngestedLog Log(int severity, string? body) => new()
    {
        ReceiptId = "r", TraceId = "trace-1", SeverityNumber = severity, Body = body,
    };

    private static Task<CorrelationView> Build(IssueOccurrence? occ, TraceStore store, SessionStore replays) =>
        CorrelationBuilder.BuildAsync(Project, occ, Issue, "InvalidOperationException", null, store, replays, CancellationToken.None);

    // ---- empty cases ----

    [Fact]
    public async Task No_occurrence_yields_only_the_issue_identity_and_touches_no_store()
    {
        var store = new TraceStore();
        var replays = new SessionStore();

        var view = await Build(null, store, replays);

        Assert.Equal(new CorrelationView(Issue, "InvalidOperationException", null, null, null, null, null, null, null), view);
        Assert.Empty(store.Queried);
        Assert.Empty(replays.Queried);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task An_occurrence_without_a_trace_id_does_not_query_traces(string? traceId)
    {
        var store = new TraceStore();

        var view = await Build(Occ(traceId: traceId, sessionId: null), store, new SessionStore());

        Assert.Null(view.Trace);
        Assert.Null(view.Logs);
        Assert.Empty(store.Queried);
    }

    [Fact]
    public async Task A_trace_id_with_no_stored_spans_or_logs_yields_no_summaries_but_keeps_the_ids()
    {
        // The trace may have aged out of retention while the issue lives on.
        var view = await Build(Occ(sessionId: null), new TraceStore(), new SessionStore());

        Assert.Null(view.Trace);
        Assert.Null(view.Logs);
        Assert.Equal("trace-1", view.TraceId);
        Assert.Equal("span-9", view.SpanId);
        Assert.Equal(1_700_000_000_000_000_000, view.AtUnixNano);
    }

    // ---- trace id correlation ----

    [Fact]
    public async Task The_trace_is_looked_up_in_the_issues_project()
    {
        var store = new TraceStore();

        await Build(Occ(), store, new SessionStore());

        Assert.Equal([(Project, "trace-1")], store.Queried);
    }

    [Fact]
    public async Task The_trace_summary_uses_the_earliest_span_as_root_and_the_full_wall_clock_extent()
    {
        // Spans arrive in no particular order, and the longest-running span is not the one that ends last.
        var store = new TraceStore(spans:
        [
            Span("db.query", start: 150, end: 400, SvcB),
            Span("GET /checkout", start: 100, end: 300, SvcA),
            Span("cache.get", start: 120, end: 130, SvcA, status: 2),
            Span("render", start: 200, end: 500, SvcB, status: 1), // 1 is OK, not an error
        ]);

        var trace = (await Build(Occ(), store, new SessionStore())).Trace!;

        Assert.Equal(new TraceSummary("GET /checkout", DurationNano: 400, SpanCount: 4, ServiceCount: 2, ErrorSpanCount: 1), trace);
    }

    [Fact]
    public async Task Logs_on_the_trace_are_counted_by_severity_band()
    {
        var store = new TraceStore(logs:
        [
            Log(9, "info"),
            Log(13, "warn low"),
            Log(16, "warn high"),
            Log(17, "error"),
            Log(21, "fatal"),
        ]);

        var logs = (await Build(Occ(), store, new SessionStore())).Logs!;

        Assert.Equal(5, logs.Total);
        Assert.Equal(2, logs.ErrorCount); // 17 and above
        Assert.Equal(2, logs.WarnCount);  // 13 to 16
    }

    [Fact]
    public async Task The_top_message_is_the_first_error_with_a_body()
    {
        var store = new TraceStore(logs: [Log(9, "starting"), Log(17, ""), Log(17, "payment declined"), Log(21, "later")]);

        var logs = (await Build(Occ(), store, new SessionStore())).Logs!;

        Assert.Equal("payment declined", logs.TopMessage);
    }

    [Fact]
    public async Task Without_an_error_body_the_top_message_falls_back_to_the_first_non_empty_log()
    {
        var store = new TraceStore(logs: [Log(17, null), Log(9, ""), Log(9, "starting"), Log(13, "slow")]);

        var logs = (await Build(Occ(), store, new SessionStore())).Logs!;

        Assert.Equal("starting", logs.TopMessage);
    }

    [Fact]
    public async Task Logs_with_no_bodies_still_count_but_have_no_top_message()
    {
        var store = new TraceStore(logs: [Log(17, null), Log(9, "")]);

        var logs = (await Build(Occ(), store, new SessionStore())).Logs!;

        Assert.Equal(new LogsOnTrace(2, 1, 0, null), logs);
    }

    [Fact]
    public async Task Logs_are_summarised_even_when_the_trace_has_no_spans()
    {
        var store = new TraceStore(logs: [Log(17, "boom")]);

        var view = await Build(Occ(), store, new SessionStore());

        Assert.Null(view.Trace);
        Assert.Equal("boom", view.Logs!.TopMessage);
    }

    // ---- session id correlation ----

    [Fact]
    public async Task A_recorded_session_links_to_its_replay_with_the_event_count()
    {
        var replays = new SessionStore(new ReplaySession { SessionId = "sess-1", ProjectId = Project, EventCount = 312 });

        var view = await Build(Occ(), new TraceStore(), replays);

        Assert.Equal(new ReplayLink("sess-1", Available: true, EventCount: 312), view.Replay);
        Assert.Equal([(Project, "sess-1")], replays.Queried);
    }

    [Fact]
    public async Task A_session_with_no_recording_still_gets_a_link_marked_unavailable()
    {
        // The card shows "session seen, no replay" rather than hiding that the error came from a session.
        var view = await Build(Occ(), new TraceStore(), new SessionStore());

        Assert.Equal(new ReplayLink("sess-1", Available: false, EventCount: 0), view.Replay);
        Assert.Equal("sess-1", view.SessionId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task No_session_id_means_no_replay_link_and_no_lookup(string? sessionId)
    {
        var replays = new SessionStore();

        var view = await Build(Occ(sessionId: sessionId), new TraceStore(), replays);

        Assert.Null(view.Replay);
        Assert.Empty(replays.Queried);
    }

    [Fact]
    public async Task A_session_anchored_walk_with_no_error_still_renders_the_replay_card()
    {
        // The session endpoint synthesises an occurrence with only the session id when no error matched.
        var anchor = new IssueOccurrence("session", 0, null, null, "sess-1", Guid.Empty, null);
        var replays = new SessionStore(new ReplaySession { SessionId = "sess-1", ProjectId = Project, EventCount = 5 });

        var view = await CorrelationBuilder.BuildAsync(Project, anchor, null, null, null, new TraceStore(), replays, CancellationToken.None);

        Assert.Null(view.IssueId);
        Assert.Null(view.Trace);
        Assert.True(view.Replay!.Available);
    }

    [Fact]
    public async Task An_anchor_with_no_error_says_so_and_an_occurrence_or_issue_has_one()
    {
        // TOBS-147: the walk drew an "Error / No issue linked" step for a session that had no error.
        var replays = new SessionStore(new ReplaySession { SessionId = "sess-1", ProjectId = Project, EventCount = 5 });

        var anchored = await CorrelationBuilder.BuildAsync(
            Project, CorrelationBuilder.Anchor(sessionId: "sess-1"), null, null, null, new TraceStore(), replays, CancellationToken.None,
            hasError: false);
        var occurrence = await CorrelationBuilder.BuildAsync(
            Project, new IssueOccurrence("log", 7, null, null, "sess-1", Guid.Empty, null), null, null, null, new TraceStore(), replays,
            CancellationToken.None);
        var issueOnly = await CorrelationBuilder.BuildAsync(
            Project, null, Issue, "Boom", null, new TraceStore(), replays, CancellationToken.None);

        Assert.Equal((false, (long?)null, "sess-1"), (anchored.HasError, anchored.AtUnixNano, anchored.SessionId));
        Assert.True(anchored.Replay!.Available);
        Assert.Equal((true, (long?)7), (occurrence.HasError, occurrence.AtUnixNano));
        Assert.True(issueOnly.HasError);
        Assert.Equal(("trace", "t-1"), (CorrelationBuilder.Anchor(traceId: "t-1").Source, CorrelationBuilder.Anchor(traceId: "t-1").TraceId));
    }

    // ---- in-memory stores ----

    /// <summary>Serves one canned trace and records each lookup; anything else the walk must not call.</summary>
    private sealed class TraceStore(IReadOnlyList<IngestedSpan>? spans = null, IReadOnlyList<IngestedLog>? logs = null)
        : IObservabilityStore
    {
        public List<(Guid, string)> Queried { get; } = [];

        public Task<TraceView> GetTraceAsync(Guid projectId, string traceId, CancellationToken ct = default)
        {
            Queried.Add((projectId, traceId));
            return Task.FromResult(new TraceView(spans ?? [], logs ?? []));
        }

        public Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default) => throw Unexpected();
        public Task<LogTailPage> TailLogsAsync(LogTailQuery query, CancellationToken ct = default) => throw Unexpected();
        public Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(Guid projectId, TimeWindow window, int buckets, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw Unexpected();
        public Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default) => throw Unexpected();
        public Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default) => throw Unexpected();
        public Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyDictionary<string, long>> GetEnvironmentFingerprintCountsAsync(Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<string>?> GetExceptionStacktracesAsync(Guid projectId, Guid versionId, int limit = 200, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyList<IssueOccurrence>> GetOccurrencesBySessionAsync(Guid projectId, string sessionId, int limit = 100, CancellationToken ct = default) => throw Unexpected();
        public Task<long?> GetIssueSessionCountAsync(Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw Unexpected();
        public Task<IReadOnlyDictionary<string, int>?> GetSessionIssueCountsAsync(Guid projectId, IReadOnlyCollection<string> sessionIds, CancellationToken ct = default) => throw Unexpected();

        private static InvalidOperationException Unexpected() => new("CorrelationBuilder should only read the trace.");
    }

    /// <summary>Holds at most one recorded session and records each lookup.</summary>
    private sealed class SessionStore(ReplaySession? session = null) : IReplaySessionStore
    {
        public List<(Guid, string)> Queried { get; } = [];

        public Task<ReplaySession?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default)
        {
            Queried.Add((projectId, sessionId));
            return Task.FromResult(session is not null && session.ProjectId == projectId && session.SessionId == sessionId ? session : null);
        }

        public Task UpsertAsync(ReplaySession session, CancellationToken ct = default) => throw new InvalidOperationException();
        public Task<ReplaySession> AdvanceAsync(Guid projectId, string sessionId, Func<ReplaySession?, ReplaySession> advance, CancellationToken ct = default) => throw new InvalidOperationException();
        public Task<IReadOnlyList<ReplaySessionSummary>> ListAsync(Guid projectId, int limit = 50, ReplaySessionFilter? filter = null, CancellationToken ct = default) => throw new InvalidOperationException();
    }
}
