using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-141: the filter bar's Environment and Version narrow the span reads, the metric reads and the environment's
/// Issue fingerprints on ClickHouse exactly as on the Postgres floor, and (TOBS-161) the rollup reads too, the rollup
/// on both being keyed by them. Each batch goes to both tiers as the evaluator's tiered sink sends it.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class EnvironmentScopeParityTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenEventSink _pgSink = null!;
    private MartenObservabilityStore _pg = null!;
    private ClickHouseObservabilityStore _ch = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _pgSink = new MartenEventSink(_store);
        _pg = new MartenObservabilityStore(_store, _conn);
        _ch = new ClickHouseObservabilityStore(fx.ConnectionString, _pg);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private async Task WriteBoth(AdmittedBatch batch)
    {
        await _pgSink.WriteAsync(batch);
        await fx.Sink.WriteAsync(batch);
    }

    private static IngestedSpan In(IngestedSpan span, Guid? env)
    {
        span.EnvironmentId = env;
        return span;
    }

    [Fact]
    public async Task Span_reads_are_narrowed_by_environment_and_version_like_the_Postgres_floor()
    {
        var (project, svc) = (Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod) = (Guid.NewGuid(), Guid.NewGuid());
        var (v1, v2) = (Guid.NewGuid(), Guid.NewGuid());
        await WriteBoth(new AdmittedBatch([], [], [],
        [
            In(Span(project, svc, v1, "t", "checkout", 1100, 10, 2, "fp-staging"), staging),
            In(Span(project, svc, v2, "t", "checkout", 1110, 20, 2, "fp-staging"), staging),
            In(Span(project, svc, v1, "t", "checkout", 1120, 30, 2, "fp-prod"), prod),
            In(Span(project, svc, v2, "t", "checkout", 1130, 40, 2, "fp-prod"), prod),
            In(Span(project, svc, v2, "t", "checkout", 1140, 50, 2, "fp-prod"), prod),
            In(Span(project, svc, v1, "t", "search", 1150, 60, 0), null),
        ], [], []));

        var window = new TimeWindow(1000, 2000);
        var scopes = new (Guid? Env, Guid? Ver)[] { (null, null), (staging, null), (prod, v2), (null, v1), (Guid.NewGuid(), null) };
        foreach (var (env, ver) in scopes)
        {
            var q = new SpanQuery(project, window, null, env, ver);
            // Count and failures: the percentiles themselves are each tier's own estimator.
            Assert.Equal(Pair(await _pg.GetLatencyPercentilesAsync(q)), Pair(await _ch.GetLatencyPercentilesAsync(q)));
            Assert.Equal(await _pg.GetOperationIssuesAsync(q), await _ch.GetOperationIssuesAsync(q));
        }
        // Guard against a vacuous pass: the scopes really narrow.
        Assert.Equal((2L, 2L), Pair(await _ch.GetLatencyPercentilesAsync(new SpanQuery(project, window, null, staging))));
        Assert.Equal((2L, 2L), Pair(await _ch.GetLatencyPercentilesAsync(new SpanQuery(project, window, null, prod, v2))));
        Assert.Equal(
            [new OperationIssue("checkout", "fp-staging", 2)],
            await _ch.GetOperationIssuesAsync(new SpanQuery(project, window, null, staging)));
    }

    private static (long, long) Pair(LatencyPercentiles p) => (p.Count, p.ErrorCount);

    [Fact]
    public async Task An_environments_issue_fingerprints_and_their_counts_match_the_Postgres_floor()
    {
        var (project, svc, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod, qa) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await WriteBoth(new AdmittedBatch([], [], [],
        [
            In(Span(project, svc, v, "t", "op", 1100, 1, 2, "fp-span-staging"), staging),
            In(Span(project, svc, v, "t", "op", 1110, 1, 2, "fp-both"), staging),
            In(Span(project, svc, v, "t", "op", 1120, 1, 2, "fp-both"), prod),
            In(Span(project, svc, v, "t", "op", 1130, 1, 2, ""), staging),
            In(Span(project, svc, v, "t", "op", 1140, 1, 0), staging),
            In(Span(project, svc, v, "t", "op", 1150, 1, 2, "fp-no-env"), null),
            In(Span(Guid.NewGuid(), svc, v, "t", "op", 1160, 1, 2, "fp-other-project"), staging),
        ],
        [
            Log(project, svc, v, null, "boom", 1200, 17, "fp-log-staging", env: staging),
            Log(project, svc, v, null, "boom", 1210, 17, "fp-log-prod", env: prod),
        ], []));

        foreach (var envs in new Guid[][] { [staging], [prod], [staging, prod], [qa], [] })
            Assert.Equal(Flat(await _pg.GetEnvironmentFingerprintCountsAsync(project, envs)), Flat(await _ch.GetEnvironmentFingerprintCountsAsync(project, envs)));
        Assert.Equal("fp-both=1,fp-log-staging=1,fp-span-staging=1", Flat(await _ch.GetEnvironmentFingerprintCountsAsync(project, [staging])));
        // The counts are the Events a scoped issue list shows (TOBS-161).
        Assert.Equal("fp-both=2,fp-log-prod=1,fp-log-staging=1,fp-span-staging=1",
            Flat(await _ch.GetEnvironmentFingerprintCountsAsync(project, [staging, prod])));
    }

    [Fact]
    public async Task Metric_reads_pass_the_scope_to_the_Postgres_floor()
    {
        var (project, svc) = (Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod) = (Guid.NewGuid(), Guid.NewGuid());
        var v = Guid.NewGuid();
        IngestedMetric Point(double value, long time, Guid env) => new()
        {
            ProjectId = project, ServiceId = svc, EnvironmentId = env, VersionId = v, Name = "queue.depth", Value = value,
            TimeUnixNano = time, ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
        };
        await WriteBoth(new AdmittedBatch([], [], [], [], [], [], Metrics: [Point(1, 1100, staging), Point(2, 1200, prod)]));

        var window = new TimeWindow(1000, 2000);
        Assert.Equal(1, Assert.Single(await _ch.GetLatestMetricsAsync(project, window, staging)).Value);
        Assert.Equal(
            await _pg.GetMetricSeriesAsync(project, "queue.depth", window, 2, null, prod, v),
            await _ch.GetMetricSeriesAsync(project, "queue.depth", window, 2, null, prod, v));
        Assert.Contains(await _ch.GetMetricSeriesAsync(project, "queue.depth", window, 2, null, prod, v), b => b.Value == 2);
    }

    private static string Flat(IReadOnlyDictionary<string, long> counts) =>
        string.Join(",", counts.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));

    [Fact]
    public async Task Rollup_reads_are_narrowed_by_environment_and_version_like_the_Postgres_floor()
    {
        // TOBS-161: the series, the operations, the issue series and the issue sessions, from the rollup each tier keeps.
        var (project, svc) = (Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod) = (Guid.NewGuid(), Guid.NewGuid());
        var (v1, v2) = (Guid.NewGuid(), Guid.NewGuid());
        var t0 = ClickHouseRollupTests.RecentBucket() - 30 * RollupGrid.BucketNanos;
        var spans = new List<IngestedSpan>
        {
            In(Span(project, svc, v1, "t1", "checkout", t0 + 1_000, 10_000, 2, "fp-a", Session("s-1")), staging),
            In(Span(project, svc, v2, "t2", "checkout", t0 + 2_000, 20_000, 0), staging),
            In(Span(project, svc, v1, "t3", "search", t0 + RollupGrid.BucketNanos, 30_000, 2, "fp-a", Session("s-2")), prod),
            In(Span(project, svc, v2, "t4", "checkout", t0 + RollupGrid.BucketNanos + 5, 40_000, 2, "fp-b", Session("s-2")), prod),
            In(Span(project, svc, v2, "t5", "search", t0 + 2 * RollupGrid.BucketNanos, 50_000, 0), null),
        };
        var rollup = new Evaluator.RollupAccumulator();
        foreach (var span in spans) rollup.AddStoredSpan(span);
        await WriteBoth(new AdmittedBatch([], [], [], spans, [], [], rollup.Build()));

        var window = new TimeWindow(t0, t0 + 3 * RollupGrid.BucketNanos);
        var scopes = new (Guid? Env, Guid? Ver)[]
            { (null, null), (staging, null), (prod, null), (null, v1), (null, v2), (prod, v2), (staging, v2), (Guid.NewGuid(), null) };
        foreach (var (env, ver) in scopes)
        foreach (var service in new Guid?[] { null, svc })
        {
            var q = new SpanQuery(project, window, service, env, ver);
            Assert.Equal(await _pg.GetSpanSeriesAsync(q, 3), await _ch.GetSpanSeriesAsync(q, 3));
            Assert.Equal(await _pg.GetTopOperationsAsync(q), await _ch.GetTopOperationsAsync(q));
            Assert.Equal(
                (await _pg.GetOperationSeriesAsync(q, 3)).Select(o => $"{o.Operation}|{o.Count}|{o.ErrorCount}|{o.P95Nano}"),
                (await _ch.GetOperationSeriesAsync(q, 3)).Select(o => $"{o.Operation}|{o.Count}|{o.ErrorCount}|{o.P95Nano}"));
            Assert.Equal(
                Issues(await _pg.GetIssueSeriesAsync(project, window, 3, env, ver)),
                Issues(await _ch.GetIssueSeriesAsync(project, window, 3, env, ver)));
            Assert.Equal(await _pg.GetIssueSessionCountAsync(project, window, env, ver), await _ch.GetIssueSessionCountAsync(project, window, env, ver));
        }

        // Not vacuous: the scopes really narrow, on both tiers alike.
        Assert.Equal([1L, 0L, 0L], (await _ch.GetSpanSeriesAsync(new SpanQuery(project, window, null, staging, v2), 3)).Select(b => b.Count));
        Assert.Equal(2, (await _ch.GetTopOperationsAsync(new SpanQuery(project, window, null, prod))).Sum(o => o.Count));
        Assert.Equal("fp-a|1|1,0,0", Assert.Single(Issues(await _ch.GetIssueSeriesAsync(project, window, 3, staging))));
        Assert.Equal(1, await _ch.GetIssueSessionCountAsync(project, window, prod));
        Assert.Equal(2, await _ch.GetIssueSessionCountAsync(project, window));
        Assert.Equal(0, (await _ch.GetSpanSeriesAsync(new SpanQuery(project, window, null, Guid.NewGuid()), 1))[0].Count);
    }

    private static List<string> Issues(IEnumerable<IssueSeries> series) =>
        series.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
            .Select(i => $"{i.Fingerprint}|{i.Sessions}|{string.Join(",", i.Buckets)}").ToList();
}
