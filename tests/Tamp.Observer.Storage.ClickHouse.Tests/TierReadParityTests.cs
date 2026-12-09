using ClickHouse.Client.ADO;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-143: the ClickHouse tier answers the reads a live comparison found drifting from the Postgres floor on identical
/// data. Spans and logs come back with every field, the document id included, in one order; raw percentiles are the
/// same nearest-rank values; the session and trace anchors skip empty fingerprints; and a rollup p95 never exceeds the
/// slowest span the rollup saw. Each batch goes to both tiers, the floor first, as the parity suites send it.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class TierReadParityTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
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

    private static AdmittedBatch Telemetry(List<IngestedSpan> spans, List<IngestedLog> logs, bool rollup = false)
    {
        RollupDelta? delta = null;
        if (rollup)
        {
            var acc = new RollupAccumulator();
            foreach (var s in spans) acc.AddStoredSpan(s);
            foreach (var l in logs) acc.AddStoredLog(l);
            delta = acc.Build();
        }
        return new AdmittedBatch([], [], [], spans, logs, [], delta);
    }

    [Fact]
    public async Task Trace_and_log_reads_return_the_same_documents_in_the_same_order()
    {
        var project = Guid.NewGuid();
        var (svc, env, ver) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var received = new DateTimeOffset(2026, 12, 9, 10, 11, 12, TimeSpan.Zero).AddTicks(1_234_567);
        IngestedSpan S(string spanId, long start, int status = 0, string? fp = null, string? parent = null) => new()
        {
            ProjectId = project, ServiceId = svc, EnvironmentId = env, VersionId = ver, TraceId = "tr-parity",
            SpanId = spanId, ParentSpanId = parent, Name = "GET /checkout", Kind = 2, StartUnixNano = start,
            EndUnixNano = start + 50, DurationNano = 50, StatusCode = status, StatusMessage = status == 2 ? "boom" : null,
            InstanceId = "host-7", Attributes = Session("sess-1", ("http.route", "/checkout")), Fingerprint = fp,
            ReceiptId = "r-1", ReceivedAt = received,
        };
        IngestedLog L(long time, string body, string? trace, string? spanId = null, string? fp = null) => new()
        {
            ProjectId = project, ServiceId = svc, EnvironmentId = fp is null ? null : env, VersionId = ver,
            TimeUnixNano = time, SeverityNumber = fp is null ? 9 : 17, SeverityText = fp is null ? "INFO" : "ERROR",
            Body = body, TraceId = trace, SpanId = spanId, InstanceId = "host-7",
            Attributes = new() { ["log.category"] = "App.Checkout" }, Fingerprint = fp, ReceiptId = "r-2", ReceivedAt = received,
        };

        // Written out of order, with a start-time tie between two spans and a time tie between two logs.
        await WriteBoth(Telemetry(
        [
            S("00000000000000c3", 300, status: 2, fp: "fp-checkout", parent: "00000000000000a1"),
            S("00000000000000b2", 200, parent: "00000000000000a1"),
            S("00000000000000a2", 200, parent: "00000000000000a1"),
            S("00000000000000a1", 100),
        ],
        [
            L(250, "charging", "tr-parity", spanId: "00000000000000b2"),
            L(310, "card declined", "tr-parity", spanId: "00000000000000c3", fp: "fp-log"),
            L(310, "rolled back", "tr-parity", spanId: "00000000000000c3"),
            L(400, "elsewhere", "tr-other"),
        ]));

        var expected = await _pg.GetTraceAsync(project, "tr-parity");
        var actual = await _ch.GetTraceAsync(project, "tr-parity");

        // Guard against a vacuous pass: the floor's documents carry real ids, which this tier used to read as all zero.
        Assert.Equal(4, expected.Spans.Count);
        Assert.Equal(3, expected.Logs.Count);
        Assert.All(expected.Spans, s => Assert.NotEqual(Guid.Empty, s.Id));
        Assert.All(expected.Logs, l => Assert.NotEqual(Guid.Empty, l.Id));
        Assert.Equal(TelemetryShape.Of(expected.Spans), TelemetryShape.Of(actual.Spans));
        Assert.Equal(TelemetryShape.Of(expected.Logs), TelemetryShape.Of(actual.Logs));
        Assert.Equal(["00000000000000a1", "00000000000000a2", "00000000000000b2", "00000000000000c3"], actual.Spans.Select(s => s.SpanId));
        Assert.Equal(
            actual.Logs.OrderBy(l => l.TimeUnixNano).ThenBy(l => l.Id.ToString(), StringComparer.Ordinal).Select(l => l.Id),
            actual.Logs.Select(l => l.Id));

        foreach (var ascending in new[] { false, true })
        foreach (var limit in new[] { 200, 2 })
        {
            var query = new LogQuery(project, new TimeWindow(0, 1000), Limit: limit, Ascending: ascending);
            var floor = await _pg.GetLogsAsync(query);
            Assert.NotEmpty(floor);
            Assert.Equal(TelemetryShape.Of(floor), TelemetryShape.Of(await _ch.GetLogsAsync(query)));
        }
    }

    [Fact]
    public async Task The_tier_gives_a_document_id_to_rows_that_arrive_without_one()
    {
        // Under the tiered sink, telemetry is written to this tier only, so nothing upstream assigns the id Marten would.
        var project = Guid.NewGuid();
        var span = Span(project, Guid.NewGuid(), Guid.NewGuid(), "tr-own", "op", 100, 5, 0);
        var log = Log(project, span.ServiceId, span.VersionId, "tr-own", "hello", 120);
        await fx.Sink.WriteAsync(Telemetry([span], [log]));

        Assert.NotEqual(Guid.Empty, span.Id);
        var view = await fx.Reads.GetTraceAsync(project, "tr-own");
        Assert.Equal(span.Id, Assert.Single(view.Spans).Id);
        Assert.Equal(log.Id, Assert.Single(view.Logs).Id);
    }

    [Fact]
    public async Task Raw_percentiles_are_the_same_nearest_rank_values()
    {
        var project = Guid.NewGuid();
        var (web, worker, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        const long ms = 1_000_000;
        // The live comparison's shape: four web spans whose median read 45 ms on Postgres (nearest-rank), 62.5 ms on
        // DuckDB (quantile_cont) and 80 ms here (quantileExact).
        await WriteBoth(Telemetry(
        [
            Span(project, web, v, "t", "GET /", 100, 20 * ms, 0), Span(project, web, v, "t", "GET /", 200, 45 * ms, 0),
            Span(project, web, v, "t", "GET /", 300, 80 * ms, 0), Span(project, web, v, "t", "GET /", 400, 120 * ms, 2),
            Span(project, worker, v, "t", "job", 500, 7 * ms, 0), Span(project, worker, v, "t", "job", 600, 9 * ms, 0),
            Span(project, worker, v, "t", "job", 700, 11 * ms, 0),
        ], []));

        foreach (var service in new Guid?[] { web, worker, null })
        {
            var query = new SpanQuery(project, new TimeWindow(0, 1000), service);
            Assert.Equal(await _pg.GetLatencyPercentilesAsync(query), await _ch.GetLatencyPercentilesAsync(query));
        }
        Assert.Equal(
            new LatencyPercentiles(4, 45 * ms, 120 * ms, 120 * ms, 1),
            await _ch.GetLatencyPercentilesAsync(new SpanQuery(project, new TimeWindow(0, 1000), web)));
        Assert.Equal(new LatencyPercentiles(0, 0, 0, 0), await _ch.GetLatencyPercentilesAsync(new SpanQuery(Guid.NewGuid(), new TimeWindow(0, 1000))));
    }

    [Fact]
    public async Task Session_and_trace_anchors_skip_empty_fingerprints()
    {
        var project = Guid.NewGuid();
        var (svc, v) = (Guid.NewGuid(), Guid.NewGuid());
        await WriteBoth(Telemetry(
        [
            Span(project, svc, v, "tr-1", "checkout", 1000, 1, 2, "fp-a", Session("sess-1")),
            Span(project, svc, v, "tr-1", "checkout", 2000, 1, 2, "", Session("sess-1")),   // newer, but no Issue
        ],
        [
            Log(project, svc, v, "tr-2", "boom", 1500, 17, "fp-b", Session("sess-2")),
            Log(project, svc, v, "tr-2", "boom", 2500, 17, "", Session("sess-2")),
        ]));

        foreach (var session in new[] { "sess-1", "sess-2" })
        {
            var expected = await _pg.GetLatestOccurrenceBySessionAsync(project, session);
            Assert.NotNull(expected);
            Assert.NotEqual("", expected!.Fingerprint);
            Assert.Equal(expected, await _ch.GetLatestOccurrenceBySessionAsync(project, session));
        }
        foreach (var trace in new[] { "tr-1", "tr-2" })
        {
            var expected = await _pg.GetLatestOccurrenceByTraceAsync(project, trace);
            Assert.NotNull(expected);
            Assert.NotEqual("", expected!.Fingerprint);
            Assert.Equal(expected, await _ch.GetLatestOccurrenceByTraceAsync(project, trace));
        }
    }

    [Fact]
    public async Task Rollup_p95_never_exceeds_the_slowest_span_and_matches_the_floor()
    {
        var project = Guid.NewGuid();
        var (svc, v) = (Guid.NewGuid(), Guid.NewGuid());
        var t0 = ClickHouseRollupTests.RecentBucket() - 30 * RollupGrid.BucketNanos;
        var spans = new List<IngestedSpan>();
        // Minute 0: every span at 4.1 ms, near the floor of its [4.096, 8.192) ms band, where interpolating across the
        // band reported ~8 ms. Minute 1: durations spread over several bands.
        for (var i = 0; i < 40; i++)
            spans.Add(Span(project, svc, v, "t", "GET /slow", t0 + i * 1_000_000_000L, 4_100_000, 0));
        for (var i = 0; i < 40; i++)
            spans.Add(Span(project, svc, v, "t", "GET /mixed", t0 + RollupGrid.BucketNanos + i * 1_000_000_000L, 1_000_000 + i * 150_000, 0));
        await WriteBoth(Telemetry(spans, [], rollup: true));

        var query = new SpanQuery(project, new TimeWindow(t0, t0 + 2 * RollupGrid.BucketNanos));
        foreach (var buckets in new[] { 1, 2 })
        {
            var floor = await _pg.GetSpanSeriesAsync(query, buckets);
            Assert.Equal(floor.Select(b => b.P95Nano), (await _ch.GetSpanSeriesAsync(query, buckets)).Select(b => b.P95Nano));
            var floorOps = await _pg.GetOperationSeriesAsync(query, buckets);
            var chOps = await _ch.GetOperationSeriesAsync(query, buckets);
            Assert.Equal(floorOps.Select(o => $"{o.Operation}:{o.P95Nano}:{string.Join(",", o.Buckets.Select(b => b.P95Nano))}"),
                chOps.Select(o => $"{o.Operation}:{o.P95Nano}:{string.Join(",", o.Buckets.Select(b => b.P95Nano))}"));
        }

        var perMinute = await _ch.GetSpanSeriesAsync(query, 2);
        Assert.Equal(4_100_000, perMinute[0].P95Nano);
        Assert.InRange(perMinute[1].P95Nano, 1, 1_000_000 + 39 * 150_000);
        var slow = (await _ch.GetOperationSeriesAsync(query, 2)).Single(o => o.Operation == "GET /slow");
        Assert.Equal(4_100_000, slow.P95Nano);

        // After the engine merges the rows, the maximum is still the slowest span.
        await RollupParityTests.Optimize(fx.ConnectionString);
        Assert.Equal(4_100_000, (await _ch.GetSpanSeriesAsync(query, 2))[0].P95Nano);
    }

    [Fact]
    public async Task An_install_from_before_the_latency_maximum_and_document_id_is_upgraded_in_place()
    {
        // A database laid out as the tier was before TOBS-143: telemetry without an id column, rollup tables, inputs and
        // views without lat_max. Ensuring the schema must add both and rewrite the views to fill lat_max.
        var db = await CreateDatabaseAsync();
        foreach (var ddl in LegacyDdl)
            await ExecAsync(db, ddl);
        await ClickHouseSchema.EnsureAsync(db);
        await ClickHouseSchema.EnsureAsync(db); // idempotent once upgraded

        foreach (var view in new[] { "observer_rollup_signal_mv", "observer_rollup_operation_mv" })
            Assert.Equal(1L, await ScalarAsync(db,
                $"SELECT count() FROM system.columns WHERE database = currentDatabase() AND table = '{view}' AND name = 'lat_max'"));

        var project = Guid.NewGuid();
        var (svc, v) = (Guid.NewGuid(), Guid.NewGuid());
        var t0 = ClickHouseRollupTests.RecentBucket() - 30 * RollupGrid.BucketNanos;
        var spans = Enumerable.Range(0, 20)
            .Select(i => Span(project, svc, v, "tr-up", "GET /slow", t0 + i * 1_000_000_000L, 4_100_000, 0)).ToList();
        await new ClickHouseEventSink(db).WriteAsync(Telemetry(spans, [], rollup: true));

        var reads = new ClickHouseObservabilityStore(db, NoSystemOfRecord.Instance);
        var query = new SpanQuery(project, new TimeWindow(t0, t0 + RollupGrid.BucketNanos));
        Assert.Equal(4_100_000, Assert.Single(await reads.GetSpanSeriesAsync(query, 1)).P95Nano);
        Assert.Equal(4_100_000, Assert.Single(await reads.GetOperationSeriesAsync(query, 1)).P95Nano);
        Assert.All((await reads.GetTraceAsync(project, "tr-up")).Spans, s => Assert.NotEqual(Guid.Empty, s.Id));
    }

    // The pre-TOBS-143 shapes of the tables the upgrade touches (ClickHouseSchema and ClickHouseRollupSchema as they
    // were): everything else is created by the ensure itself.
    private static readonly string[] LegacyDdl =
    [
        @"CREATE TABLE observer_spans (
    project_id UUID, service_id UUID, environment_id Nullable(UUID), version_id UUID, trace_id String, span_id String,
    parent_span_id Nullable(String), name String, kind Int32, start_unix_nano Int64, end_unix_nano Int64,
    duration_nano Int64, status_code Int32, status_message Nullable(String), instance_id String, attributes String,
    fingerprint Nullable(String), rolled_up UInt8 DEFAULT 0, receipt_id String, received_at DateTime64(9, 'UTC')
) ENGINE = MergeTree ORDER BY (project_id, service_id, start_unix_nano)",
        @"CREATE TABLE observer_logs (
    project_id UUID, service_id UUID, environment_id Nullable(UUID), version_id UUID, time_unix_nano Int64,
    severity_number Int32, severity_text Nullable(String), body Nullable(String), trace_id Nullable(String),
    span_id Nullable(String), instance_id String, attributes String, fingerprint Nullable(String),
    rolled_up UInt8 DEFAULT 0, receipt_id String, received_at DateTime64(9, 'UTC')
) ENGINE = MergeTree ORDER BY (project_id, service_id, time_unix_nano)",
        @"CREATE TABLE observer_rollup_signal (
    project_id UUID, service_id UUID, signal LowCardinality(String), bucket_start Int64,
    event_count SimpleAggregateFunction(sum, Int64), error_count SimpleAggregateFunction(sum, Int64),
    bytes SimpleAggregateFunction(sum, Int64), lat_hist AggregateFunction(sumForEach, Array(Int64)),
    fresh_hist AggregateFunction(sumForEach, Array(Int64))
) ENGINE = AggregatingMergeTree ORDER BY (project_id, signal, service_id, bucket_start)",
        @"CREATE TABLE observer_rollup_signal_in (
    project_id UUID, service_id UUID, signal String, bucket_start Int64, event_count Int64, error_count Int64,
    bytes Int64, lat_hist Array(Int64), fresh_hist Array(Int64)
) ENGINE = Null",
        @"CREATE MATERIALIZED VIEW observer_rollup_signal_mv TO observer_rollup_signal AS
