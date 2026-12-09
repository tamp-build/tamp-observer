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
    public async Task Raw_percentiles_agree_for_every_count_with_ties()
    {
        // TOBS-176: the floor ranks in the database with percentile_disc; this tier ranks a sorted array. Counts either
        // side of where the p95 and p99 ranks step, with ties straddling the ranked positions, and the scope narrowed.
        var project = Guid.NewGuid();
        var (env, ver) = (Guid.NewGuid(), Guid.NewGuid());
        var services = new List<Guid>();
        var spans = new List<IngestedSpan>();
        foreach (var n in new[] { 1, 2, 3, 5, 19, 20, 21, 99, 100, 101, 201 })
        {
            var service = Guid.NewGuid();
            services.Add(service);
            var rng = new Random(n);
            for (var i = 0; i < n; i++)
            {
                var span = Span(project, service, Guid.NewGuid(), "t", "op", rng.Next(0, 1000), 1000L * rng.Next(1, n / 3 + 2), i % 7 == 0 ? 2 : 0);
                if (i % 2 == 0)
                    (span.EnvironmentId, span.VersionId) = (env, ver);
                spans.Add(span);
            }
        }
        await WriteBoth(Telemetry(spans, []));

        foreach (var service in services.Cast<Guid?>().Append(null))
        foreach (var (e, v) in new (Guid?, Guid?)[] { (null, null), (env, null), (null, ver) })
        {
            var query = new SpanQuery(project, new TimeWindow(0, 1000), service, e, v);
            var floor = await _pg.GetLatencyPercentilesAsync(query);
            Assert.NotEqual(0, floor.Count);
            Assert.Equal(floor, await _ch.GetLatencyPercentilesAsync(query));
        }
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
    public async Task Top_operations_count_what_the_floor_rollup_counts_on_windows_inside_a_minute()
    {
        // TOBS-159: the floor reads top operations from its operation rollup, which resolves time only to the minute, and
        // this tier read them from raw rows windowed by exact start time, so the two counted different spans whenever a
        // window end fell inside an occupied minute, as a deploy time or "now" does. Both read the rollup now (TOBS-172).
        var project = Guid.NewGuid();
        var (web, worker, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        const long m = RollupGrid.BucketNanos;
        var t0 = ClickHouseRollupTests.RecentBucket() - 30 * m;
        var rng = new Random(159);
        var ops = new[] { "op-a", "op-b", "op-c", "op-d" };
        var spans = Enumerable.Range(0, 200).Select(_ => Span(project, rng.Next(2) == 0 ? web : worker, v, "t",
            ops[rng.Next(ops.Length)], t0 + rng.NextInt64(0, 12 * m), rng.Next(1_000, 5_000_000), rng.Next(100) < 20 ? 2 : 0)).ToList();
        await WriteBoth(Telemetry(spans, [], rollup: true));

        var deploy = t0 + 5 * m + 23_456_789_012;
        TimeWindow[] windows =
        [
            new(deploy - 4 * m, deploy),
            new(deploy, t0 + 9 * m + 41_000_000_000),
            new(t0 + 17_300_000_000, t0 + 11 * m + 2_000_000_000),
            new(t0, t0 + 12 * m),
        ];
        var starts = spans.Select(s => s.StartUnixNano).ToList();
        Assert.Contains(windows, w => starts.Count(t => t >= w.StartUnixNano && t < w.EndUnixNano)
                                      != starts.Count(t => RollupGrid.BucketOf(t) >= w.StartUnixNano && RollupGrid.BucketOf(t) < w.EndUnixNano));

        foreach (var window in windows)
        foreach (var service in new Guid?[] { null, web })
        foreach (var limit in new[] { 10, 2 })
        {
            var query = new SpanQuery(project, window, service);
            var floor = await _pg.GetTopOperationsAsync(query, limit);
            Assert.NotEmpty(floor);
            Assert.Equal(floor, await _ch.GetTopOperationsAsync(query, limit));
        }
    }

    [Fact]
    public async Task Top_operations_outlive_raw_retention_and_break_ties_in_one_order_on_both_tiers()
    {
        // TOBS-172: the floor read top operations from its rollup, this tier from raw spans, which are kept for the
        // telemetry retention only while the rollup is kept longer. For a window 60 days back the floor listed the
        // operations and this tier none, while its operation series (from its rollup) still charted them, so the
        // Overview's table was empty beside a populated chart. The floor also broke a tie in the database's collation.
        var project = Guid.NewGuid();
        var (web, worker, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        const long m = RollupGrid.BucketNanos;
        var t0 = ClickHouseRollupTests.RecentBucket() - 60L * 24 * 60 * m;
        var spans = new List<IngestedSpan>();
        foreach (var (name, calls) in TiedOperations)
            for (var i = 0; i < calls; i++)
            {
                // An honest clock: received when it happened, so the rollup charts it at its own time (TOBS-156).
                var start = t0 + (spans.Count % 7) * m + (spans.Count * 7_919_000_000L) % m;
                var span = Span(project, i % 2 == 0 ? web : worker, v, "t-old", name, start, 1_000_000 + i * 10_000, i == 0 ? 2 : 0);
                span.ReceivedAt = DateTimeOffset.FromUnixTimeMilliseconds(start / 1_000_000);
                spans.Add(span);
            }
        await WriteBoth(Telemetry(spans, [], rollup: true));

        // Raw retention prunes the spans on both tiers; the rollup keeps them.
        var all = new SpanQuery(project, new TimeWindow(t0, t0 + 7 * m));
        Assert.Equal(spans.Count, (await _pg.GetLatencyPercentilesAsync(all)).Count);
        await using (var session = _store.LightweightSession())
        {
            session.DeleteWhere<IngestedSpan>(x => x.ProjectId == project);
            await session.SaveChangesAsync();
        }
        await ExecAsync(fx.ConnectionString, $"DELETE FROM {ClickHouseSchema.SpansTable} WHERE project_id = toUUID('{project}')");
        Assert.Equal(0, (await _pg.GetLatencyPercentilesAsync(all)).Count);
        Assert.Equal(0, (await _ch.GetLatencyPercentilesAsync(all)).Count);

        // Ordinal order, whatever the collation: "A-op" < "B-op" < "_op" < "a_op" < "b-op", and the limit cuts the tie.
        Assert.Equal([new("z-op", 5, 1), new("A-op", 3, 1), new("B-op", 3, 1)], await _ch.GetTopOperationsAsync(all, 3));
        Assert.Equal(TiedOperations.Length, (await _ch.GetTopOperationsAsync(all, 0)).Count); // non-positive: the default
        TimeWindow[] windows = [all.Window, new(t0 + 17_300_000_000, t0 + 4 * m + 2_000_000_000), new(t0 + m + 1, t0 + 6 * m - 1)];
        foreach (var window in windows)
        foreach (var service in new Guid?[] { null, web })
        foreach (var limit in new[] { 10, 3, 2, int.MaxValue })
        {
            var query = new SpanQuery(project, window, service);
            var floor = await _pg.GetTopOperationsAsync(query, limit);
            Assert.NotEmpty(floor);
            Assert.Equal(floor, await _ch.GetTopOperationsAsync(query, limit));
            // The operations the Overview joins its p95 and sparkline from are the same rows, in the same order.
            foreach (var tier in new IObservabilityStore[] { _pg, _ch })
                Assert.Equal(floor, (await tier.GetOperationSeriesAsync(query, 4, limit)).Select(o => new OperationStat(o.Operation, o.Count, o.ErrorCount)));
        }
    }

    // Five operations tied at three calls, whose names sort differently by a linguistic collation than ordinally, and one
    // ahead of them. Each operation's first span failed.
    internal static readonly (string Name, int Calls)[] TiedOperations =
        [("b-op", 3), ("_op", 3), ("a_op", 3), ("z-op", 5), ("B-op", 3), ("A-op", 3)];

    [Fact]
    public async Task An_install_from_before_the_latency_maximum_and_document_id_is_upgraded_in_place()
    {
        // A database laid out as the tier was before TOBS-143: telemetry without an id column, rollup tables, inputs and
        // views without lat_max. Ensuring the schema must add both and rewrite the views to fill lat_max.
        var db = await CreateDatabaseAsync();
        foreach (var ddl in LegacyDdl)
            await ExecAsync(db, ddl);
        await ClickHouseSchema.EnsureAsync(db);
        // Once upgraded, an ensure finds nothing missing or different and sends no DDL (TOBS-159).
        Assert.Empty(await ClickHouseSchema.ApplyAsync(db));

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

    [Fact]
    public async Task Rows_stored_before_the_document_id_are_given_one_derived_from_the_row_once()
    {
        // TOBS-159: rows written before the id column existed read the empty id, so ties among them paged by time alone
        // and a link could not name one. The ensure gives each the id derived from its own fields, once.
        var db = await CreateDatabaseAsync();
        foreach (var ddl in LegacyDdl)
            await ExecAsync(db, ddl);
        var project = Guid.NewGuid();
        var (svc, ver) = (Guid.NewGuid(), Guid.NewGuid());
        // Two spans sharing a start, and three logs sharing a time: the ties the empty id could not order.
        await ExecAsync(db, $$"""
INSERT INTO observer_spans (project_id, service_id, environment_id, version_id, trace_id, span_id, parent_span_id, name,
    kind, start_unix_nano, end_unix_nano, duration_nano, status_code, status_message, instance_id, attributes, fingerprint,
    receipt_id, received_at) VALUES
('{{project}}', '{{svc}}', NULL, '{{ver}}', 'tr-old', '00000000000000a1', NULL, 'GET /a', 2, 100, 150, 50, 0, NULL, 'host-1', '{}', NULL, 'r-1', '2026-12-01 10:00:00.123456789'),
('{{project}}', '{{svc}}', NULL, '{{ver}}', 'tr-old', '00000000000000a2', '00000000000000a1', 'GET /b', 2, 100, 140, 40, 2, 'boom', 'host-1', '{}', 'fp-1', 'r-1', '2026-12-01 10:00:00.123456789')
""");
        await ExecAsync(db, $$"""
INSERT INTO observer_logs (project_id, service_id, environment_id, version_id, time_unix_nano, severity_number, severity_text,
    body, trace_id, span_id, instance_id, attributes, fingerprint, receipt_id, received_at) VALUES
('{{project}}', '{{svc}}', NULL, '{{ver}}', 120, 9, 'INFO', 'one', 'tr-old', '00000000000000a1', 'host-1', '{}', NULL, 'r-2', '2026-12-01 10:00:01'),
('{{project}}', '{{svc}}', NULL, '{{ver}}', 120, 9, 'INFO', 'two', 'tr-old', '00000000000000a1', 'host-1', '{}', NULL, 'r-2', '2026-12-01 10:00:01'),
('{{project}}', '{{svc}}', NULL, '{{ver}}', 120, 17, 'ERROR', 'three', 'tr-old', NULL, 'host-1', '{}', 'fp-2', 'r-2', '2026-12-01 10:00:01')
""");

        await ClickHouseSchema.EnsureAsync(db);
        await WaitForMutationsAsync(db);

        var reads = new ClickHouseObservabilityStore(db, NoSystemOfRecord.Instance);
        var view = await reads.GetTraceAsync(project, "tr-old");
        Assert.Equal(2, view.Spans.Count);
        Assert.Equal(3, view.Logs.Count);
        var ids = view.Spans.Select(x => x.Id).Concat(view.Logs.Select(x => x.Id)).ToList();
        Assert.DoesNotContain(Guid.Empty, ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        // Each is the one derived from the row, so the same row is given the same id by any later run.
        foreach (var table in new[] { ClickHouseSchema.SpansTable, ClickHouseSchema.LogsTable })
            Assert.Equal(0L, await ScalarAsync(db, $"SELECT count() FROM {table} WHERE id != {ClickHouseSchema.DerivedIdSql(table)}"));

        // The tie now has an order: the log explorer breaks it on the id, both ways.
        foreach (var ascending in new[] { true, false })
        {
            var logs = await reads.GetLogsAsync(new LogQuery(project, new TimeWindow(0, 1000), Ascending: ascending));
            var byId = logs.OrderBy(l => l.Id.ToString(), StringComparer.Ordinal).Select(l => l.Id).ToList();
            Assert.Equal(ascending ? byId : Enumerable.Reverse(byId), logs.Select(l => l.Id));
        }

        // Once, and the indexes added on upgrade are built for the parts written before them.
        await ClickHouseSchema.EnsureAsync(db);
        await WaitForMutationsAsync(db);
        foreach (var table in new[] { ClickHouseSchema.SpansTable, ClickHouseSchema.LogsTable })
        {
            Assert.Equal(1L, await ScalarAsync(db,
                $"SELECT count() FROM system.mutations WHERE database = currentDatabase() AND table = '{table}' AND position(command, 'UPDATE id =') > 0"));
            Assert.Equal(1L, await ScalarAsync(db,
                $"SELECT count() FROM system.mutations WHERE database = currentDatabase() AND table = '{table}' AND position(command, 'MATERIALIZE INDEX idx_id') > 0"));
        }
        // The live tail's received-time index (TOBS-150) is built for the log parts written before it, once, so a
        // poll no longer reads them in full until a merge rewrites them.
        Assert.Equal(1L, await ScalarAsync(db,
            $"SELECT count() FROM system.mutations WHERE database = currentDatabase() AND table = '{ClickHouseSchema.LogsTable}' AND position(command, 'MATERIALIZE INDEX idx_received_at') > 0"));
        Assert.Equal(1L, await ScalarAsync(db,
            $"SELECT count() FROM system.data_skipping_indices WHERE database = currentDatabase() AND table = '{ClickHouseSchema.LogsTable}' AND name = 'idx_received_at'"));
    }

    private static async Task WaitForMutationsAsync(string db)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (await ScalarAsync(db, "SELECT count() FROM system.mutations WHERE database = currentDatabase() AND NOT is_done") > 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "mutations did not finish within 60 s");
            await Task.Delay(200);
        }
    }

    // The pre-TOBS-143 shapes of the tables the upgrade touches (ClickHouseSchema and ClickHouseRollupSchema as they
    // were): everything else is created by the ensure itself.
    internal static readonly string[] LegacyDdl =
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
