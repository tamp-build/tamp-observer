using ClickHouse.Client.ADO;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// The materialized rollup on the ClickHouse tier (TOBS-25 stage 5): the sink appends the per-bucket rollup deltas,
/// the merge engine folds rows sharing a key, and the series reads are served from the rollup. Mirrors the Postgres
/// floor's RollupIntegrationTests, plus what is ClickHouse-specific: reads that are correct before any merge and
/// identical after a forced one, an un-ensured tier reading as empty, and native TTL retention.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ClickHouseRollupTests(ClickHouseFixture fx)
{
    private const long Bucket = 60_000_000_000L; // 60s

    // Rollup rows are TTL'd on their bucket time, so fixtures must sit inside the retention window or a merge
    // (forced, or a background one) could legitimately drop them. Anchor on a recent whole bucket.
    private static readonly long Recent = RecentBucket() - 30 * Bucket;

    internal static long RecentBucket()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        return now - now % Bucket;
    }
    private readonly ClickHouseEventSink _sink = fx.Sink;
    private readonly ClickHouseObservabilityStore _reads = fx.Reads;

    private static long[] Hist(long durationNano, long count)
    {
        var h = LatencyHistogram.Empty();
        for (var i = 0; i < count; i++) LatencyHistogram.Observe(h, durationNano);
        return h;
    }

    private Task WriteRollup(RollupDelta delta) => _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], delta));

    private Task WriteSignal(Guid project, Guid service, long bucketStart, long events, long errors, long bytes, long durationNano) =>
        WriteRollup(new RollupDelta(
            [new SignalRollupRow(project, service, "span", bucketStart, events, errors, bytes, Hist(durationNano, events), LatencyHistogram.Empty())],
            [], [], []));

    [Fact]
    public async Task Series_sums_buckets_and_repeated_writes_increment()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var b0 = Recent;

        // Two writes to the SAME (service, signal, bucket) must add, not overwrite.
        await WriteSignal(project, service, b0, events: 3, errors: 1, bytes: 300, durationNano: 2_000_000);
        await WriteSignal(project, service, b0, events: 2, errors: 0, bytes: 200, durationNano: 2_000_000);
        await WriteSignal(project, service, b0 + Bucket, events: 4, errors: 2, bytes: 400, durationNano: 2_000_000);
        // A log-signal row in the same bucket must not leak into the span series.
        await WriteRollup(new RollupDelta(
            [new SignalRollupRow(project, service, "log", b0, 50, 5, 5000, LatencyHistogram.Empty(), Hist(1_000, 50))], [], [], []));

        var whole = await _reads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(b0, b0 + 2 * Bucket)), buckets: 1);
        var only = Assert.Single(whole);
        Assert.Equal(b0, only.StartUnixNano);
        Assert.Equal(9, only.Count);
        Assert.Equal(3, only.ErrorCount);
        Assert.Equal(900, only.Bytes);
        Assert.InRange(only.P95Nano, 1024L * 1000, 2048L * 1000); // 2ms samples: the [1024us, 2048us) band

        var split = await _reads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(b0, b0 + 2 * Bucket)), buckets: 2);
        Assert.Equal([5L, 4L], split.Select(s => s.Count));
        Assert.Equal([b0, b0 + Bucket], split.Select(s => s.StartUnixNano));

        // After a forced merge the stored rows are folded; the reads do not change.
        await OptimizeAsync(fx.ConnectionString);
        var merged = await _reads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(b0, b0 + 2 * Bucket)), buckets: 2);
        Assert.Equal(split, merged);

        // Out of window, and the zero-filled dense shape.
        var empty = await _reads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(0, Bucket * 10)), buckets: 3);
        Assert.Equal(3, empty.Count);
        Assert.All(empty, s => Assert.Equal(0, s.Count + s.ErrorCount + s.Bytes + s.P95Nano));
    }

    [Fact]
    public async Task Service_filter_scopes_the_series()
    {
        var project = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var b0 = Recent - 2 * Bucket;
        await WriteSignal(project, a, b0, events: 5, errors: 0, bytes: 0, durationNano: 1_000_000);
        await WriteSignal(project, b, b0, events: 7, errors: 0, bytes: 0, durationNano: 1_000_000);

        var window = new TimeWindow(b0, b0 + Bucket);
        Assert.Equal(5, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window, a), 1))[0].Count);
        Assert.Equal(12, (await _reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
    }

    [Fact]
    public async Task Operation_and_issue_and_session_rollups_read_back()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var other = Guid.NewGuid();
        var b0 = Recent - 10 * Bucket;
        var window = new TimeWindow(b0, b0 + Bucket);

        await WriteRollup(new RollupDelta(
            [],
            [new OperationRollupRow(project, service, "GET /a", b0, 6, 1, Hist(2_000_000, 6)),
             new OperationRollupRow(project, service, "GET /b", b0, 2, 0, Hist(2_000_000, 2))],
            [new IssueRollupRow(project, service, "fp1", b0, 3)],
            [new IssueSessionRow(project, service, "fp1", "sess-1", b0 + 1),
             new IssueSessionRow(project, service, "fp1", "sess-2", b0 + 2)]));
        await WriteRollup(new RollupDelta(
            [],
            [new OperationRollupRow(project, service, "GET /a", b0, 4, 2, Hist(2_000_000, 4)),
             new OperationRollupRow(project, other, "GET /c", b0, 1, 0, Hist(1_000, 1))],
            [new IssueRollupRow(project, service, "fp1", b0, 1),
             new IssueRollupRow(project, other, "fp2", b0, 2)],
            [new IssueSessionRow(project, service, "fp1", "sess-1", b0 + 9)])); // duplicate session: keeps the latest

        var opSeries = await _reads.GetOperationSeriesAsync(new SpanQuery(project, window), buckets: 1);
        Assert.Equal(["GET /a", "GET /b", "GET /c"], opSeries.Select(o => o.Operation));
        var a = opSeries[0];
        Assert.Equal(10, a.Count);
        Assert.Equal(3, a.ErrorCount);
        Assert.InRange(a.P95Nano, 1024L * 1000, 2048L * 1000);
        Assert.Equal(10, Assert.Single(a.Buckets).Count);

        // Limit and service scope.
        Assert.Single(await _reads.GetOperationSeriesAsync(new SpanQuery(project, window), buckets: 1, limit: 1));
        var scoped = await _reads.GetOperationSeriesAsync(new SpanQuery(project, window, other), buckets: 1, limit: 0);
        Assert.Equal("GET /c", Assert.Single(scoped).Operation);

        var issues = await _reads.GetIssueSeriesAsync(project, window, buckets: 1);
        var fp1 = issues.Single(i => i.Fingerprint == "fp1");
        Assert.Equal([4L], fp1.Buckets);   // 3 + 1 occurrences
        Assert.Equal(2, fp1.Sessions);      // sess-1 (deduped) + sess-2
        var fp2 = issues.Single(i => i.Fingerprint == "fp2");
        Assert.Equal([2L], fp2.Buckets);
        Assert.Equal(0, fp2.Sessions);

        // A session whose latest sighting is past the window's end is not counted in it (the GREATEST semantics).
        await WriteRollup(new RollupDelta([], [], [], [new IssueSessionRow(project, service, "fp1", "sess-2", b0 + 5 * Bucket)]));
        Assert.Equal(1, (await _reads.GetIssueSeriesAsync(project, window, buckets: 1)).Single(i => i.Fingerprint == "fp1").Sessions);
    }

    [Fact]
    public async Task Rollup_and_telemetry_land_from_one_batch()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var b0 = Recent - 20 * Bucket;
        var span = Rows.Span(project, service, Guid.NewGuid(), "t-r", "op", b0 + 5, 10, 2, "fp-r");
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [span], [], [], new RollupDelta(
            [new SignalRollupRow(project, service, "span", b0, 1, 1, 64, Hist(10, 1), LatencyHistogram.Empty())],
            [new OperationRollupRow(project, service, "op", b0, 1, 1, Hist(10, 1))],
            [new IssueRollupRow(project, service, "fp-r", b0, 1)],
            [])));

        Assert.Single((await _reads.GetTraceAsync(project, "t-r")).Spans);
        var series = await _reads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(b0, b0 + Bucket)), 1);
        Assert.Equal(64, series[0].Bytes);
    }

    [Fact]
    public async Task A_tier_without_the_rollup_reads_as_empty()
    {
        // A database the evaluator never ensured: reads must not throw (Postgres treats 42P01 the same way).
        var conn = await CreateDatabaseAsync($"bare_{Guid.NewGuid():N}");
        var reads = new ClickHouseObservabilityStore(conn, NoSystemOfRecord.Instance);
        var window = new TimeWindow(0, Bucket);

        var spans = await reads.GetSpanSeriesAsync(new SpanQuery(Guid.NewGuid(), window), 4);
        Assert.Equal(4, spans.Count);
        Assert.All(spans, s => Assert.Equal(0, s.Count));
        Assert.Empty(await reads.GetOperationSeriesAsync(new SpanQuery(Guid.NewGuid(), window), 4));
        Assert.Empty(await reads.GetIssueSeriesAsync(Guid.NewGuid(), window, 4));
    }

    [Fact]
    public async Task Rollup_tables_carry_the_retention_ttl_and_a_changed_window_is_applied()
    {
        var conn = await CreateDatabaseAsync($"ttl_{Guid.NewGuid():N}");
        await ClickHouseSchema.EnsureAsync(conn, retentionDays: 7, rollupRetentionDays: 45);

        foreach (var table in RollupTables)
            AssertTtlDays(45, await EngineFullAsync(conn, table));
        AssertTtlDays(7, await EngineFullAsync(conn, ClickHouseSchema.SpansTable));

        // Re-ensuring with a different window re-points the TTL on the existing tables.
        await ClickHouseSchema.EnsureAsync(conn, retentionDays: 7, rollupRetentionDays: 120);
        foreach (var table in RollupTables)
            AssertTtlDays(120, await EngineFullAsync(conn, table));

        // A non-positive window falls back to the default rather than producing a zero-day TTL.
        await ClickHouseRollupSchema.EnsureAsync(conn, retentionDays: 0);
        AssertTtlDays(ClickHouseRollupSchema.DefaultRetentionDays, await EngineFullAsync(conn, ClickHouseRollupSchema.SignalTable));

        // TOBS-156: rows are bucketed by chart time, up to the past clock-skew tolerance before receipt, so the TTL
        // allows that on top of the window (the default day, or what was configured), on every table.
        foreach (var table in RollupTables)
            AssertTtlSeconds(86_400, await EngineFullAsync(conn, table));
        await ClickHouseSchema.EnsureAsync(conn, rollupRetentionDays: 45,
            clockSkew: new ClockSkewTolerance(TimeSpan.FromMinutes(90), TimeSpan.FromMinutes(15)));
        foreach (var table in RollupTables)
        {
            AssertTtlDays(45, await EngineFullAsync(conn, table));
            AssertTtlSeconds(5_400, await EngineFullAsync(conn, table));
        }
    }

    private static void AssertTtlSeconds(long seconds, string engineFull) =>
        Assert.True(
            engineFull.Contains($"toIntervalSecond({seconds})", StringComparison.Ordinal)
            || engineFull.Contains($"INTERVAL {seconds} SECOND", StringComparison.Ordinal),
            $"expected a {seconds}-second skew allowance in the TTL: {engineFull}");

    [Fact]
    public async Task Rows_past_the_rollup_ttl_are_dropped()
    {
        var conn = await CreateDatabaseAsync($"expire_{Guid.NewGuid():N}");
        await ClickHouseSchema.EnsureAsync(conn, rollupRetentionDays: 30);
        var sink = new ClickHouseEventSink(conn);
        var reads = new ClickHouseObservabilityStore(conn, NoSystemOfRecord.Instance);
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var recent = Recent;
        var ancient = Bucket * 1000; // 1970: long past any retention window

        foreach (var at in new[] { ancient, recent })
            await sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], new RollupDelta(
                [new SignalRollupRow(project, service, "span", at, 2, 0, 0, Hist(1_000, 2), LatencyHistogram.Empty())],
                [new OperationRollupRow(project, service, "op", at, 2, 0, Hist(1_000, 2))],
                [new IssueRollupRow(project, service, "fp", at, 2)],
                [new IssueSessionRow(project, service, "fp", $"s-{at}", at)])));

        // TTL is applied at merge time; force it.
        await OptimizeAsync(conn);

        var all = new TimeWindow(0, recent + Bucket);
        foreach (var table in RollupTables)
            Assert.Equal(1, await CountAsync(conn, table));
        var series = await reads.GetSpanSeriesAsync(new SpanQuery(project, all), 1);
        Assert.Equal(2, series[0].Count); // only the recent bucket survives
    }

    // The server normalizes `INTERVAL n DAY` to `toIntervalDay(n)` in its stored definition; accept either form.
    private static void AssertTtlDays(int days, string engineFull) =>
        Assert.True(
            engineFull.Contains($"toIntervalDay({days})", StringComparison.Ordinal)
            || engineFull.Contains($"INTERVAL {days} DAY", StringComparison.Ordinal),
            $"expected a {days}-day TTL in: {engineFull}");

    private static readonly string[] RollupTables =
    [
        ClickHouseRollupSchema.SignalTable, ClickHouseRollupSchema.OperationTable,
        ClickHouseRollupSchema.IssueTable, ClickHouseRollupSchema.SessionTable,
    ];

    private async Task<string> CreateDatabaseAsync(string name)
    {
        await ExecAsync(fx.ConnectionString, $"CREATE DATABASE {name}");
        return new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Database = name }.ConnectionString;
    }

    private static async Task OptimizeAsync(string connectionString)
    {
        foreach (var table in RollupTables)
            await ExecAsync(connectionString, $"OPTIMIZE TABLE {table} FINAL");
    }

    private static async Task<string> EngineFullAsync(string connectionString, string table) =>
        (string)(await ScalarAsync(connectionString,
            $"SELECT engine_full FROM system.tables WHERE database = currentDatabase() AND name = '{table}'"))!;

    private static async Task<long> CountAsync(string connectionString, string table) =>
        Convert.ToInt64(await ScalarAsync(connectionString, $"SELECT count() FROM {table}"));

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task ExecAsync(string connectionString, string sql)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }
}
