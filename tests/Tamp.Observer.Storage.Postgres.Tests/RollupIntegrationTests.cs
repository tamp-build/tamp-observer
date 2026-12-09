using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// Proves the materialized signal rollup (TOBS-25): the sink folds per-bucket deltas into the rollup table via
/// an atomic upsert, and GetSpanSeriesAsync serves counts/errors/p95/bytes from it, summed over the window.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RollupIntegrationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const long Bucket = 60_000_000_000L; // 60s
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

    [Fact]
    public async Task The_bucket_index_is_built_concurrently_and_an_invalid_one_is_rebuilt()
    {
        // TOBS-85: concurrent build is its own statement; a build interrupted midway leaves an invalid index that
        // IF NOT EXISTS would skip forever, so EnsureAsync detects it and recreates it.
        Assert.Contains("CONCURRENTLY", RollupSchema.BucketIndexSql(RollupSchema.SignalTable));
        Assert.True(await IndexValid(), "index should exist and be valid after the first ensure");
        var before = await IndexOid();

        // Simulate an interrupted CREATE INDEX CONCURRENTLY.
        await using (var conn = new Npgsql.NpgsqlConnection(_conn))
        {
            await conn.OpenAsync();
            await using var cmd = new Npgsql.NpgsqlCommand(
                "UPDATE pg_index SET indisvalid = false WHERE indexrelid = 'observer.observer_rollup_signal_bucket'::regclass", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        Assert.False(await IndexValid());

        await RollupSchema.EnsureAsync(_conn);

        Assert.True(await IndexValid());
        Assert.NotEqual(before, await IndexOid());

        // A valid index is left alone.
        var after = await IndexOid();
        await RollupSchema.EnsureAsync(_conn);
        Assert.Equal(after, await IndexOid());
    }

    private async Task<bool> IndexValid()
    {
        await using var conn = new Npgsql.NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "SELECT COALESCE((SELECT i.indisvalid FROM pg_index i WHERE i.indexrelid = to_regclass('observer.observer_rollup_signal_bucket')), false)", conn);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task<uint> IndexOid()
    {
        await using var conn = new Npgsql.NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "SELECT to_regclass('observer.observer_rollup_signal_bucket')::oid", conn);
        return Convert.ToUInt32(await cmd.ExecuteScalarAsync());
    }

    private static long[] Hist(long durationNano, long count)
    {
        var h = LatencyHistogram.Empty();
        for (var i = 0; i < count; i++) LatencyHistogram.Observe(h, durationNano);
        return h;
    }

    private async Task WriteSignal(Guid project, Guid service, long bucketStart, long events, long errors, long bytes, long durationNano)
    {
        var row = new SignalRollupRow(project, service, "span", bucketStart, events, errors, bytes,
            Hist(durationNano, events), LatencyHistogram.Empty());
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], new RollupDelta([row], [], [], [])));
    }

    private async Task WriteRollup(RollupDelta delta)
        => await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], delta));

    [Fact]
    public async Task Series_sums_buckets_and_upsert_increments()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var b0 = Bucket * 100;

        // Two writes to the SAME (service, signal, bucket) must add via ON CONFLICT, not overwrite.
        await WriteSignal(project, service, b0, events: 3, errors: 1, bytes: 300, durationNano: 2_000_000);
        await WriteSignal(project, service, b0, events: 2, errors: 0, bytes: 200, durationNano: 2_000_000);
        // A second bucket one minute later.
        await WriteSignal(project, service, b0 + Bucket, events: 4, errors: 2, bytes: 400, durationNano: 2_000_000);

        // One output bucket covering both rollup buckets: totals sum.
        var whole = await _reads.GetSpanSeriesAsync(
            new SpanQuery(project, new TimeWindow(b0, b0 + 2 * Bucket)), buckets: 1);
        Assert.Single(whole);
        Assert.Equal(9, whole[0].Count);       // 3 + 2 + 4
        Assert.Equal(3, whole[0].ErrorCount);  // 1 + 0 + 2
        Assert.Equal(900, whole[0].Bytes);     // 300 + 200 + 400
        // All samples are 2ms (2000µs) -> p95 in the [1024µs, 2048µs) band.
        Assert.InRange(whole[0].P95Nano, 1024L * 1000, 2048L * 1000);

        // Two output buckets: the per-bucket split is preserved.
        var split = await _reads.GetSpanSeriesAsync(
            new SpanQuery(project, new TimeWindow(b0, b0 + 2 * Bucket)), buckets: 2);
        Assert.Equal(2, split.Count);
        Assert.Equal(5, split[0].Count);  // first bucket: 3 + 2
        Assert.Equal(4, split[1].Count);  // second bucket
    }

    [Fact]
    public async Task Operation_and_issue_and_session_rollups_read_back()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var b0 = Bucket * 300;
        var window = new TimeWindow(b0, b0 + Bucket);

        // Two operations across two writes to the same bucket (must sum via upsert).
        await WriteRollup(new RollupDelta(
            [],
            [new OperationRollupRow(project, service, "GET /a", b0, 6, 1, Hist(2_000_000, 6)),
             new OperationRollupRow(project, service, "GET /b", b0, 2, 0, Hist(2_000_000, 2))],
            [new IssueRollupRow(project, service, "fp1", b0, 3)],
            [new IssueSessionRow(project, service, "fp1", "sess-1", b0 + 1),
             new IssueSessionRow(project, service, "fp1", "sess-2", b0 + 2)]));
        await WriteRollup(new RollupDelta(
            [],
            [new OperationRollupRow(project, service, "GET /a", b0, 4, 2, Hist(2_000_000, 4))],
            [new IssueRollupRow(project, service, "fp1", b0, 1)],
            [new IssueSessionRow(project, service, "fp1", "sess-1", b0 + 9)])); // duplicate session, GREATEST last_seen

        var ops = await _reads.GetTopOperationsAsync(new SpanQuery(project, window));
        Assert.Equal("GET /a", ops[0].Operation);
        Assert.Equal(10, ops[0].Count);      // 6 + 4
        Assert.Equal(3, ops[0].ErrorCount);  // 1 + 2

        var opSeries = await _reads.GetOperationSeriesAsync(new SpanQuery(project, window), buckets: 1);
        var a = opSeries.Single(o => o.Operation == "GET /a");
        Assert.Equal(10, a.Count);
        Assert.InRange(a.P95Nano, 1024L * 1000, 2048L * 1000); // 2ms band

        var issues = await _reads.GetIssueSeriesAsync(project, window, buckets: 1);
        var fp1 = issues.Single(i => i.Fingerprint == "fp1");
        Assert.Equal(4, fp1.Buckets[0]);  // 3 + 1 occurrences
        Assert.Equal(2, fp1.Sessions);    // sess-1 (deduped) + sess-2
    }

    /// <summary>TOBS-140: the Overview's "sessions hit an error" is the distinct sessions across every Issue, with
    /// the per-Issue windowing, not the sum of the per-Issue counts.</summary>
    [Fact]
    public async Task Issue_session_count_is_distinct_across_issues()
    {
        var project = Guid.NewGuid();
        var (svcA, svcB) = (Guid.NewGuid(), Guid.NewGuid());
        var b0 = Bucket * 400;
        var window = new TimeWindow(b0, b0 + Bucket);
        await WriteRollup(new RollupDelta([], [],
        [new IssueRollupRow(project, svcA, "fp1", b0, 2), new IssueRollupRow(project, svcA, "fp2", b0, 2)],
        [
            new IssueSessionRow(project, svcA, "fp1", "sess-1", b0 + 1),
            new IssueSessionRow(project, svcA, "fp2", "sess-1", b0 + 2),       // same session, second issue
            new IssueSessionRow(project, svcB, "fp1", "sess-1", b0 + 3),       // same session, other service
            new IssueSessionRow(project, svcA, "fp2", "sess-2", b0 + 4),
            new IssueSessionRow(project, svcA, "fp3", "sess-3", b0 - 5),       // last seen before the window
            new IssueSessionRow(project, svcA, "fp3", "sess-4", b0 + Bucket),  // at the window end: excluded
            new IssueSessionRow(Guid.NewGuid(), svcA, "fp1", "sess-9", b0 + 1), // another project
        ]));

        var perIssue = (await _reads.GetIssueSeriesAsync(project, window, buckets: 1)).Sum(i => i.Sessions);
        Assert.Equal(3, perIssue); // fp1: sess-1; fp2: sess-1, sess-2
        Assert.Equal(2, await _reads.GetIssueSessionCountAsync(project, window));

        // A later sighting moves sess-2's only pair out of the window; sess-1 still counts once.
        await WriteRollup(new RollupDelta([], [], [], [new IssueSessionRow(project, svcA, "fp2", "sess-2", b0 + 2 * Bucket)]));
        Assert.Equal(1, await _reads.GetIssueSessionCountAsync(project, window));
        Assert.Equal(0, await _reads.GetIssueSessionCountAsync(Guid.NewGuid(), window));
    }

    private static IngestedMetric Metric(Guid p, Guid s, string name, double v, long t) =>
        new() { ProjectId = p, ServiceId = s, Name = name, Value = v, TimeUnixNano = t, ReceiptId = "r", ReceivedAt = DateTimeOffset.UtcNow };

    [Fact]
    public async Task Metrics_latest_and_series_read_back()
    {
        var project = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var t0 = Bucket * 700;
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], null,
            [Metric(project, a, "sample.active_count", 10, t0), Metric(project, a, "sample.active_count", 25, t0 + Bucket)]));
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], null,
            [Metric(project, a, "up", 1, t0 + Bucket), Metric(project, b, "up", 0, t0 + Bucket)]));

        var latest = await _reads.GetLatestMetricsAsync(project, new TimeWindow(t0, t0 + 2 * Bucket));
        Assert.Equal(25, latest.Single(m => m.Name == "sample.active_count").Value); // newest wins
        Assert.Equal(2, latest.Count(m => m.Name == "up"));                      // per service
        Assert.Equal(1, latest.Single(m => m.Name == "up" && m.ServiceId == a).Value);
        Assert.Equal(0, latest.Single(m => m.Name == "up" && m.ServiceId == b).Value);

        var series = await _reads.GetMetricSeriesAsync(project, "sample.active_count", new TimeWindow(t0, t0 + 2 * Bucket), buckets: 2);
        Assert.Equal(2, series.Count);
        Assert.Equal(10, series[0].Value);
        Assert.Equal(25, series[1].Value);
    }

    [Fact]
    public async Task Telemetry_prune_removes_old_spans_logs_metrics_keeps_new()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var oldR = now.AddDays(-40);
        var t = Bucket * 1000;
        IngestedSpan Span(DateTimeOffset received) => new() { ProjectId = project, ServiceId = service, TraceId = "t", SpanId = Guid.NewGuid().ToString(), Name = "op", StartUnixNano = t, EndUnixNano = t + 1, DurationNano = 1, ReceiptId = "r", ReceivedAt = received };
        IngestedLog Log(DateTimeOffset received) => new() { ProjectId = project, ServiceId = service, TimeUnixNano = t, Body = "b", ReceiptId = "r", ReceivedAt = received };

        var oldMetric = Metric(project, service, "m", 1, t);
        oldMetric.ReceivedAt = oldR;
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [Span(oldR), Span(now)], [Log(oldR), Log(now)], [], null,
            [oldMetric, Metric(project, service, "m", 2, t)]));

        // Retention keys on received time (TOBS-137): the rows share one event time and differ only in when they arrived.
        var removed = await TelemetryRetention.PruneAsync(_conn, now.AddDays(-30));
        Assert.Equal(3, removed); // 1 span + 1 log + 1 metric received before the cutoff

        await using var q = _store.QuerySession();
        Assert.Equal(1, await q.Query<IngestedSpan>().Where(s => s.ProjectId == project).CountAsync());
        Assert.Equal(1, await q.Query<IngestedLog>().Where(l => l.ProjectId == project).CountAsync());
        Assert.Equal(1, await q.Query<IngestedMetric>().Where(m => m.ProjectId == project).CountAsync());
    }

    [Fact]
    public async Task Prune_removes_rows_before_cutoff()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var oldBucket = Bucket * 10;
        var newBucket = Bucket * 1000;
        await WriteSignal(project, service, oldBucket, events: 3, errors: 0, bytes: 0, durationNano: 1_000_000);
        await WriteSignal(project, service, newBucket, events: 4, errors: 0, bytes: 0, durationNano: 1_000_000);

        await RollupSchema.PruneAsync(_conn, cutoffNano: Bucket * 500);

        var oldWindow = await _reads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(oldBucket, oldBucket + Bucket)), 1);
        var newWindow = await _reads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(newBucket, newBucket + Bucket)), 1);
        Assert.Equal(0, oldWindow[0].Count); // pruned
        Assert.Equal(4, newWindow[0].Count); // retained
    }

    [Fact]
    public async Task Service_filter_scopes_the_series()
    {
        var project = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var b0 = Bucket * 200;
        await WriteSignal(project, a, b0, events: 5, errors: 0, bytes: 0, durationNano: 1_000_000);
        await WriteSignal(project, b, b0, events: 7, errors: 0, bytes: 0, durationNano: 1_000_000);

        var onlyA = await _reads.GetSpanSeriesAsync(
            new SpanQuery(project, new TimeWindow(b0, b0 + Bucket), a), buckets: 1);
        Assert.Equal(5, onlyA[0].Count);
    }

    [Fact]
    public async Task Ingest_health_sums_the_raw_bucket_wait_and_keeps_the_longest()
    {
        var b0 = Bucket * 100;
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        SignalRollupRow Span(long events, long waitNano) => new(
            project, service, "span", b0, events, 1, 10, LatencyHistogram.Empty(), LatencyHistogram.Empty(),
            Hist(waitNano, events), waitNano);
        // Same key twice: the wait histogram adds element-wise and the max keeps the larger wait (TOBS-33).
        await WriteRollup(new RollupDelta([Span(2, 4_000_000)], [], [], []));
        await WriteRollup(new RollupDelta([Span(3, 1_000_000)], [], [], []));
        // A metric row in the next bucket, written without any wait (the backfill shape).
        await WriteRollup(new RollupDelta([new SignalRollupRow(Guid.NewGuid(), Guid.NewGuid(), "metric", b0 + Bucket, 4, 0, 0,
            LatencyHistogram.Empty(), LatencyHistogram.Empty())], [], [], []));

        var series = await _reads.GetIngestHealthSeriesAsync(new TimeWindow(b0, b0 + 2 * Bucket), buckets: 2);
        Assert.NotNull(series);
        Assert.Equal(5, series[0].CountBySignal["span"]);
        Assert.Equal(2, series[0].ErrorCount);
        Assert.Equal(5, series[0].AdmitHist.Sum());
        Assert.Equal(4_000_000, series[0].AdmitMaxNano);
        Assert.Equal(4, series[1].CountBySignal["metric"]);
        Assert.Equal(0, series[1].AdmitHist.Sum());
    }

    [Fact]
    public async Task Ensure_adds_the_wait_columns_to_a_table_created_before_them()
    {
        // Recreate the signal table in its pre-TOBS-33 shape, then ensure again: the ALTER path must upgrade it in
        // place, and an upsert must add a wait into a row whose stored wait is NULL.
        await using (var conn = new Npgsql.NpgsqlConnection(_conn))
        {
            await conn.OpenAsync();
            await using var cmd = new Npgsql.NpgsqlCommand(@"
DROP TABLE observer.observer_rollup_signal;
CREATE TABLE observer.observer_rollup_signal (
    project_id uuid NOT NULL, service_id uuid NOT NULL, signal text NOT NULL, bucket_start bigint NOT NULL,
    event_count bigint NOT NULL DEFAULT 0, error_count bigint NOT NULL DEFAULT 0, bytes bigint NOT NULL DEFAULT 0,
    lat_hist bigint[] NOT NULL, fresh_hist bigint[] NOT NULL,
    PRIMARY KEY (project_id, service_id, signal, bucket_start));
INSERT INTO observer.observer_rollup_signal VALUES
    ('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002', 'log', 6000000000000, 7, 0, 0,
     array_fill(0::bigint, ARRAY[32]), array_fill(0::bigint, ARRAY[32]));", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        var window = new TimeWindow(Bucket * 100, Bucket * 101);
        Assert.Null(await RollupReads.IngestHealthSeriesAsync(_conn, window, 1)); // old shape: no wait columns yet

        await RollupSchema.EnsureAsync(_conn);
        // The evaluator widens the key the upserts conflict on before it writes (TOBS-161).
        await RollupSchema.EnsureDimensionKeysAsync(_conn);
        var before = await RollupReads.IngestHealthSeriesAsync(_conn, window, 1);
        Assert.Equal(7, before![0].CountBySignal["log"]);
        Assert.Equal(0, before[0].AdmitHist.Sum()); // NULL wait reads as no samples

        await WriteRollup(new RollupDelta([new SignalRollupRow(
            new Guid("00000000-0000-0000-0000-000000000001"), new Guid("00000000-0000-0000-0000-000000000002"), "log",
            Bucket * 100, 1, 0, 0, LatencyHistogram.Empty(), LatencyHistogram.Empty(), Hist(9_000_000, 1), 9_000_000)], [], [], []));
        var after = await RollupReads.IngestHealthSeriesAsync(_conn, window, 1);
        Assert.Equal(8, after![0].CountBySignal["log"]);
        Assert.Equal(1, after[0].AdmitHist.Sum());
        Assert.Equal(9_000_000, after[0].AdmitMaxNano);
    }

    [Fact]
    public async Task The_latency_maximum_merges_by_max_and_bounds_the_p95()
    {
        // TOBS-143: every span sits at 4.1-4.3 ms, near the floor of the [4.096, 8.192) ms band, so interpolating across
        // the band put p95 near 8 ms, above any span seen. The maximum, kept by GREATEST on upsert, bounds it.
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var b0 = Bucket * 100;
        SignalRollupRow Signal(long duration) => new(project, service, "span", b0, 10, 0, 0,
            Hist(duration, 10), LatencyHistogram.Empty(), LatMaxNano: duration);
        OperationRollupRow Op(long duration) => new(project, service, "GET /slow", b0, 10, 0, Hist(duration, 10), LatMaxNano: duration);
        await WriteRollup(new RollupDelta([Signal(4_300_000)], [Op(4_300_000)], [], []));
        await WriteRollup(new RollupDelta([Signal(4_100_000)], [Op(4_100_000)], [], []));

        var query = new SpanQuery(project, new TimeWindow(b0, b0 + Bucket));
        Assert.Equal(4_300_000, Assert.Single(await _reads.GetSpanSeriesAsync(query, 1)).P95Nano);
        var op = Assert.Single(await _reads.GetOperationSeriesAsync(query, 1));
        Assert.Equal(4_300_000, op.P95Nano);
        Assert.Equal(4_300_000, Assert.Single(op.Buckets).P95Nano);

        // A rollup without the column (an API upgraded before the evaluator's schema ensure) still reads, unbounded.
        await ExecAsync(string.Join("\n", new[] { RollupSchema.SignalTable, RollupSchema.OperationTable }
            .SelectMany(t => new[] { t, RollupSchema.Backfill(t) })
            .Select(t => $"ALTER TABLE observer.{t} DROP COLUMN lat_max;")));
        var unbounded = Assert.Single(await _reads.GetSpanSeriesAsync(query, 1)).P95Nano;
        Assert.True(unbounded > 4_300_000, $"p95 {unbounded} should be the unclamped interpolation");
        Assert.Equal(unbounded, Assert.Single(await _reads.GetOperationSeriesAsync(query, 1)).P95Nano);

        // Ensuring adds it back in place; the rows written before it read 0, "not recorded", until a new upsert.
        await RollupSchema.EnsureAsync(_conn);
        Assert.Equal(unbounded, Assert.Single(await _reads.GetSpanSeriesAsync(query, 1)).P95Nano);
        await WriteRollup(new RollupDelta([Signal(4_200_000)], [], [], []));
        Assert.Equal(4_200_000, Assert.Single(await _reads.GetSpanSeriesAsync(query, 1)).P95Nano);
    }

    private async Task ExecAsync(string sql)
    {
        await using var conn = new Npgsql.NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Retention_pass_prunes_and_records_its_status()
    {
        var now = DateTimeOffset.UtcNow;
        var old = RetentionRunner.CutoffNano(now, TimeSpan.FromDays(100));
        await WriteSignal(Guid.NewGuid(), Guid.NewGuid(), old - (old % Bucket), 1, 0, 0, 1_000);
        var policy = new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromMinutes(60));

        var status = await RetentionRunner.RunOnceAsync(_conn, _store, policy, now);
        Assert.Equal((30, 90, 60), (status.TelemetryRetentionDays, status.RollupRetentionDays, status.IntervalMinutes));
        // The prune keeps the default day of past clock skew on top of the window (TOBS-156), and says so (TOBS-173).
        Assert.Equal(24 * 60, status.RollupClockSkewPastMinutes);
        // No quarantine bytes window in this policy: left unpruned, so not reported.
        Assert.Equal((0, 0L), (status.QuarantinePayloadRetentionDays, status.QuarantinePayloadMaxBytes));
        Assert.Equal(1, status.LastRollupRemoved);
        Assert.Null(status.LastError);

        await using var q = _store.QuerySession();
        var stored = await q.LoadAsync<RetentionStatus>(RetentionStatus.SingletonId);
        Assert.Equal(now.ToUnixTimeMilliseconds(), stored!.LastRunAt!.Value.ToUnixTimeMilliseconds());
        Assert.Equal(24 * 60, stored.RollupClockSkewPastMinutes);

        var inventory = await RetentionInventory.ReadAsync(_conn);
        Assert.Equal(
            new[] { "spans", "logs", "metrics", "rollup", "health-events", "alerts", "replay", "quarantine", "quarantine-payloads" },
            inventory.Select(r => r.Type));
        Assert.All(inventory, r => Assert.Equal(RetentionInventory.PostgresStore, r.Store));
        Assert.True(inventory.Single(r => r.Type == "rollup").SizeBytes > 0);
    }

    [Fact]
    public async Task Retention_pass_reports_the_skew_allowance_and_the_kept_bytes_limits_it_applied()
    {
        // TOBS-173: the page judges the rollup against what the prune keeps, so the pass reports the configured bound.
        var now = DateTimeOffset.UtcNow;
        var bucket = RetentionRunner.CutoffNano(now, TimeSpan.FromDays(90) + TimeSpan.FromMinutes(90));
        await WriteSignal(Guid.NewGuid(), Guid.NewGuid(), bucket - (bucket % Bucket), 1, 0, 0, 1_000);
        var policy = new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromMinutes(60),
            ClockSkew: new ClockSkewTolerance(TimeSpan.FromMinutes(120.5), TimeSpan.FromMinutes(15)),
            QuarantinePayloads: TimeSpan.FromDays(7), QuarantinePayloadMaxBytes: 64L * 1024 * 1024);

        var status = await RetentionRunner.RunOnceAsync(_conn, _store, policy, now);

        Assert.Null(status.LastError);
        Assert.Equal(121, status.RollupClockSkewPastMinutes); // rounded up, never under what the prune keeps
        Assert.Equal(0, status.LastRollupRemoved); // 90 days + 90 minutes old is inside 90 days + 120.5 minutes
        Assert.Equal((7, 64L * 1024 * 1024), (status.QuarantinePayloadRetentionDays, status.QuarantinePayloadMaxBytes));
    }

    [Fact]
    public async Task Retention_pass_records_a_failed_prune_instead_of_throwing()
    {
        // A connection string that cannot reach Postgres: both prunes fail, the pass still completes.
        var status = await RetentionRunner.RunOnceAsync(
            "Host=127.0.0.1;Port=1;Username=x;Password=x;Timeout=1", _store,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1)), DateTimeOffset.UtcNow);
        Assert.Contains("telemetry prune failed", status.LastError);
        Assert.Contains("rollup prune failed", status.LastError);
    }

    [Fact]
    public async Task An_install_from_before_the_dimensions_is_keyed_by_them_in_place_and_reads_its_history_unscoped()
    {
        // TOBS-161: every rollup table back in its shape from before the Environment and Version (no columns, the old
        // key), one row of history in each, then the ensure every process runs and the key swap only the writer runs.
        var (project, service) = (Guid.NewGuid(), Guid.NewGuid());
        var b0 = Bucket * 100;
        await WriteRollup(new RollupDelta(
            [new SignalRollupRow(project, service, "span", b0, 5, 1, 0, Hist(1_000_000, 5), LatencyHistogram.Empty())],
            [new OperationRollupRow(project, service, "GET /a", b0, 5, 1, Hist(1_000_000, 5))],
            [new IssueRollupRow(project, service, "fp", b0, 1)],
            [new IssueSessionRow(project, service, "fp", "s-old", b0 + 1)]));
        await using (var conn = new Npgsql.NpgsqlConnection(_conn))
        {
            await conn.OpenAsync();
            foreach (var table in RollupSchema.RollupTables.SelectMany(t => new[] { t, RollupSchema.Backfill(t) }))
            {
                var old = string.Join(", ", RollupSchema.KeyColumns(table).Take(4));
                await using var cmd = new Npgsql.NpgsqlCommand($@"
ALTER TABLE observer.{table} DROP CONSTRAINT {table}_pkey;
DROP INDEX IF EXISTS observer.{RollupSchema.DimensionKeyIndexName(table)};
ALTER TABLE observer.{table} DROP COLUMN environment_id, DROP COLUMN version_id;
ALTER TABLE observer.{table} ADD CONSTRAINT {table}_pkey PRIMARY KEY ({old});", conn);
                await cmd.ExecuteNonQueryAsync();
            }
        }
        var window = new TimeWindow(b0, b0 + Bucket);
        var staging = Guid.NewGuid();

        // The columns come back in place (every process runs this): the history reads unscoped, and as unknown.
        await RollupSchema.EnsureAsync(_conn);
        Assert.Equal(5, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
        Assert.Equal(0, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window, null, staging), 1))[0].Count);
        Assert.Equal(1, await _reads.GetIssueSessionCountAsync(project, window));
        Assert.Equal(0, await _reads.GetIssueSessionCountAsync(project, window, staging));
        Assert.Equal(4, (await KeyAsync(RollupSchema.SignalTable)).Length); // still the old key: only the writer swaps it

        // The writer widens the key; the same rows now take a new Environment's events beside them.
        await RollupSchema.EnsureDimensionKeysAsync(_conn);
        foreach (var table in RollupSchema.RollupTables.SelectMany(t => new[] { t, RollupSchema.Backfill(t) }))
            Assert.Equal(RollupSchema.KeyColumns(table), await KeyAsync(table));
        var version = Guid.NewGuid();
        await WriteRollup(new RollupDelta(
            [new SignalRollupRow(project, service, "span", b0, 2, 0, 0, Hist(1_000_000, 2), LatencyHistogram.Empty(), EnvironmentId: staging, VersionId: version)],
            [new OperationRollupRow(project, service, "GET /a", b0, 2, 0, Hist(1_000_000, 2), EnvironmentId: staging, VersionId: version)],
            [new IssueRollupRow(project, service, "fp", b0, 3, staging, version)],
            [new IssueSessionRow(project, service, "fp", "s-old", b0 + 2, staging, version)]));
        Assert.Equal(7, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
        Assert.Equal(2, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window, null, staging), 1))[0].Count);
        Assert.Equal(2, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window, null, null, version), 1))[0].Count);
        Assert.Equal(2, Assert.Single(await _reads.GetTopOperationsAsync(new SpanQuery(project, window, null, staging, version))).Count);
        Assert.Equal(4, Assert.Single(await _reads.GetIssueSeriesAsync(project, window, 1)).Buckets[0]);
        Assert.Equal(3, Assert.Single(await _reads.GetIssueSeriesAsync(project, window, 1, staging)).Buckets[0]);
        Assert.Equal(1, await _reads.GetIssueSessionCountAsync(project, window)); // the same session, seen in both
        Assert.Equal(1, await _reads.GetIssueSessionCountAsync(project, window, staging));

        // Up to date now: neither runs any DDL again, and the key index was swapped in, not left beside it.
        var key = await KeyAsync(RollupSchema.SignalTable);
        await RollupSchema.EnsureAsync(_conn);
        await RollupSchema.EnsureDimensionKeysAsync(_conn);
        Assert.Equal(key, await KeyAsync(RollupSchema.SignalTable));
        Assert.Equal(1, await IndexCountAsync(RollupSchema.SignalTable, "%environment_id%"));
    }

    // The primary key's columns, in order.
    private async Task<string[]> KeyAsync(string table)
    {
        await using var conn = new Npgsql.NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(@"
SELECT array_agg(a.attname::text ORDER BY k.ord)
FROM pg_constraint c
CROSS JOIN LATERAL unnest(c.conkey) WITH ORDINALITY AS k(attnum, ord)
JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.attnum
WHERE c.conrelid = ('observer.' || @t)::regclass AND c.contype = 'p'", conn);
        cmd.Parameters.AddWithValue("t", table);
        return (string[])(await cmd.ExecuteScalarAsync())!;
    }

    private async Task<long> IndexCountAsync(string table, string like)
    {
        await using var conn = new Npgsql.NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "SELECT count(*) FROM pg_indexes WHERE schemaname = 'observer' AND tablename = @t AND indexdef LIKE @like", conn);
        cmd.Parameters.AddWithValue("t", table);
        cmd.Parameters.AddWithValue("like", like);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}
