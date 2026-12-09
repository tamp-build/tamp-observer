using Tamp.Observer.Tests.Shared;
using ClickHouse.Client.ADO;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Testcontainers.PostgreSql;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.SeededTelemetry;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// On the same input, the ClickHouse rollup reads agree with the Postgres floor, both for the rollup maintained
/// on admit (TOBS-25 stage 5) and for the rollup rebuilt from stored telemetry by each tier's backfill (TOBS-66).
/// Every series read is compared for exact equality over aligned and unaligned windows, with and without a service
/// filter, at several resolutions, and again after ClickHouse has been forced to merge.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class RollupParityTests(ClickHouseFixture fx) : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();
    private IDocumentStore _store = null!;
    private MartenEventSink _pgSink = null!;
    private MartenObservabilityStore _pg = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var conn = _postgres.GetConnectionString();
        await RollupSchema.EnsureAsync(conn);
        _store = ObserverStore.For(conn);
        _pgSink = new MartenEventSink(_store);
        _pg = new MartenObservabilityStore(_store, conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await _postgres.DisposeAsync();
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
    }

    /// <summary>
    /// TOBS-66 acceptance: telemetry stored before either tier had a rollup, then backfilled on each tier by its
    /// own one-shot (the Postgres fold over Marten documents, the ClickHouse backfill over its raw tables), reads the
    /// same on both. A second ClickHouse run changes nothing.
    /// </summary>
    [Fact]
    public async Task ClickHouse_backfill_matches_the_Postgres_backfill_and_a_rerun_changes_nothing()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var t0 = Origin();
        var ch = await fx.CreateEnsuredDatabaseAsync("parity_backfill");
        var chSink = new ClickHouseEventSink(ch);
        var chReads = new ClickHouseObservabilityStore(ch);
        foreach (var batch in Batches(project, services, t0, minutes: 12, batches: 4))
        {
            await _pgSink.WriteAsync(Legacy(batch));
            await chSink.WriteAsync(Legacy(batch));
        }

        // Nothing rolled up yet on ClickHouse: the history is blank until the backfill runs.
        var before = await chReads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(t0, t0 + 12 * Bucket)), 1);
        Assert.Equal(0, before[0].Count);

        await PostgresBackfill(project);
        var first = await ClickHouseRollupBackfill.RunAsync(ch, NewFold);
        Assert.Equal(4 * 90, first.Spans);
        Assert.Equal(4 * 40, first.Logs);
        await AssertParity(chReads, project, services[1], t0);

        var second = await ClickHouseRollupBackfill.RunAsync(ch, NewFold);
        Assert.Equal((first.Spans, first.Logs, first.RollupRows), (second.Spans, second.Logs, second.RollupRows));
        await AssertParity(chReads, project, services[1], t0);

        await Optimize(ch);
        await AssertParity(chReads, project, services[1], t0);
    }

    internal static RollupFold NewFold()
    {
        var accum = new RollupAccumulator();
        return new RollupFold(accum.AddStoredSpan, accum.AddStoredLog, accum.Build);
    }

    // The Postgres floor's backfill, as the evaluator's rollup-backfill one-shot does it, scoped to one project.
    private async Task PostgresBackfill(Guid project)
    {
        var accum = new RollupAccumulator();
        await using (var q = _store.QuerySession())
        {
            foreach (var s in await q.Query<IngestedSpan>().Where(s => s.ProjectId == project).ToListAsync())
                accum.AddStoredSpan(s);
            foreach (var l in await q.Query<IngestedLog>().Where(l => l.ProjectId == project).ToListAsync())
                accum.AddStoredLog(l);
        }
        await _pgSink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], accum.Build()));
    }

    private async Task AssertParity(ClickHouseObservabilityStore ch, Guid project, Guid service, long t0)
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

        // Top operations: the floor serves them from the rollup, ClickHouse from an exact raw GROUP BY. Over a
        // bucket-aligned window the two must agree. Ties are ordered by each engine's own string collation, so
        // compare in one canonical order.
        var aligned = new SpanQuery(project, windows[0]);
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
