using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-135: the reads the ClickHouse tier used to answer from the interface's empty defaults (metrics, the top issue
/// per operation, a session's occurrences and issue counts, the ingest-health history) agree with the Postgres floor
/// on the same input. Each batch goes to both tiers the way the evaluator's tiered sink sends it: metrics and the
/// ingest-health rollup are only ever kept in Postgres, so the ClickHouse store has to read those from there.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ReadCoverageParityTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenEventSink _pgSink = null!;
    private MartenObservabilityStore _pg = null!;
    private ClickHouseObservabilityStore _ch = null!;

    public async Task InitializeAsync()
    {
        // The Postgres floor gets a database of its own per test: the ingest-health history is instance-wide.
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

    // Both tiers get the whole batch, as the other parity suites do; the ClickHouse sink ignores what it never stores.
    private async Task WriteBoth(AdmittedBatch batch)
    {
        await _pgSink.WriteAsync(batch);
        await fx.Sink.WriteAsync(batch);
    }

    private static IngestedMetric Metric(Guid project, Guid service, string name, double value, long time) => new()
    {
        ProjectId = project, ServiceId = service, VersionId = Guid.NewGuid(), Name = name, Value = value,
        TimeUnixNano = time, ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Metric_reads_match_the_Postgres_floor()
    {
        var project = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await WriteBoth(new AdmittedBatch([], [], [], [], [], [], Metrics:
        [
            Metric(project, a, "queue.depth", 3, 1100),
            Metric(project, a, "queue.depth", 5, 1600),
            Metric(project, b, "queue.depth", 7, 1200),
            Metric(project, b, "queue.depth", 2, 1900),
            Metric(project, a, "up", 1, 1050),
            Metric(project, a, "queue.depth", 99, 5000),          // outside the window
            Metric(Guid.NewGuid(), a, "queue.depth", 42, 1300), // another project
        ]));

        var window = new TimeWindow(1000, 2000);
        var expected = await _pg.GetLatestMetricsAsync(project, window);
        // Guard against a vacuous pass: the floor really has the latest value per (name, service).
        Assert.Equal(3, expected.Count);
        Assert.Equal(expected, await _ch.GetLatestMetricsAsync(project, window));
        Assert.Empty(await _ch.GetLatestMetricsAsync(Guid.NewGuid(), window));

        foreach (var buckets in new[] { 1, 2, 5 })
        foreach (var svc in new Guid?[] { null, a, b })
        {
            var series = await _pg.GetMetricSeriesAsync(project, "queue.depth", window, buckets, svc);
            Assert.Contains(series, m => m.Value != 0);
            Assert.Equal(series, await _ch.GetMetricSeriesAsync(project, "queue.depth", window, buckets, svc));
        }
        Assert.Equal(
            await _pg.GetMetricSeriesAsync(project, "no.such.metric", window, 4),
            await _ch.GetMetricSeriesAsync(project, "no.such.metric", window, 4));
    }

    [Fact]
    public async Task Operation_issues_match_the_Postgres_floor()
    {
        var project = Guid.NewGuid();
        var svcA = Guid.NewGuid();
        var svcB = Guid.NewGuid();
        var v = Guid.NewGuid();
        await WriteBoth(new AdmittedBatch([], [], [],
        [
            // checkout: fp-b wins 3 to 2 overall, fp-a wins within service A.
            Span(project, svcA, v, "t", "checkout", 1100, 1, 2, "fp-a"),
            Span(project, svcA, v, "t", "checkout", 1110, 1, 2, "fp-a"),
            Span(project, svcA, v, "t", "checkout", 1120, 1, 2, "fp-b"),
            Span(project, svcB, v, "t", "checkout", 1130, 1, 2, "fp-b"),
            Span(project, svcB, v, "t", "checkout", 1140, 1, 2, "fp-b"),
            // search: a tie, so the lower fingerprint wins.
            Span(project, svcA, v, "t", "search", 1150, 1, 2, "fp-z"),
            Span(project, svcA, v, "t", "search", 1160, 1, 2, "fp-m"),
            // ignored: no fingerprint, an empty fingerprint, outside the window, another project.
            Span(project, svcA, v, "t", "healthy", 1170, 1, 0),
            Span(project, svcA, v, "t", "search", 1180, 1, 2, ""),
            Span(project, svcA, v, "t", "checkout", 9000, 1, 2, "fp-late"),
            Span(Guid.NewGuid(), svcA, v, "t", "checkout", 1190, 1, 2, "fp-other"),
        ], [], []));

        var window = new TimeWindow(1000, 2000);
        var all = await _pg.GetOperationIssuesAsync(new SpanQuery(project, window));
        Assert.Equal([new OperationIssue("checkout", "fp-b", 3), new OperationIssue("search", "fp-m", 1)], all);
        Assert.Equal(all, await _ch.GetOperationIssuesAsync(new SpanQuery(project, window)));

        var onlyA = await _pg.GetOperationIssuesAsync(new SpanQuery(project, window, svcA));
        Assert.Equal([new OperationIssue("checkout", "fp-a", 2), new OperationIssue("search", "fp-m", 1)], onlyA);
        Assert.Equal(onlyA, await _ch.GetOperationIssuesAsync(new SpanQuery(project, window, svcA)));

        Assert.Empty(await _ch.GetOperationIssuesAsync(new SpanQuery(Guid.NewGuid(), window)));
    }

    [Fact]
    public async Task Occurrences_by_session_match_the_Postgres_floor()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        var v = Guid.NewGuid();
        await WriteBoth(new AdmittedBatch([], [], [],
        [
            Span(project, svc, v, "tr-1", "checkout", 3000, 1, 2, "fp-a", Session("sess-1")),
            Span(project, svc, v, "tr-2", "checkout", 1000, 1, 2, "fp-b", Session("sess-1")),
            Span(project, svc, v, "tr-3", "checkout", 2000, 1, 2, "fp-a", Session("sess-1")), // ties the log below
            Span(project, svc, v, "tr-4", "checkout", 1500, 1, 0, null, Session("sess-1")),   // not an occurrence
            Span(project, svc, v, "tr-5", "checkout", 4000, 1, 2, "", Session("sess-1")),     // empty fingerprint
            Span(project, svc, v, "tr-6", "checkout", 1200, 1, 2, "fp-a", Session("sess-2")), // another session
            Span(Guid.NewGuid(), svc, v, "tr-7", "checkout", 1300, 1, 2, "fp-a", Session("sess-1")), // another project
        ],
        [
            Log(project, svc, v, "tr-3", "boom", 2000, 17, "fp-c", Session("sess-1")),
            Log(project, svc, v, null, "boom", 2500, 17, "fp-c", Session("sess-1")),
            Log(project, svc, v, null, "fine", 2600, 9, null, Session("sess-1")),
        ], []));

        var expected = await _pg.GetOccurrencesBySessionAsync(project, "sess-1");
        Assert.Equal([1000L, 2000, 2000, 2500, 3000], expected.Select(o => o.AtUnixNano));
        Assert.Equal(expected, await _ch.GetOccurrencesBySessionAsync(project, "sess-1"));
        Assert.Equal(
            await _pg.GetOccurrencesBySessionAsync(project, "sess-1", limit: 2),
            await _ch.GetOccurrencesBySessionAsync(project, "sess-1", limit: 2));
        Assert.Equal(
            await _pg.GetOccurrencesBySessionAsync(project, "sess-2"),
            await _ch.GetOccurrencesBySessionAsync(project, "sess-2"));
        Assert.Empty(await _ch.GetOccurrencesBySessionAsync(project, "sess-none"));
    }

    [Fact]
    public async Task Session_issue_counts_match_the_Postgres_floor()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var t0 = ClickHouseRollupTests.RecentBucket() - 60 * SeededTelemetry.Bucket;
        foreach (var batch in SeededTelemetry.Batches(project, services, t0, minutes: 12, batches: 4))
            await WriteBoth(batch);

        string[] ids = ["s-1", "s-2", "s-3", "s-4", "s-5", "s-none"];
        var expected = Sorted(await _pg.GetSessionIssueCountsAsync(project, ids));
        // Guard against a vacuous pass: several sessions hit more than one Issue.
        Assert.NotNull(expected);
        Assert.Contains(expected, kv => kv.Value > 1);
        Assert.DoesNotContain(expected, kv => kv.Key == "s-none");
        Assert.Equal(expected, Sorted(await _ch.GetSessionIssueCountsAsync(project, ids)));

        await RollupParityTests.Optimize(fx.ConnectionString);
        Assert.Equal(expected, Sorted(await _ch.GetSessionIssueCountsAsync(project, ids)));

        Assert.Empty((await _ch.GetSessionIssueCountsAsync(project, []))!);
        Assert.Empty((await _ch.GetSessionIssueCountsAsync(Guid.NewGuid(), ids))!);
    }

    [Fact]
    public async Task Ingest_health_matches_the_Postgres_floor()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var t0 = ClickHouseRollupTests.RecentBucket() - 60 * SeededTelemetry.Bucket;
        await WriteBoth(SeededTelemetry.AdmittedWithWaits(project, services, t0, minutes: 10));
        await WriteBoth(SeededTelemetry.AdmittedWithWaits(Guid.NewGuid(), services, t0, minutes: 10, seed: 7));

        var windows = new[]
        {
            new TimeWindow(t0, t0 + 10 * SeededTelemetry.Bucket),
            new TimeWindow(t0 + 17_000_000_000, t0 + 6 * SeededTelemetry.Bucket + 5_000_000_000),
        };
        foreach (var window in windows)
        foreach (var buckets in new[] { 1, 4, 10 })
        {
            var expected = SeededTelemetry.Flatten(await _pg.GetIngestHealthSeriesAsync(window, buckets));
            Assert.NotNull(expected);
            Assert.Equal(expected, SeededTelemetry.Flatten(await _ch.GetIngestHealthSeriesAsync(window, buckets)));
        }

        // Guard against a vacuous pass: the floor's history carries every signal and real raw-bucket waits.
        var full = (await _pg.GetIngestHealthSeriesAsync(windows[0], 1))!.Single();
        Assert.Equal(["log", "metric", "span"], full.CountBySignal.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(120, full.AdmitHist.Sum());
        Assert.True(full.AdmitMaxNano > 0);
    }

    private static List<KeyValuePair<string, int>>? Sorted(IReadOnlyDictionary<string, int>? counts) =>
        counts?.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
}
