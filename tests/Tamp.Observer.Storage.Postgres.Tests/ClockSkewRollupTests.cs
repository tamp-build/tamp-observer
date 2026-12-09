using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Tests.Shared.SeededTelemetry;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-156 on the Postgres floor: agents whose clocks are a year slow or two days fast chart when their data arrived,
/// both through the live rollup and through the backfill, and their rollup rows are retained by when they were
/// received, like the raw rows, instead of being deleted at the next pass or never aging out.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ClockSkewRollupTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const long Day = 86_400_000_000_000L;
    private const int Minutes = 6;
    private IDocumentStore _store = null!;
    private MartenEventSink _sink = null!;
    private MartenObservabilityStore _reads = null!;
    private string _conn = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _sink = new MartenEventSink(_store);
        _reads = new MartenObservabilityStore(_store, _conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    // A whole-bucket origin half an hour ago: the batches are received in the minutes after it.
    private static long Origin(DateTimeOffset now)
    {
        var nano = now.ToUnixTimeMilliseconds() * 1_000_000L;
        return nano - nano % Bucket - 30 * Bucket;
    }

    private static Guid[] Agents() => [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

    private async Task<long> SpanCount(Guid project, TimeWindow window, Guid? service = null) =>
        (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window, service), 1))[0].Count;

    [Fact]
    public async Task Skewed_agents_chart_when_their_data_arrived_and_are_retained_by_it()
    {
        var now = DateTimeOffset.UtcNow;
        var t0 = Origin(now);
        var project = Guid.NewGuid();
        var agents = Agents();
        var batches = SkewedBatches(project, agents, t0, Minutes);
        foreach (var batch in batches)
            await _sink.WriteAsync(batch);

        var window = new TimeWindow(t0, t0 + Minutes * Bucket);
        var spans = batches.SelectMany(b => b.Spans).ToList();
        Assert.Equal(spans.Count, await SpanCount(project, window));
        foreach (var agent in agents)
            Assert.Equal(spans.Count(s => s.ServiceId == agent), await SpanCount(project, window, agent));
        Assert.Equal(spans.Count, (await _reads.GetTopOperationsAsync(new SpanQuery(project, window))).Sum(o => o.Count));
        Assert.Equal(spans.Count, (await _reads.GetOperationSeriesAsync(new SpanQuery(project, window), 1)).Sum(o => o.Count));
        var occurrences = spans.Count(s => s.Fingerprint is not null) + batches.SelectMany(b => b.Logs).Count(l => l.Fingerprint is not null);
        Assert.Equal(occurrences, (await _reads.GetIssueSeriesAsync(project, window, 1)).Sum(i => i.Buckets[0]));
        Assert.True(await _reads.GetIssueSessionCountAsync(project, window) > 0);
        // The Overview's requests and error-rate tiles total the chart, skewed agents included (TOBS-166).
        await OverviewTiles.AssertTheyMatchTheChartAsync(_reads, project, t0, Minutes, batches, agents[0]);

        // Nothing is charted where the skewed agents' own clocks put it: a year back or two days ahead.
        Assert.Equal(0, await SpanCount(project, new TimeWindow(t0 - 366 * Day, t0 - 364 * Day)));
        Assert.Equal(0, await SpanCount(project, new TimeWindow(t0 + Day, t0 + 3 * Day)));
        Assert.Empty(await _reads.GetIssueSeriesAsync(project, new TimeWindow(t0 - 366 * Day, t0 - 364 * Day), 1));

        // A retention pass now keeps the year-slow agent's rollup: it was received minutes ago.
        var policy = new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1));
        var status = await RetentionRunner.RunOnceAsync(_conn, _store, policy, now);
        Assert.Null(status.LastError);
        Assert.Equal(0, status.LastRollupRemoved);
        Assert.Equal(spans.Count, await SpanCount(project, window));
        // The raw rows are kept by the same clock (TOBS-137), so the chart and the stored spans behind it agree.
        await using (var q = _store.QuerySession())
            Assert.Equal(spans.Count(s => s.ServiceId == agents[1]),
                await q.Query<IngestedSpan>().Where(s => s.ProjectId == project && s.ServiceId == agents[1]).CountAsync());

        // The rollup window is measured from receipt, with the past tolerance on top: still there just inside it ...
        var past = ClockSkewTolerance.Default.Past;
        await RetentionRunner.RunOnceAsync(_conn, _store, policy, now + policy.Rollup + past - TimeSpan.FromHours(1));
        Assert.Equal(spans.Count, await SpanCount(project, window));
        Assert.Equal(spans.Count(s => s.ServiceId == agents[2]), await SpanCount(project, window, agents[2]));

        // ... and gone just past it, the two-days-fast agent's rows included: they no longer outlive the window.
        await RetentionRunner.RunOnceAsync(_conn, _store, policy, now + policy.Rollup + past + TimeSpan.FromHours(1));
        Assert.Equal(0, await SpanCount(project, window));
        Assert.Equal(0, await SpanCount(project, new TimeWindow(t0, t0 + 3 * Day)));
        Assert.Empty(await _reads.GetIssueSeriesAsync(project, window, 1));
    }

    [Fact]
    public void The_rollup_cutoff_allows_the_past_tolerance_on_top_of_the_window()
    {
        var now = DateTimeOffset.Parse("2026-12-09T10:00:00Z");
        var policy = new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1));
        Assert.Equal(RetentionRunner.CutoffNano(now, TimeSpan.FromDays(91)), policy.RollupCutoffNano(now));
        var tight = policy with { ClockSkew = new ClockSkewTolerance(TimeSpan.FromMinutes(5), TimeSpan.Zero) };
        Assert.Equal(RetentionRunner.CutoffNano(now, TimeSpan.FromDays(90) + TimeSpan.FromMinutes(5)), tight.RollupCutoffNano(now));
    }

    [Fact]
    public async Task The_backfill_charts_skewed_agents_exactly_as_the_live_rollup_does()
    {
        var t0 = Origin(DateTimeOffset.UtcNow);
        var (live, legacy) = (Guid.NewGuid(), Guid.NewGuid());
        var agents = Agents();
        foreach (var batch in SkewedBatches(live, agents, t0, Minutes, attributeBytes: false))
            await _sink.WriteAsync(batch);
        var stored = SkewedBatches(legacy, agents, t0, Minutes, attributeBytes: false);
        foreach (var batch in stored)
            await _sink.WriteAsync(Legacy(batch));

        var window = new TimeWindow(t0, t0 + Minutes * Bucket);
        var liveBefore = await Snapshot(_reads, live, window);
        Assert.Equal(0, await SpanCount(legacy, window));

        var result = await PostgresRollupBackfill.RunAsync(_store, _conn, NewFold);

        // Every stored event was folded exactly once, the skewed ones included, into the day it charts on.
        Assert.Equal(2 * stored.Sum(b => b.Spans.Count), result.Spans);
        Assert.Equal(2 * stored.Sum(b => b.Logs.Count), result.Logs);
        Assert.Equal(liveBefore, await Snapshot(_reads, legacy, window));
        Assert.Equal(liveBefore, await Snapshot(_reads, live, window)); // the live project gained nothing twice
        Assert.Equal(stored.Sum(b => b.Spans.Count), await SpanCount(legacy, window));

        // A second run is idempotent.
        var again = await PostgresRollupBackfill.RunAsync(_store, _conn, NewFold);
        Assert.Equal((result.Spans, result.Logs, result.RollupRows), (again.Spans, again.Logs, again.RollupRows));
        Assert.Equal(liveBefore, await Snapshot(_reads, legacy, window));
    }

    private static RollupFold NewFold()
    {
        var accum = new RollupAccumulator();
        return new RollupFold(accum.AddStoredSpan, accum.AddStoredLog, accum.Build);
    }
}
