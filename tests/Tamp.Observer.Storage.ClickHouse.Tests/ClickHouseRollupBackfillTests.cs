using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using static Tamp.Observer.Tests.Shared.SeededTelemetry;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// The ClickHouse rollup backfill (TOBS-66): it folds only telemetry the live rollup never counted, a re-run
/// changes nothing, it honours the rollup retention window, and each run rebuilds rather than adds. Each test owns
/// an isolated database because the backfill rebuilds tier-wide tables.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ClickHouseRollupBackfillTests(ClickHouseFixture fx)
{
    private static readonly Guid[] Services = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

    private static long Origin() => ClickHouseRollupTests.RecentBucket() - 90 * Bucket;

    /// <summary>The reference: a project whose every batch was rolled up live. Bytes are off throughout, since a
    /// backfill has no payload to measure.</summary>
    private static async Task<Guid> WriteAllLive(ClickHouseEventSink sink, long t0)
    {
        var project = Guid.NewGuid();
        foreach (var batch in Batches(project, Services, t0, minutes: 30, batches: 4, attributeBytes: false))
            await sink.WriteAsync(batch);
        return project;
    }

    [Fact]
    public async Task Mixed_history_backfills_to_exactly_the_all_live_rollup_and_a_rerun_changes_nothing()
    {
        var db = await fx.CreateEnsuredDatabaseAsync("backfill_mixed");
        var sink = new ClickHouseEventSink(db);
        var reads = new ClickHouseObservabilityStore(db, NoSystemOfRecord.Instance);
        var t0 = Origin();
        var reference = await WriteAllLive(sink, t0);

        // The same input for another project, but only the last two batches were admitted with the live rollup:
        // the first two predate it.
        var mixed = Guid.NewGuid();
        var batches = Batches(mixed, Services, t0, minutes: 30, batches: 4, attributeBytes: false);
        for (var i = 0; i < batches.Count; i++)
            await sink.WriteAsync(i < 2 ? Legacy(batches[i]) : batches[i]);

        var window = new TimeWindow(t0, t0 + 30 * Bucket);
        Assert.NotEqual(await Snapshot(reads, reference, window), await Snapshot(reads, mixed, window)); // history missing

        var first = await ClickHouseRollupBackfill.RunAsync(db, RollupParityTests.NewFold);
        Assert.Equal(2 * 90, first.Spans);   // only the two legacy batches: live rows are never refolded
        Assert.Equal(2 * 40, first.Logs);
        Assert.True(first.RollupRows > 0);
        Assert.Equal(await Snapshot(reads, reference, window), await Snapshot(reads, mixed, window));

        var second = await ClickHouseRollupBackfill.RunAsync(db, RollupParityTests.NewFold);
        Assert.Equal((first.Spans, first.Logs, first.RollupRows), (second.Spans, second.Logs, second.RollupRows));
        Assert.Equal(await Snapshot(reads, reference, window), await Snapshot(reads, mixed, window));

        // Live admission after the backfill adds on top without disturbing the backfilled history.
        var late = Batches(mixed, Services, t0, minutes: 30, batches: 1, attributeBytes: false, seed: 7)[0];
        await sink.WriteAsync(late);
        await ClickHouseRollupBackfill.RunAsync(db, RollupParityTests.NewFold);
        var after = await reads.GetSpanSeriesAsync(new SpanQuery(mixed, window), 1);
        var refTotal = (await reads.GetSpanSeriesAsync(new SpanQuery(reference, window), 1))[0].Count;
        Assert.Equal(refTotal + 90, after[0].Count);
    }

    [Fact]
    public async Task Events_older_than_the_rollup_retention_are_not_folded()
    {
        // Raw rows are kept by receipt (TOBS-137): a long raw window keeps the 40-day-old receipt below, so only the
        // rollup cutoff decides whether it is folded.
        var db = await fx.CreateEnsuredDatabaseAsync("backfill_retention", retentionDays: 90);
        var sink = new ClickHouseEventSink(db);
        var reads = new ClickHouseObservabilityStore(db, NoSystemOfRecord.Instance);
        var project = Guid.NewGuid();
        var now = ClickHouseRollupTests.RecentBucket();
        var old = now - 40L * 86_400_000_000_000L; // 40 days ago
        var recent = now - 2 * Bucket;
        // Received when it happened, by an honest clock: a span received now would chart now (TOBS-156).
        var oldSpan = Rows.Span(project, Services[0], Guid.NewGuid(), "t", "op", old, 10, 0);
        oldSpan.ReceivedAt = DateTimeOffset.FromUnixTimeMilliseconds(old / 1_000_000);
        await sink.WriteAsync(new AdmittedBatch([], [], [],
        [
            oldSpan,
            Rows.Span(project, Services[0], Guid.NewGuid(), "t", "op", recent, 10, 2, "fp", Rows.Session("s1")),
        ],
        [Rows.Log(project, Services[0], Guid.NewGuid(), null, "e", recent + 1, 17, "fp")], []));

        var result = await ClickHouseRollupBackfill.RunAsync(db, RollupParityTests.NewFold, retentionDays: 30, nowUnixNano: now);
        Assert.Equal(1, result.Spans);
        Assert.Equal(1, result.Logs);
        Assert.Equal(now - 30L * 86_400_000_000_000L - ClockSkewTolerance.Default.PastNano, result.CutoffUnixNano);

        var all = new TimeWindow(old - Bucket, now + Bucket);
        Assert.Equal(1, (await reads.GetSpanSeriesAsync(new SpanQuery(project, all), 1))[0].Count);
        var issue = Assert.Single(await reads.GetIssueSeriesAsync(project, all, 1));
        Assert.Equal([2L], issue.Buckets);
        Assert.Equal(1, issue.Sessions);
        Assert.Equal("op", Assert.Single(await reads.GetOperationSeriesAsync(new SpanQuery(project, all), 1)).Operation);

        // A wider window picks the old event up on the next run.
        var wider = await ClickHouseRollupBackfill.RunAsync(db, RollupParityTests.NewFold, retentionDays: 60, nowUnixNano: now);
        Assert.Equal(2, wider.Spans);
        Assert.Equal(2, (await reads.GetSpanSeriesAsync(new SpanQuery(project, all), 1))[0].Count);
    }

    [Fact]
    public async Task Each_run_rebuilds_the_backfill_rather_than_adding_to_it()
    {
        var db = await fx.CreateEnsuredDatabaseAsync("backfill_rebuild");
        var sink = new ClickHouseEventSink(db);
        var reads = new ClickHouseObservabilityStore(db, NoSystemOfRecord.Instance);
        var project = Guid.NewGuid();
        var now = ClickHouseRollupTests.RecentBucket();
        var at = now - 3 * Bucket;
        await sink.WriteAsync(new AdmittedBatch([], [], [],
            [Rows.Span(project, Services[0], Guid.NewGuid(), "t", "op", at, 10, 0)], [], []));
        var window = new TimeWindow(at, at + Bucket);

        await ClickHouseRollupBackfill.RunAsync(db, RollupParityTests.NewFold, nowUnixNano: now);
        Assert.Equal(1, (await reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);

        // A run that finds nothing in its window leaves the backfill empty: the previous result is replaced.
        var none = await ClickHouseRollupBackfill.RunAsync(db, RollupParityTests.NewFold, retentionDays: 1, nowUnixNano: now + 10L * 86_400_000_000_000L);
        Assert.Equal(new RollupBackfillResult(0, 0, 0, none.CutoffUnixNano), none);
        Assert.Equal(0, (await reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
    }

    [Fact]
    public async Task Missing_backfill_tables_degrade_to_the_live_rollup_and_a_missing_live_rollup_reads_empty()
    {
        // TOBS-79: the API upgraded before the evaluator created the _backfill twins.
        var db = await fx.CreateEnsuredDatabaseAsync("backfill_absent");
        var sink = new ClickHouseEventSink(db);
        var reads = new ClickHouseObservabilityStore(db, NoSystemOfRecord.Instance);
        var t0 = Origin();
        var project = await WriteAllLive(sink, t0);
        var window = new TimeWindow(t0, t0 + 30 * Bucket);

        var withTwins = await Snapshot(reads, project, window);
        var live = await reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1);
        Assert.True(live[0].Count > 0);

        foreach (var table in ClickHouseRollupSchema.RollupTables)
            await ExecuteAsync(db, $"DROP TABLE {ClickHouseRollupSchema.Backfill(table)}");

        Assert.Equal(withTwins, await Snapshot(reads, project, window));
        Assert.Equal(live[0].Count, (await reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);

        // Fresh install: the live rollup is missing too. Empty, not an error.
        foreach (var table in ClickHouseRollupSchema.RollupTables)
            await ExecuteAsync(db, $"DROP TABLE {table}");
        Assert.All(await reads.GetSpanSeriesAsync(new SpanQuery(project, window), 3), b => Assert.Equal(0, b.Count));
        Assert.Empty(await reads.GetOperationSeriesAsync(new SpanQuery(project, window), 3));
        Assert.Empty(await reads.GetIssueSeriesAsync(project, window, 3));
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var conn = new global::ClickHouse.Client.ADO.ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string> Snapshot(ClickHouseObservabilityStore reads, Guid project, TimeWindow window)
    {
        var spans = await reads.GetSpanSeriesAsync(new SpanQuery(project, window), 10);
        var ops = await reads.GetOperationSeriesAsync(new SpanQuery(project, window), 10);
        var issues = await reads.GetIssueSeriesAsync(project, window, 10);
        return string.Join("\n",
            string.Join(";", spans.Select(b => $"{b.StartUnixNano - window.StartUnixNano}:{b.Count}:{b.ErrorCount}:{b.P95Nano}:{b.Bytes}")),
            string.Join(";", ops.Select(o => $"{o.Operation}:{o.Count}:{o.ErrorCount}:{o.P95Nano}:{string.Join(",", o.Buckets.Select(b => b.Count))}")),
            string.Join(";", issues.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
                .Select(i => $"{i.Fingerprint}:{i.Sessions}:{string.Join(",", i.Buckets)}")));
    }
}
