using Tamp.Observer.Tests.Shared;
using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Tests.Shared.SeededTelemetry;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// The Postgres floor's rollup backfill (TOBS-74), held to the ClickHouse backfill's guarantees (TOBS-66): it adds
/// only what the live rollup never counted, a re-run changes nothing, live admission after a run is not counted
/// twice, a window that is part backfilled and part live converges on a clean run, it honours the rollup retention,
/// each run rebuilds rather than adds, and a failed or concurrent run never disturbs the last good result. Each test
/// owns a fresh database because the backfill rebuilds database-wide tables.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresRollupBackfillTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const long Day = 86_400_000_000_000L;
    private static readonly Guid[] Services = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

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

    private static RollupFold NewFold()
    {
        var accum = new RollupAccumulator();
        return new RollupFold(accum.AddStoredSpan, accum.AddStoredLog, accum.Build);
    }

    private Task<RollupBackfillResult> Backfill(int retentionDays = PostgresRollupBackfill.DefaultRetentionDays, long? now = null) =>
        PostgresRollupBackfill.RunAsync(_store, _conn, NewFold, retentionDays, now);

    // A whole-bucket origin comfortably inside the default rollup retention.
    private static long Origin()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        return now - now % Bucket - 90 * Bucket;
    }

    /// <summary>The reference: a project whose every batch was rolled up live. Bytes are off throughout, since a
    /// backfill has no payload to measure.</summary>
    private async Task<Guid> WriteAllLive(long t0)
    {
        var project = Guid.NewGuid();
        foreach (var batch in Batches(project, Services, t0, minutes: 30, batches: 4, attributeBytes: false))
            await _sink.WriteAsync(batch);
        return project;
    }

    [Fact]
    public async Task Mixed_history_backfills_to_exactly_the_all_live_rollup_and_a_rerun_changes_nothing()
    {
        var t0 = Origin();
        var window = new TimeWindow(t0, t0 + 30 * Bucket);
        var reference = await WriteAllLive(t0);

        // The same input for another project, but only the last two batches were admitted with the live rollup: the
        // first two predate it. The live batches carry no marker of any kind, exactly like telemetry admitted by an
        // evaluator released before this backfill existed.
        var mixed = Guid.NewGuid();
        var batches = Batches(mixed, Services, t0, minutes: 30, batches: 4, attributeBytes: false);
        for (var i = 0; i < batches.Count; i++)
            await _sink.WriteAsync(i < 2 ? Legacy(batches[i]) : batches[i]);
        Assert.NotEqual(await Snapshot(_reads, reference, window), await Snapshot(_reads, mixed, window)); // history missing

        var live = await LiveTotalsAsync();
        var first = await Backfill();
        Assert.Equal(8 * 90, first.Spans);    // every stored span is reconciled, both projects
        Assert.Equal(8 * 40, first.Logs);
        Assert.True(first.RollupRows > 0);
        Assert.Equal(await Snapshot(_reads, reference, window), await Snapshot(_reads, mixed, window));
        Assert.Equal(live, await LiveTotalsAsync()); // the live rollup is only ever read
        var (twinEvents, _) = await TwinTotalsAsync();
        Assert.Equal(2 * 90 + 2 * 40, twinEvents);   // and the twins hold exactly the two legacy batches

        var second = await Backfill();
        Assert.Equal(first with { CutoffUnixNano = 0 }, second with { CutoffUnixNano = 0 });
        Assert.Equal(await Snapshot(_reads, reference, window), await Snapshot(_reads, mixed, window));

        // Live admission after the backfill adds on top without disturbing the backfilled history, and a further run
        // does not count it again.
        var late = Batches(mixed, Services, t0, minutes: 30, batches: 1, attributeBytes: false, seed: 7)[0];
        await _sink.WriteAsync(late);
        var refTotal = (await _reads.GetSpanSeriesAsync(new SpanQuery(reference, window), 1))[0].Count;
        Assert.Equal(refTotal + 90, (await _reads.GetSpanSeriesAsync(new SpanQuery(mixed, window), 1))[0].Count);
        await Backfill();
        Assert.Equal(refTotal + 90, (await _reads.GetSpanSeriesAsync(new SpanQuery(mixed, window), 1))[0].Count);
        Assert.Equal((2 * 90 + 2 * 40, 0L), await TwinTotalsAsync());
    }

    [Fact]
    public async Task A_half_backfilled_half_live_window_converges_on_a_clean_run()
    {
        var t0 = Origin();
        var window = new TimeWindow(t0, t0 + 30 * Bucket);
        var reference = await WriteAllLive(t0);

        // Backfilled while only the first legacy batch existed, then live and further legacy history interleave
        // across the same buckets (a late replay of old telemetry, say) before the next run.
        var half = Guid.NewGuid();
        var halfBatches = Batches(half, Services, t0, minutes: 30, batches: 4, attributeBytes: false);
        await _sink.WriteAsync(Legacy(halfBatches[0]));
        await Backfill();
        await _sink.WriteAsync(halfBatches[1]);
        await _sink.WriteAsync(Legacy(halfBatches[2]));
        await _sink.WriteAsync(halfBatches[3]);
        Assert.NotEqual(await Snapshot(_reads, reference, window), await Snapshot(_reads, half, window));

        // The same history written in full before a single, clean run.
        var clean = Guid.NewGuid();
        var cleanBatches = Batches(clean, Services, t0, minutes: 30, batches: 4, attributeBytes: false);
        for (var i = 0; i < cleanBatches.Count; i++)
            await _sink.WriteAsync(i % 2 == 0 ? Legacy(cleanBatches[i]) : cleanBatches[i]);

        await Backfill();
        var expected = await Snapshot(_reads, reference, window);
        Assert.Equal(expected, await Snapshot(_reads, half, window));
        Assert.Equal(expected, await Snapshot(_reads, clean, window));

        await Backfill();
        Assert.Equal(expected, await Snapshot(_reads, half, window));
        Assert.Equal(expected, await Snapshot(_reads, clean, window));
    }

    [Fact]
    public async Task History_an_earlier_release_folded_into_the_live_rollup_is_not_added_again()
    {
        var t0 = Origin();
        var window = new TimeWindow(t0, t0 + 30 * Bucket);
        var reference = await WriteAllLive(t0);

        // Legacy history, then the earlier one-shot: one fold of every stored event added into the live rollup.
        var project = Guid.NewGuid();
        foreach (var batch in Batches(project, Services, t0, minutes: 30, batches: 4, attributeBytes: false))
            await _sink.WriteAsync(Legacy(batch));
        var old = NewFold();
        await using (var q = _store.QuerySession())
        {
            foreach (var s in await q.Query<IngestedSpan>().Where(s => s.ProjectId == project).ToListAsync())
                old.AddSpan(s);
            foreach (var l in await q.Query<IngestedLog>().Where(l => l.ProjectId == project).ToListAsync())
                old.AddLog(l);
        }
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], old.Build()));
        var expected = await Snapshot(_reads, reference, window);
        Assert.Equal(expected, await Snapshot(_reads, project, window));

        await Backfill();
        Assert.Equal(expected, await Snapshot(_reads, project, window));
        // Nothing was left to add: of the twins only the session set, a dedup, re-states pairs the live set holds.
        foreach (var table in new[] { RollupSchema.SignalTable, RollupSchema.OperationTable, RollupSchema.IssueTable })
            Assert.Equal(0, await TwinRowsAsync(table));
    }

    [Fact]
    public async Task Events_older_than_the_rollup_retention_are_not_folded_and_the_twins_are_pruned_with_the_rollup()
    {
        var project = Guid.NewGuid();
        var now = Origin();
        var old = now - 40 * Day;
        var recent = now - 2 * Bucket;
        await _sink.WriteAsync(new AdmittedBatch([], [], [],
            [Span(project, "op", old, status: 0), Span(project, "op", recent, status: 2, fingerprint: "fp", session: "s1")],
            [Log(project, recent + 1, severity: 17, fingerprint: "fp")], []));

        var result = await Backfill(retentionDays: 30, now: now);
        Assert.Equal(1, result.Spans);
        Assert.Equal(1, result.Logs);
        // The cutoff allows the past clock-skew tolerance on top of the window, as the rollup prune does (TOBS-156).
        Assert.Equal(now - 30 * Day - ClockSkewTolerance.Default.PastNano, result.CutoffUnixNano);

        var all = new TimeWindow(old - Bucket, now + Bucket);
        Assert.Equal(1, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, all), 1))[0].Count);
        var issue = Assert.Single(await _reads.GetIssueSeriesAsync(project, all, 1));
        Assert.Equal([2L], issue.Buckets);
        Assert.Equal(1, issue.Sessions);
        Assert.Equal("op", Assert.Single(await _reads.GetOperationSeriesAsync(new SpanQuery(project, all), 1)).Operation);

        // A wider window picks the old event up on the next run.
        var wider = await Backfill(retentionDays: 60, now: now);
        Assert.Equal(2, wider.Spans);
        Assert.Equal(2, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, all), 1))[0].Count);

        // The rollup prune reaches the twins too, on the same cutoff.
        await RollupSchema.PruneAsync(_conn, cutoffNano: now - 30 * Day);
        Assert.Equal(1, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, all), 1))[0].Count);
        Assert.Equal(1, Assert.Single(await _reads.GetIssueSeriesAsync(project, all, 1)).Sessions);
        await RollupSchema.PruneAsync(_conn, cutoffNano: now);
        Assert.Equal(0, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, all), 1))[0].Count);
        Assert.Empty(await _reads.GetIssueSeriesAsync(project, all, 1));
    }

    [Fact]
    public async Task Each_run_rebuilds_the_backfill_rather_than_adding_to_it()
    {
        var project = Guid.NewGuid();
        var now = Origin();
        var at = now - 3 * Bucket;
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [Span(project, "op", at, status: 0)], [], []));
        var window = new TimeWindow(at, at + Bucket);

        await Backfill(now: now);
        Assert.Equal(1, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);

        // A run that finds nothing in its window leaves the backfill empty: the previous result is replaced.
        var none = await Backfill(retentionDays: 1, now: now + 10 * Day);
        Assert.Equal(new RollupBackfillResult(0, 0, 0, none.CutoffUnixNano), none);
        Assert.Equal(0, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
    }

    [Fact]
    public async Task A_failed_run_leaves_the_previous_backfill_in_place()
    {
        var t0 = Origin();
        var window = new TimeWindow(t0, t0 + 30 * Bucket);
        var project = Guid.NewGuid();
        foreach (var batch in Batches(project, Services, t0, minutes: 30, batches: 2, attributeBytes: false))
            await _sink.WriteAsync(Legacy(batch));
        // A second day of history, so the failing run below has already rebuilt part of the twins when it dies.
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [Span(project, "op", t0 - Day, status: 0)], [], []));

        await Backfill();
        var good = await Snapshot(_reads, project, window);
        Assert.NotEqual(0, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);

        var folds = 0;
        var failing = await Assert.ThrowsAsync<InvalidOperationException>(() => PostgresRollupBackfill.RunAsync(_store, _conn, () =>
        {
            if (++folds == 2) throw new InvalidOperationException("fold failed");
            return NewFold();
        }));
        Assert.Equal("fold failed", failing.Message);
        Assert.Equal(2, folds);
        Assert.Equal(good, await Snapshot(_reads, project, window));
    }

    [Fact]
    public async Task A_second_concurrent_run_is_refused()
    {
        var project = Guid.NewGuid();
        var now = Origin();
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [Span(project, "op", now - Bucket, status: 0)], [], []));

        await using (var holder = new NpgsqlConnection(_conn))
        {
            await holder.OpenAsync();
            await using var tx = await holder.BeginTransactionAsync();
            await using (var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@key)", holder, tx))
            {
                cmd.Parameters.AddWithValue("key", PostgresRollupBackfill.LockKey);
                await cmd.ExecuteNonQueryAsync();
            }
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => Backfill(now: now));
            Assert.Contains("already running", refused.Message);
        }

        Assert.Equal(1, (await Backfill(now: now)).Spans); // the lock is gone with the holder's transaction
    }

    [Fact]
    public async Task A_fresh_install_with_no_telemetry_backfills_nothing()
    {
        // No span or log was ever admitted: Marten has not created the document tables yet.
        var result = await Backfill();
        Assert.Equal((0L, 0L, 0L), (result.Spans, result.Logs, result.RollupRows));
    }

    [Fact]
    public async Task Missing_backfill_tables_degrade_to_the_live_rollup_and_a_missing_live_rollup_reads_empty()
    {
        // TOBS-79: the API upgraded before the evaluator created the _backfill twins.
        var t0 = Origin();
        var project = await WriteAllLive(t0);
        var window = new TimeWindow(t0, t0 + 30 * Bucket);

        var withTwins = await SnapshotOf(project, window);
        var live = await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1);
        Assert.True(live[0].Count > 0);
        Assert.NotNull(await RollupReads.IngestHealthSeriesAsync(_conn, window, 4));

        foreach (var table in RollupSchema.RollupTables)
            await ExecuteAsync($"DROP TABLE observer.{RollupSchema.Backfill(table)}");

        Assert.Equal(withTwins, await SnapshotOf(project, window));
        Assert.Equal(live[0].Count, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
        Assert.NotEmpty((await _reads.GetTopOperationsAsync(new SpanQuery(project, window))));
        var health = await RollupReads.IngestHealthSeriesAsync(_conn, window, 4);
        Assert.NotNull(health);
        Assert.True(health!.Sum(b => b.CountBySignal.Values.Sum()) > 0);

        // Fresh install: the live rollup is missing too. Empty, not an error.
        foreach (var table in RollupSchema.RollupTables)
            await ExecuteAsync($"DROP TABLE observer.{table}");
        Assert.All(await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 3), b => Assert.Equal(0, b.Count));
        Assert.Empty(await _reads.GetOperationSeriesAsync(new SpanQuery(project, window), 3));
        Assert.Empty(await _reads.GetTopOperationsAsync(new SpanQuery(project, window)));
        Assert.Empty(await _reads.GetIssueSeriesAsync(project, window, 3));
        Assert.Null(await RollupReads.IngestHealthSeriesAsync(_conn, window, 4));
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<string> SnapshotOf(Guid project, TimeWindow window)
    {
        var spans = await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 10);
        var ops = await _reads.GetOperationSeriesAsync(new SpanQuery(project, window), 10);
        var issues = await _reads.GetIssueSeriesAsync(project, window, 10);
        return string.Join("\n",
            string.Join(";", spans.Select(b => $"{b.StartUnixNano - window.StartUnixNano}:{b.Count}:{b.ErrorCount}:{b.P95Nano}:{b.Bytes}")),
            string.Join(";", ops.Select(o => $"{o.Operation}:{o.Count}:{o.ErrorCount}:{o.P95Nano}")),
            string.Join(";", issues.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
                .Select(i => $"{i.Fingerprint}:{i.Sessions}:{string.Join(",", i.Buckets)}")));
    }

    // Sum of event counts and bytes across the live signal rollup.
    private async Task<(long Events, long Bytes)> LiveTotalsAsync() => await TotalsAsync(RollupSchema.SignalTable);

    private async Task<(long Events, long Bytes)> TwinTotalsAsync() => await TotalsAsync(RollupSchema.Backfill(RollupSchema.SignalTable));

    private async Task<long> TwinRowsAsync(string table)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM observer.{RollupSchema.Backfill(table)}", conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task<(long Events, long Bytes)> TotalsAsync(string table)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            $"SELECT COALESCE(SUM(event_count), 0)::bigint, COALESCE(SUM(bytes), 0)::bigint FROM observer.{table}", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    private static IngestedSpan Span(Guid project, string name, long start, int status, string? fingerprint = null, string? session = null) => new()
    {
        ProjectId = project, ServiceId = Services[0], VersionId = Guid.NewGuid(), TraceId = "t", SpanId = Guid.NewGuid().ToString(),
        Name = name, StartUnixNano = start, EndUnixNano = start + 10, DurationNano = 10, StatusCode = status,
        Fingerprint = fingerprint, Attributes = session is null ? [] : new() { ["tamp.session.id"] = session },
        ReceiptId = "r", ReceivedAt = DateTimeOffset.FromUnixTimeMilliseconds(start / 1_000_000),
    };

    private static IngestedLog Log(Guid project, long time, int severity, string? fingerprint = null) => new()
    {
        ProjectId = project, ServiceId = Services[0], VersionId = Guid.NewGuid(), TimeUnixNano = time, SeverityNumber = severity,
        Body = "b", Fingerprint = fingerprint, ReceiptId = "r", ReceivedAt = DateTimeOffset.FromUnixTimeMilliseconds(time / 1_000_000),
    };
}