SELECT project_id, service_id, signal, bucket_start,
       sum(event_count) AS event_count, sum(error_count) AS error_count, sum(bytes) AS bytes,
       sumForEachState(lat_hist) AS lat_hist, sumForEachState(fresh_hist) AS fresh_hist
FROM observer_rollup_signal_in
GROUP BY project_id, service_id, signal, bucket_start",
        @"CREATE TABLE observer_rollup_operation (
    project_id UUID, service_id UUID, operation String, bucket_start Int64,
    count SimpleAggregateFunction(sum, Int64), error_count SimpleAggregateFunction(sum, Int64),
    lat_hist AggregateFunction(sumForEach, Array(Int64))
) ENGINE = AggregatingMergeTree ORDER BY (project_id, service_id, operation, bucket_start)",
        @"CREATE TABLE observer_rollup_operation_in (
    project_id UUID, service_id UUID, operation String, bucket_start Int64, count Int64, error_count Int64,
    lat_hist Array(Int64)
) ENGINE = Null",
        @"CREATE MATERIALIZED VIEW observer_rollup_operation_mv TO observer_rollup_operation AS
SELECT project_id, service_id, operation, bucket_start,
       sum(count) AS count, sum(error_count) AS error_count, sumForEachState(lat_hist) AS lat_hist
FROM observer_rollup_operation_in
GROUP BY project_id, service_id, operation, bucket_start",
        @"CREATE TABLE observer_rollup_signal_backfill (
    project_id UUID, service_id UUID, signal LowCardinality(String), bucket_start Int64, event_count Int64,
    error_count Int64, bytes Int64, lat_hist Array(Int64), fresh_hist Array(Int64)
) ENGINE = MergeTree ORDER BY (project_id, signal, service_id, bucket_start)",
        @"CREATE TABLE observer_rollup_operation_backfill (
    project_id UUID, service_id UUID, operation String, bucket_start Int64, count Int64, error_count Int64,
    lat_hist Array(Int64)
) ENGINE = MergeTree ORDER BY (project_id, service_id, operation, bucket_start)",
    ];

    private async Task<string> CreateDatabaseAsync()
    {
        var name = $"tobs143_{Guid.NewGuid():N}";
        await ExecAsync(fx.ConnectionString, $"CREATE DATABASE {name}");
        return new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Database = name }.ConnectionString;
    }

    private static async Task ExecAsync(string connectionString, string sql)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }
}
