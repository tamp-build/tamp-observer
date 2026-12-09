using Tamp.Observer.Tests.Shared;
using ClickHouse.Client.ADO;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Tests.Shared.SeededTelemetry;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// On the same input, the ClickHouse rollup reads agree with the Postgres floor, both for the rollup maintained
/// on admit (TOBS-25 stage 5) and for the rollup rebuilt from stored telemetry by each tier's backfill (TOBS-66).
/// Every series read is compared for exact equality over aligned and unaligned windows, with and without a service
/// filter, at several resolutions, and again after ClickHouse has been forced to merge.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class RollupParityTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenEventSink _pgSink = null!;
    private MartenObservabilityStore _pg = null!;

    public async Task InitializeAsync()
    {
        // The Postgres floor gets a database of its own per test, as it had a server of its own before (TOBS-89):
        // the backfill rebuilds database-wide tables.
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _pgSink = new MartenEventSink(_store);
        _pg = new MartenObservabilityStore(_store, _conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    // A whole-bucket origin inside the retention window (rollup rows are TTL'd on their bucket time).
    private static long Origin() => ClickHouseRollupTests.RecentBucket() - 60 * Bucket;

    [Fact]
    public async Task ClickHouse_rollup_reads_match_the_Postgres_floor_on_the_same_input()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var t0 = Origin();
        foreach (var batch in Batches(project, services, t0, minutes: 12, batches: 4))
        {
            await _pgSink.WriteAsync(batch);
            await fx.Sink.WriteAsync(batch);
        }

        await AssertParity(fx.Reads, project, services[1], t0);
        await Optimize(fx.ConnectionString);
        await AssertParity(fx.Reads, project, services[1], t0);

        // Guard against a vacuous pass: the input really did produce non-trivial series on both tiers.
        var full = await fx.Reads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(t0, t0 + 12 * Bucket)), 12);
        Assert.True(full.Sum(b => b.Count) > 100);
        Assert.True(full.Sum(b => b.ErrorCount) > 0);
        Assert.True(full.Sum(b => b.Bytes) > 0);
        Assert.Contains(full, b => b.P95Nano > 0);
        var issues = await fx.Reads.GetIssueSeriesAsync(project, new TimeWindow(t0, t0 + 12 * Bucket), 12);
        Assert.True(issues.Count >= 3);
        Assert.Contains(issues, i => i.Sessions > 1);
        // Sessions hit several Issues, so the distinct count is below the per-Issue sum (TOBS-140).
        var distinct = await fx.Reads.GetIssueSessionCountAsync(project, new TimeWindow(t0, t0 + 12 * Bucket));
        Assert.InRange(distinct!.Value, 2, issues.Sum(i => i.Sessions) - 1);
        var latency = await fx.Reads.GetLatencyPercentilesAsync(new SpanQuery(project, new TimeWindow(t0, t0 + 12 * Bucket)));
        Assert.InRange(latency.ErrorCount, 1, latency.Count - 1);
    }

    /// <summary>
    /// TOBS-66 / TOBS-74 acceptance: telemetry stored before either tier had a rollup, then backfilled on each tier
    /// by its own one-shot (the Postgres backfill over Marten documents, the ClickHouse backfill over its raw tables),
    /// reads the same on both. A second run on each tier changes nothing.
    /// </summary>
    [Fact]
    public async Task ClickHouse_backfill_matches_the_Postgres_backfill_and_a_rerun_changes_nothing()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var t0 = Origin();
        var ch = await fx.CreateEnsuredDatabaseAsync("parity_backfill");
        var chSink = new ClickHouseEventSink(ch);
        var chReads = new ClickHouseObservabilityStore(ch, _pg);
        foreach (var batch in Batches(project, services, t0, minutes: 12, batches: 4))
        {
            await _pgSink.WriteAsync(Legacy(batch));
            await chSink.WriteAsync(Legacy(batch));
        }

        // Nothing rolled up yet on ClickHouse: the history is blank until the backfill runs.
        var before = await chReads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(t0, t0 + 12 * Bucket)), 1);
        Assert.Equal(0, before[0].Count);

        await PostgresRollupBackfill.RunAsync(_store, _conn, NewFold);
        var first = await ClickHouseRollupBackfill.RunAsync(ch, NewFold);
        Assert.Equal(4 * 90, first.Spans);
        Assert.Equal(4 * 40, first.Logs);
        await AssertParity(chReads, project, services[1], t0);

        await PostgresRollupBackfill.RunAsync(_store, _conn, NewFold);
        var second = await ClickHouseRollupBackfill.RunAsync(ch, NewFold);
        Assert.Equal((first.Spans, first.Logs, first.RollupRows), (second.Spans, second.Logs, second.RollupRows));
        await AssertParity(chReads, project, services[1], t0);

        await Optimize(ch);
        await AssertParity(chReads, project, services[1], t0);
    }

    /// <summary>
    /// TOBS-156: agents a year slow and two days fast chart when their data arrived on both tiers, through the live
    /// rollup and through each tier's backfill, and every rollup-shaped read agrees, including ClickHouse's top
    /// operations, which it answers from raw rows keyed on the same chart time.
    /// </summary>
    [Fact]
    public async Task Skewed_agent_clocks_chart_the_same_on_both_tiers_live_and_backfilled()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var t0 = Origin();
        var batches = SkewedBatches(project, services, t0, minutes: 12);
        foreach (var batch in batches)
        {
            await _pgSink.WriteAsync(batch);
            await fx.Sink.WriteAsync(batch);
        }
        await AssertParity(fx.Reads, project, services[1], t0);
        await AssertParity(fx.Reads, project, services[2], t0);

        // Not vacuous: everything charts inside the window, and the skewed agents' own times hold nothing.
        var window = new TimeWindow(t0, t0 + 12 * Bucket);
        var spans = batches.Sum(b => b.Spans.Count);
        Assert.Equal(spans, (await fx.Reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
        Assert.Equal(spans, (await fx.Reads.GetTopOperationsAsync(new SpanQuery(project, window))).Sum(o => o.Count));
        foreach (var offset in AgentClockOffsets.Where(o => o != 0))
        {
            var own = new TimeWindow(t0 + offset - Bucket, t0 + offset + 13 * Bucket);
            Assert.Equal(0, (await fx.Reads.GetSpanSeriesAsync(new SpanQuery(project, own), 1))[0].Count);
            Assert.Empty(await fx.Reads.GetTopOperationsAsync(new SpanQuery(project, own)));
        }

        // The same telemetry stored before either tier had a rollup, backfilled by each tier's own one-shot.
        var legacy = Guid.NewGuid();
        var ch = await fx.CreateEnsuredDatabaseAsync("skew_backfill");
        var chSink = new ClickHouseEventSink(ch);
        var chReads = new ClickHouseObservabilityStore(ch, _pg);
        foreach (var batch in SkewedBatches(legacy, services, t0, minutes: 12))
        {
            await _pgSink.WriteAsync(Legacy(batch));
            await chSink.WriteAsync(Legacy(batch));
        }
        await PostgresRollupBackfill.RunAsync(_store, _conn, NewFold);
        var folded = await ClickHouseRollupBackfill.RunAsync(ch, NewFold);
        Assert.Equal(spans, folded.Spans);
        await AssertParity(chReads, legacy, services[1], t0);
        Assert.Equal(spans, (await chReads.GetSpanSeriesAsync(new SpanQuery(legacy, window), 1))[0].Count);
        await Optimize(ch);
        await AssertParity(chReads, legacy, services[2], t0);
    }

    /// <summary>
    /// TOBS-170: live rollup rows an evaluator from before TOBS-156 wrote hold a skewed agent's events at their own
    /// times. Neither tier's backfill may count those events again where they chart today: Postgres reconciles against
    /// where the old rows put them, and ClickHouse folds only raw rows the live rollup never counted (rolled_up = 0).
    /// </summary>
    [Fact]
    public async Task Live_rows_from_before_chart_time_are_counted_once_by_both_backfills()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var t0 = Origin();
        var ch = await fx.CreateEnsuredDatabaseAsync("skew_prechart");
        var chSink = new ClickHouseEventSink(ch);
        var chReads = new ClickHouseObservabilityStore(ch, _pg);
        // Stored before the rollup existed, then admitted by an evaluator from before TOBS-156, then admitted today.
        var legacy = SkewedBatches(project, services, t0, minutes: 4, attributeBytes: false, seed: 1701);
        var old = SkewedBatches(project, services, t0 + 4 * Bucket, minutes: 4, attributeBytes: false, seed: 1702);
        var today = SkewedBatches(project, services, t0 + 8 * Bucket, minutes: 4, attributeBytes: false, seed: 1703);
        foreach (var batch in legacy.Select(Legacy).Concat(old.Select(PreChartTime)).Concat(today))
        {
            await _pgSink.WriteAsync(batch);
            await chSink.WriteAsync(batch);
        }

        await PostgresRollupBackfill.RunAsync(_store, _conn, NewFold);
        var folded = await ClickHouseRollupBackfill.RunAsync(ch, NewFold);
        Assert.Equal(legacy.Sum(b => b.Spans.Count), folded.Spans);

        // Charted now: the old history's honest agent, and all of the other two, each once.
        var window = new TimeWindow(t0, t0 + 12 * Bucket);
        var charted = old.Sum(b => b.Spans.Count(s => s.ServiceId == services[0]))
                      + today.Sum(b => b.Spans.Count) + legacy.Sum(b => b.Spans.Count);
        Assert.Equal(charted, (await _pg.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
        Assert.Equal(charted, (await chReads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
        // Every rollup read agrees across the tiers, issue sessions and the latency maximum included: neither backfill
        // restates them for events the live rollup already holds at their own time. Not top operations, which this
        // tier answers from raw rows at chart time (TOBS-159), while the floor's live rollup still holds the old
        // history's skewed events where the old evaluator counted them; no backfill changes either.
        await AssertParity(chReads, project, services[1], t0, topOperations: false);
        await AssertParity(chReads, project, services[2], t0, topOperations: false);

        // The old history's fast agent still sits two days ahead, where its live rows put it, on both tiers.
        var ahead = new TimeWindow(t0 + AgentClockOffsets[2], t0 + AgentClockOffsets[2] + 12 * Bucket);
        var fast = old.Sum(b => b.Spans.Count(s => s.ServiceId == services[2]));
        Assert.Equal(fast, (await _pg.GetSpanSeriesAsync(new SpanQuery(project, ahead), 1))[0].Count);
        Assert.Equal(fast, (await chReads.GetSpanSeriesAsync(new SpanQuery(project, ahead), 1))[0].Count);
    }

    internal static RollupFold NewFold()
    {
        var accum = new RollupAccumulator();
        return new RollupFold(accum.AddStoredSpan, accum.AddStoredLog, accum.Build);
    }

    private async Task AssertParity(ClickHouseObservabilityStore ch, Guid project, Guid service, long t0, bool topOperations = true)
    {
        var windows = new[]
        {
            new TimeWindow(t0, t0 + 12 * Bucket),                                   // aligned to the rollup buckets
            new TimeWindow(t0 + 37_000_000_000, t0 + 7 * Bucket + 11_000_000_000),  // unaligned edges
            new TimeWindow(t0 - 5 * Bucket, t0 + 20 * Bucket),                      // wider than the data
        };
        var scopes = new Guid?[] { null, service };
        var compared = 0;
        foreach (var window in windows)
        foreach (var buckets in new[] { 1, 5, 12, 60 })
        {
            foreach (var svc in scopes)
            {
                var q = new SpanQuery(project, window, svc);
                Assert.Equal(await _pg.GetSpanSeriesAsync(q, buckets), await ch.GetSpanSeriesAsync(q, buckets));
                Assert.Equal(
                    Flatten(await _pg.GetOperationSeriesAsync(q, buckets, limit: 4)),
                    Flatten(await ch.GetOperationSeriesAsync(q, buckets, limit: 4)));
                compared++;
            }

            Assert.Equal(
                Flatten(await _pg.GetIssueSeriesAsync(project, window, buckets)),
                Flatten(await ch.GetIssueSeriesAsync(project, window, buckets)));
        }

        // The Overview's totals (TOBS-140): distinct sessions across every Issue, and the request count with its
        // failures from the one latency read.
        foreach (var window in windows)
        {
            Assert.Equal(await _pg.GetIssueSessionCountAsync(project, window), await ch.GetIssueSessionCountAsync(project, window));
            foreach (var svc in scopes)
            {
                var q = new SpanQuery(project, window, svc);
                var (pg, chl) = (await _pg.GetLatencyPercentilesAsync(q), await ch.GetLatencyPercentilesAsync(q));
                Assert.Equal((pg.Count, pg.ErrorCount), (chl.Count, chl.ErrorCount));
            }
        }

        // Top operations: the floor serves them from the rollup, ClickHouse from an exact raw GROUP BY. Over a
        // bucket-aligned window the two must agree. Ties are ordered by each engine's own string collation, so
        // compare in one canonical order.
        var aligned = new SpanQuery(project, windows[0]);
        if (topOperations)
            Assert.Equal(Canonical(await _pg.GetTopOperationsAsync(aligned)), Canonical(await ch.GetTopOperationsAsync(aligned)));
        Assert.Equal(windows.Length * 4 * scopes.Length, compared);
    }

    private static List<OperationStat> Canonical(IEnumerable<OperationStat> ops) =>
        ops.OrderByDescending(o => o.Count).ThenBy(o => o.Operation, StringComparer.Ordinal).ToList();

    private static List<string> Flatten(IEnumerable<OperationSeries> series) =>
        series.Select(o => $"{o.Operation}|{o.Count}|{o.ErrorCount}|{o.P95Nano}|{string.Join(",", o.Buckets)}").ToList();

    private static List<string> Flatten(IEnumerable<IssueSeries> series) =>
        series.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
            .Select(i => $"{i.Fingerprint}|{i.Sessions}|{string.Join(",", i.Buckets)}").ToList();

    internal static async Task Optimize(string connectionString)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        foreach (var table in ClickHouseRollupSchema.RollupTables.SelectMany(t => new[] { t, ClickHouseRollupSchema.Backfill(t) }))
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"OPTIMIZE TABLE {table} FINAL";
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
