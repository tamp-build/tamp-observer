using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-141: the filter bar's Environment and Version narrow the same reads the same way on the Postgres floor and on
/// DuckDB. The span reads (latency, the top issue per operation), the metric reads and the environment's Issue
/// fingerprints honour the scope, and (TOBS-161) so do the rollup reads: the floor's rollup is keyed by the Environment
/// and Version, and DuckDB groups its raw minute grid by them (and reads the floor's operation rollup by them).
/// </summary>
[Trait("Category", "Integration")]
public sealed class EnvironmentScopeParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private IEnumerable<(string Tier, IObservabilityStore Store)> Tiers()
    {
        yield return ("postgres", new MartenObservabilityStore(db.Store, db.ConnectionString));
        yield return ("duckdb", db.Reads);
    }

    private static IngestedSpan At(IngestedSpan span, Guid? env, Guid version)
    {
        span.EnvironmentId = env;
        span.VersionId = version;
        return span;
    }

    private static IngestedLog At(IngestedLog log, Guid? env, Guid version)
    {
        log.EnvironmentId = env;
        log.VersionId = version;
        return log;
    }

    private static IngestedMetric At(IngestedMetric metric, Guid? env, Guid version)
    {
        metric.EnvironmentId = env;
        metric.VersionId = version;
        return metric;
    }

    [Fact]
    public async Task Latency_is_narrowed_by_environment_and_version_on_every_tier()
    {
        var (project, svc) = (Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod) = (Guid.NewGuid(), Guid.NewGuid());
        var (v1, v2) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            At(Span(project, svc, "a", 100, 10), staging, v1),
            At(Span(project, svc, "a", 110, 20, status: 2), staging, v2),
            At(Span(project, svc, "a", 120, 30), prod, v1),
            At(Span(project, svc, "a", 130, 40, status: 2), prod, v2),
            At(Span(project, svc, "a", 140, 50), null, v1));             // no deployment.environment

        var window = new TimeWindow(0, 1000);
        foreach (var (tier, store) in Tiers())
        {
            async Task<(long, long)> Count(Guid? env, Guid? ver)
            {
                var p = await store.GetLatencyPercentilesAsync(new SpanQuery(project, window, null, env, ver));
                return (p.Count, p.ErrorCount);
            }
            Assert.True(await Count(null, null) == (5, 2), $"{tier}: unscoped");
            Assert.True(await Count(staging, null) == (2, 1), $"{tier}: staging");
            Assert.True(await Count(prod, v2) == (1, 1), $"{tier}: prod v2");
            Assert.True(await Count(null, v1) == (3, 0), $"{tier}: v1");
            Assert.True(await Count(Guid.NewGuid(), null) == (0, 0), $"{tier}: an environment with no spans");
        }
    }

    [Fact]
    public async Task The_top_issue_per_operation_is_narrowed_by_environment_and_version_on_every_tier()
    {
        var (project, svc) = (Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod) = (Guid.NewGuid(), Guid.NewGuid());
        var (v1, v2) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            // Overall fp-prod wins 3 to 2; in staging fp-staging is the only one.
            At(Span(project, svc, "checkout", 100, 1, status: 2, fingerprint: "fp-staging"), staging, v1),
            At(Span(project, svc, "checkout", 110, 1, status: 2, fingerprint: "fp-staging"), staging, v2),
            At(Span(project, svc, "checkout", 120, 1, status: 2, fingerprint: "fp-prod"), prod, v1),
            At(Span(project, svc, "checkout", 130, 1, status: 2, fingerprint: "fp-prod"), prod, v2),
            At(Span(project, svc, "checkout", 140, 1, status: 2, fingerprint: "fp-prod"), prod, v2));

        var window = new TimeWindow(0, 1000);
        foreach (var (tier, store) in Tiers())
        {
            Task<IReadOnlyList<OperationIssue>> Top(Guid? env, Guid? ver) =>
                store.GetOperationIssuesAsync(new SpanQuery(project, window, null, env, ver));
            Assert.True((await Top(null, null)).SequenceEqual([new OperationIssue("checkout", "fp-prod", 3)]), $"{tier}: unscoped");
            Assert.True((await Top(staging, null)).SequenceEqual([new OperationIssue("checkout", "fp-staging", 2)]), $"{tier}: staging");
            Assert.True((await Top(null, v1)).SequenceEqual([new OperationIssue("checkout", "fp-prod", 1)]), $"{tier}: v1");
            Assert.True((await Top(staging, v2)).SequenceEqual([new OperationIssue("checkout", "fp-staging", 1)]), $"{tier}: staging v2");
            Assert.True((await Top(Guid.NewGuid(), null)).Count == 0, $"{tier}: an environment with no spans");
        }
    }

    [Fact]
    public async Task An_environments_issue_fingerprints_and_their_counts_agree_on_every_tier()
    {
        var (project, svc, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod, qa) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            At(Span(project, svc, "op", 100, 1, status: 2, fingerprint: "fp-span-staging"), staging, v),
            At(Span(project, svc, "op", 110, 1, status: 2, fingerprint: "fp-both"), staging, v),
            At(Span(project, svc, "op", 120, 1, status: 2, fingerprint: "fp-both"), prod, v),
            At(Span(project, svc, "op", 130, 1, status: 2, fingerprint: ""), staging, v),          // belongs to no Issue
            At(Span(project, svc, "op", 140, 1), staging, v),                                     // not an occurrence
            At(Span(project, svc, "op", 150, 1, status: 2, fingerprint: "fp-no-env"), null, v),
            At(Log(project, svc, 200, "boom", severity: 17, fingerprint: "fp-log-staging"), staging, v),
            At(Log(project, svc, 210, "boom", severity: 17, fingerprint: "fp-log-prod"), prod, v),
            At(Span(Guid.NewGuid(), svc, "op", 160, 1, status: 2, fingerprint: "fp-other-project"), staging, v));

        foreach (var (tier, store) in Tiers())
        {
            async Task<string> Fps(params Guid[] envs) =>
                string.Join(",", (await store.GetEnvironmentFingerprintCountsAsync(project, envs)).Select(kv => $"{kv.Key}={kv.Value}"));
            Assert.True(await Fps(staging) == "fp-both=1,fp-log-staging=1,fp-span-staging=1", $"{tier}: staging was {await Fps(staging)}");
            Assert.True(await Fps(prod) == "fp-both=1,fp-log-prod=1", $"{tier}: prod was {await Fps(prod)}");
            // The Events a scoped issue list shows (TOBS-161): each fingerprint's occurrences in the Environments.
            Assert.True(await Fps(staging, prod) == "fp-both=2,fp-log-prod=1,fp-log-staging=1,fp-span-staging=1", $"{tier}: both");
            Assert.True(await Fps(qa) == "", $"{tier}: an environment with no occurrences");
            Assert.True(await Fps() == "", $"{tier}: no environments");
        }
    }

    [Fact]
    public async Task Metric_reads_are_narrowed_by_environment_and_version_on_every_tier()
    {
        // One instance per point, so each is its own series and the reducer (MetricReadings, a gauge averages its live
        // series) shows exactly which points the scope let through.
        var (project, svc) = (Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod) = (Guid.NewGuid(), Guid.NewGuid());
        var (v1, v2) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            At(Metric(project, svc, "queue.depth", 1, 100, instance: "i1"), staging, v1),
            At(Metric(project, svc, "queue.depth", 2, 200, instance: "i2"), staging, v2),
            At(Metric(project, svc, "queue.depth", 4, 300, instance: "i3"), prod, v1),
            At(Metric(project, svc, "queue.depth", 8, 400, instance: "i4"), prod, v2),
            At(Metric(project, svc, "queue.depth", 16, 500, instance: "i5"), null, v1));

        var window = new TimeWindow(0, 1000);
        foreach (var (tier, store) in Tiers())
        {
            async Task<double> Latest(Guid? env, Guid? ver) =>
                Assert.Single(await store.GetLatestMetricsAsync(project, window, env, ver)).Value;
            Assert.True(await Latest(null, null) == 31.0 / 5, $"{tier}: unscoped");
            Assert.True(await Latest(staging, null) == 1.5, $"{tier}: staging");
            Assert.True(await Latest(prod, v1) == 4, $"{tier}: prod v1");
            Assert.True(await Latest(null, v2) == 5, $"{tier}: v2");
            Assert.True((await store.GetLatestMetricsAsync(project, window, Guid.NewGuid())).Count == 0, $"{tier}: no points");

            var series = await store.GetMetricSeriesAsync(project, "queue.depth", window, 2, null, staging, null);
            Assert.True(series.SequenceEqual([new MetricBucket(0, 1.5), new MetricBucket(500, null)]), $"{tier}: staging series [{string.Join(", ", series)}]");
            var v1Series = await store.GetMetricSeriesAsync(project, "queue.depth", window, 2, svc, null, v1);
            Assert.True(v1Series.SequenceEqual([new MetricBucket(0, 2.5), new MetricBucket(500, 7)]), $"{tier}: v1 series [{string.Join(", ", v1Series)}]");
        }
    }

    [Fact]
    public async Task Rollup_reads_are_narrowed_by_environment_and_version_on_every_tier()
    {
        // TOBS-161: they refused a scope before (TOBS-141), the rollup having no environment or version dimension.
        var (project, svc) = (Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod) = (Guid.NewGuid(), Guid.NewGuid());
        var (v1, v2) = (Guid.NewGuid(), Guid.NewGuid());
        Dictionary<string, string> Session(string id) => new() { ["tamp.session.id"] = id };
        await db.SaveRolledUp(
            At(Span(project, svc, "checkout", 100, 10, status: 2, fingerprint: "fp-a", attrs: Session("s-1")), staging, v1),
            At(Span(project, svc, "checkout", 150, 20), staging, v2),
            At(Span(project, svc, "search", 300, 30, status: 2, fingerprint: "fp-a", attrs: Session("s-2")), prod, v1),
            At(Span(project, svc, "checkout", 350, 40, status: 2, fingerprint: "fp-b", attrs: Session("s-2")), prod, v2),
            At(Span(project, svc, "search", 600, 50), null, v2),
            At(Log(project, svc, 700, "boom", severity: 17, fingerprint: "fp-log", attrs: Session("s-3")), staging, v2));

        var window = new TimeWindow(0, 1000);
        var scopes = new (Guid? Env, Guid? Ver)[]
            { (null, null), (staging, null), (prod, null), (null, v1), (null, v2), (prod, v2), (staging, v2), (Guid.NewGuid(), null) };
        var floor = new MartenObservabilityStore(db.Store, db.ConnectionString);
        foreach (var (env, ver) in scopes)
        foreach (var service in new Guid?[] { null, svc })
        {
            var q = new SpanQuery(project, window, service, env, ver);
            var label = $"env {env}, version {ver}, service {service}";
            Assert.True((await floor.GetSpanSeriesAsync(q, 4)).SequenceEqual(await db.Reads.GetSpanSeriesAsync(q, 4)), $"span series, {label}");
            Assert.True((await floor.GetTopOperationsAsync(q)).SequenceEqual(await db.Reads.GetTopOperationsAsync(q)), $"top operations, {label}");
            Assert.Equal(Ops(await floor.GetOperationSeriesAsync(q, 4)), Ops(await db.Reads.GetOperationSeriesAsync(q, 4)));
            Assert.Equal(Issues(await floor.GetIssueSeriesAsync(project, window, 4, env, ver)), Issues(await db.Reads.GetIssueSeriesAsync(project, window, 4, env, ver)));
            Assert.True(await floor.GetIssueSessionCountAsync(project, window, env, ver) == await db.Reads.GetIssueSessionCountAsync(project, window, env, ver),
                $"issue sessions, {label}");
        }

        // Not vacuous: the scopes really narrow, on both tiers alike.
        foreach (var (tier, store) in Tiers())
        {
            Assert.True((await store.GetSpanSeriesAsync(new SpanQuery(project, window, null, staging), 1))[0].Count == 2, $"{tier}: staging");
            Assert.True((await store.GetSpanSeriesAsync(new SpanQuery(project, window, null, prod, v2), 1))[0].Count == 1, $"{tier}: prod v2");
            Assert.True((await store.GetTopOperationsAsync(new SpanQuery(project, window, null, null, v2))).Sum(o => o.Count) == 3, $"{tier}: v2");
            Assert.True(Issues(await store.GetIssueSeriesAsync(project, window, 1, staging)).SequenceEqual(["fp-a|1|1", "fp-log|1|1"]), $"{tier}: staging issues");
            Assert.True(await store.GetIssueSessionCountAsync(project, window, prod) == 1, $"{tier}: prod sessions");
            Assert.True(await store.GetIssueSessionCountAsync(project, window) == 3, $"{tier}: all sessions");
            Assert.True((await store.GetSpanSeriesAsync(new SpanQuery(project, window, null, Guid.NewGuid()), 1))[0].Count == 0, $"{tier}: nowhere");
        }
    }

    private static List<string> Ops(IEnumerable<OperationSeries> series) =>
        series.Select(o => $"{o.Operation}|{o.Count}|{o.ErrorCount}|{o.P95Nano}|{string.Join(",", o.Buckets)}").ToList();

    private static List<string> Issues(IEnumerable<IssueSeries> series) =>
        series.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
            .Select(i => $"{i.Fingerprint}|{i.Sessions}|{string.Join(",", i.Buckets)}").ToList();
}
