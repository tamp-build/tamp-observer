using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>The Overview's derived reads (TOBS-32): top issue per operation and the Releases rail.</summary>
public sealed class OverviewReadsTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly Guid Svc = Guid.NewGuid();
    private static readonly DateTimeOffset Deploy = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A store whose span series answers from a function of the requested window, and whose operation
    /// issues are canned.</summary>
    private sealed class StubStore(
        Func<SpanQuery, (long Count, long Errors)> rate, IReadOnlyList<OperationIssue>? opIssues = null) : IObservabilityStore
    {
        public List<SpanQuery> SeriesQueries { get; } = [];

        public Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default)
        {
            SeriesQueries.Add(query);
            var (c, e) = rate(query);
            return Task.FromResult<IReadOnlyList<SeriesBucket>>([new SeriesBucket(query.Window.StartUnixNano, c, e)]);
        }

        public Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default) =>
            Task.FromResult(opIssues ?? []);

        public Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TraceView> GetTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LogTailPage> TailLogsAsync(LogTailQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(Guid projectId, TimeWindow window, int buckets, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, long>> GetEnvironmentFingerprintCountsAsync(Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>?> GetExceptionStacktracesAsync(Guid projectId, Guid versionId, int limit = 200, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<IssueOccurrence>> GetOccurrencesBySessionAsync(Guid projectId, string sessionId, int limit = 100, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<long?> GetIssueSessionCountAsync(Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, int>?> GetSessionIssueCountsAsync(Guid projectId, IReadOnlyCollection<string> sessionIds, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class IssuesByFingerprint(params Issue[] issues) : IIssueStore
    {
        public Task<IReadOnlyList<Issue>> QueryAsync(IssueFilter filter, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Issue>>(issues.Where(i => filter.Fingerprints!.Contains(i.Fingerprint)).ToList());

        public Task<IReadOnlyList<Issue>> ListAsync(Guid projectId, IssueStatus? status = null, Guid? serviceId = null, int limit = 100, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Issue?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Issue?> GetByFingerprintAsync(Guid projectId, string fingerprint, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(Guid projectId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(IssueFilter filter, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> SetStatusAsync(Guid projectId, Guid issueId, IssueStatus status, long? resolvedInVersionSequence = null, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static long Nanos(DateTimeOffset t) => (t - DateTimeOffset.UnixEpoch).Ticks * 100;

    private static Issue NewIssue(string fp, IssueStatus status = IssueStatus.Unresolved, long first = 1, long? resolvedIn = null, long[]? affected = null) => new()
    {
        Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Svc, Fingerprint = fp, Title = "t-" + fp, ErrorType = "E",
        Status = status, FirstSeenVersionSequence = first, LastSeenVersionSequence = affected is { Length: > 0 } ? affected.Max() : first,
        ResolvedInVersionSequence = resolvedIn, AffectedVersionSequences = [.. affected ?? []],
    };

    [Fact]
    public void Top_per_operation_picks_the_most_frequent_fingerprint_with_a_stable_tie_break()
    {
        var top = OperationIssue.TopPerOperation(
        [
            ("GET /a", "fp2", 3), ("GET /a", "fp1", 2), ("GET /a", "fp1", 2),
            ("GET /b", "fpz", 1), ("GET /b", "fpy", 1),
        ]);

        Assert.Equal(2, top.Count);
        Assert.Equal(new OperationIssue("GET /a", "fp1", 4), top[0]);
        Assert.Equal(new OperationIssue("GET /b", "fpy", 1), top[1]);
    }

    [Fact]
    public async Task Top_issue_per_operation_joins_issues_and_drops_dangling_fingerprints()
    {
        var known = NewIssue("fp1", IssueStatus.Regressed);
        var store = new StubStore(_ => (0, 0), [new OperationIssue("GET /a", "fp1", 7), new OperationIssue("GET /b", "gone", 2)]);

        var rows = await OverviewReads.TopIssuePerOperationAsync(
            new SpanQuery(Project, new TimeWindow(0, 10)), store, new IssuesByFingerprint(known));

        var row = Assert.Single(rows);
        Assert.Equal("GET /a", row.Operation);
        Assert.Equal(known.Id, row.IssueId);
        Assert.Equal(IssueStatus.Regressed, row.Status);
        Assert.Equal(7, row.Count);
    }

    /// <summary>TOBS-98: the Overview's top-issue cell links by the Issue's short number, so the row carries it; an
    /// Issue with no number yet carries null and the cell links by id.</summary>
    [Fact]
    public async Task Top_issue_per_operation_carries_the_issue_short_id()
    {
        var numbered = NewIssue("fp1");
        numbered.ShortId = 1042;
        var unnumbered = NewIssue("fp2");
        var store = new StubStore(_ => (0, 0), [new OperationIssue("GET /a", "fp1", 3), new OperationIssue("GET /b", "fp2", 1)]);

        var rows = await OverviewReads.TopIssuePerOperationAsync(
            new SpanQuery(Project, new TimeWindow(0, 10)), store, new IssuesByFingerprint(numbered, unnumbered));

        Assert.Equal(1042, rows.Single(r => r.Operation == "GET /a").IssueShortId);
        Assert.Null(rows.Single(r => r.Operation == "GET /b").IssueShortId);
    }

    [Fact]
    public async Task Top_issue_per_operation_is_empty_without_error_spans()
    {
        var rows = await OverviewReads.TopIssuePerOperationAsync(
            new SpanQuery(Project, new TimeWindow(0, 10)), new StubStore(_ => (0, 0)), new IssuesByFingerprint());

        Assert.Empty(rows);
    }

    [Fact]
    public async Task Releases_report_before_and_after_error_rate_and_issue_deltas()
    {
        var deployNanos = Nanos(Deploy);
        var store = new StubStore(q => q.Window.StartUnixNano < deployNanos ? (100, 5) : (200, 60));
        var version = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Svc, VersionString = "2.3.1", Sequence = 5, FirstSeenAtUtc = Deploy };
        var older = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Svc, VersionString = "2.3.0", Sequence = 4, FirstSeenAtUtc = Deploy.AddDays(-1) };
        var synthetic = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Svc, VersionString = "unversioned", Sequence = 1, IsSynthetic = true, FirstSeenAtUtc = Deploy.AddHours(1) };
        Issue[] issues =
        [
            NewIssue("new", first: 5, affected: [5]),
            NewIssue("back", IssueStatus.Regressed, first: 1, resolvedIn: 4, affected: [1, 4, 5]),
            NewIssue("fixed", IssueStatus.Resolved, first: 2, resolvedIn: 5, affected: [2]),
        ];

        var rail = await OverviewReads.ReleasesAsync(
            Project, [older, version, synthetic], [new Service { Id = Svc, ProjectId = Project, ServiceName = "api" }],
            issues, store, Deploy.AddHours(2), TimeSpan.FromHours(6));

        Assert.Equal(2, rail.Count);
        var r = rail[0];
        Assert.Equal("2.3.1", r.Version);
        Assert.Equal("api", r.ServiceName);
        Assert.Equal(Deploy, r.DeployedAtUtc);
        Assert.Equal(1, r.NewIssues);
        Assert.Equal(1, r.RegressedIssues);
        Assert.Equal(1, r.ResolvedIssues);
        Assert.Equal(0.05, r.Before!.Rate);
        Assert.Equal(0.3, r.After!.Rate);
        // After is clipped at now (2h after the deploy), not the full 6h window.
        Assert.Equal(deployNanos + TimeSpan.FromHours(2).Ticks * 100, r.After.EndUnixNano);
        Assert.Equal(deployNanos - TimeSpan.FromHours(6).Ticks * 100, r.Before.StartUnixNano);
        Assert.All(store.SeriesQueries, q => Assert.Equal(Svc, q.ServiceId));
        Assert.Equal("2.3.0", rail[1].Version);
    }

    [Fact]
    public async Task No_traffic_is_a_null_rate_not_zero()
    {
        var version = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Svc, VersionString = "1.0", Sequence = 1, FirstSeenAtUtc = Deploy };

        var rail = await OverviewReads.ReleasesAsync(
            Project, [version], [], [], new StubStore(_ => (0, 0)), Deploy.AddHours(1), TimeSpan.FromHours(6));

        var r = Assert.Single(rail);
        Assert.Equal("unknown service", r.ServiceName);
        Assert.Null(r.Before!.Rate);
        Assert.Equal(0, r.Before.Requests);
        Assert.Null(r.After!.Rate);
    }

    [Fact]
    public async Task A_release_seen_in_the_future_has_no_after_window()
    {
        var version = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Svc, VersionString = "1.0", Sequence = 1, FirstSeenAtUtc = Deploy };

        var rail = await OverviewReads.ReleasesAsync(
            Project, [version], [], [], new StubStore(_ => (10, 1)), Deploy.AddMinutes(-1), TimeSpan.FromHours(6));

        Assert.Null(Assert.Single(rail).After);
    }

    [Fact]
    public async Task Release_windows_are_half_open_and_lie_on_the_rollup_grid()
    {
        // TOBS-143: a deploy and a "now" inside a minute. The rollup tiers hold whole minutes, so each window must start
        // and end on a minute boundary for every tier to count the same spans: the deploy minute opens After, the two
        // windows meet without overlap, and After runs to the end of the minute in progress.
        var deploy = Deploy.AddSeconds(37.5);
        var now = Deploy.AddMinutes(90).AddSeconds(12);
        var version = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Svc, VersionString = "1.0", Sequence = 1, FirstSeenAtUtc = deploy };
        var store = new StubStore(_ => (10, 1));

        var r = Assert.Single(await OverviewReads.ReleasesAsync(
            Project, [version], [], [], store, now, TimeSpan.FromHours(6)));

        var minute = Nanos(Deploy);
        Assert.Equal(minute - TimeSpan.FromHours(6).Ticks * 100, r.Before!.StartUnixNano);
        Assert.Equal(minute, r.Before.EndUnixNano);
        Assert.Equal(minute, r.After!.StartUnixNano);
        Assert.Equal(Nanos(Deploy.AddMinutes(91)), r.After.EndUnixNano);
        Assert.All(store.SeriesQueries, q =>
        {
            Assert.Equal(0, q.Window.StartUnixNano % RollupGrid.BucketNanos);
            Assert.Equal(0, q.Window.EndUnixNano % RollupGrid.BucketNanos);
        });
        // The reported deploy time is still the one the version was first seen at.
        Assert.Equal(deploy, r.DeployedAtUtc);
    }

    [Fact]
    public void Rollup_grid_floors_and_ceilings_to_whole_buckets()
    {
        const long m = RollupGrid.BucketNanos;
        Assert.Equal(m, RollupGrid.Floor(m));
        Assert.Equal(m, RollupGrid.Floor(m + 1));
        Assert.Equal(-m, RollupGrid.Floor(-1));
        Assert.Equal(m, RollupGrid.Ceiling(m));
        Assert.Equal(2 * m, RollupGrid.Ceiling(m + 1));
        Assert.Equal(0, RollupGrid.Ceiling(-1));
        // The bucket an event falls in is the accumulator's t - t % width.
        Assert.Equal(m, RollupGrid.BucketOf(m + 59_999_999_999));
        Assert.Equal(7, RollupGrid.BucketOf(7, bucketNanos: 1));
    }

    [Fact]
    public void Regressed_in_is_the_first_affected_version_after_the_resolve()
    {
        Assert.Equal(6, OverviewReads.RegressedIn(NewIssue("a", IssueStatus.Regressed, resolvedIn: 4, affected: [2, 4, 7, 6])));
        Assert.Null(OverviewReads.RegressedIn(NewIssue("b", IssueStatus.Unresolved, affected: [1])));
        Assert.Null(OverviewReads.RegressedIn(NewIssue("c", IssueStatus.Regressed, affected: [3])));
        // No recorded later version: no regression version to attribute, rather than a guess.
        Assert.Null(OverviewReads.RegressedIn(NewIssue("d", IssueStatus.Regressed, resolvedIn: 4, affected: [1, 4])));
    }
}
