using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-143: DuckDB answers the reads a live comparison found drifting from the Postgres floor on identical data.
/// The trace and log reads hand back every field of each document, in one order; the raw percentiles are the same
/// nearest-rank values; and the reads the floor serves from its 60s rollup (series, top operations, issue series) count
/// the same events on windows whose ends fall inside a minute, which is what the Releases rail asks for. TOBS-159: their
/// p95s are the rollup's histogram estimate on both tiers, equal to the nanosecond.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TierReadParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private MartenObservabilityStore Postgres => new(db.Store, db.ConnectionString);

    private static Dictionary<string, string> Attrs(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    [Fact]
    public async Task Trace_and_log_reads_return_the_same_documents_in_the_same_order()
    {
        var project = Guid.NewGuid();
        var (svc, env, ver) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        // Received with sub-millisecond precision and an offset, so a tier that rounds or drops it shows.
        var received = new DateTimeOffset(2026, 12, 9, 10, 11, 12, TimeSpan.FromHours(2)).AddTicks(1_234_567);
        IngestedSpan S(string spanId, long start, int status = 0, string? fp = null, string? parent = null) => new()
        {
            ProjectId = project, ServiceId = svc, EnvironmentId = env, VersionId = ver, TraceId = "tr-parity",
            SpanId = spanId, ParentSpanId = parent, Name = "GET /checkout", Kind = 2, StartUnixNano = start,
            EndUnixNano = start + 50, DurationNano = 50, StatusCode = status, StatusMessage = status == 2 ? "boom" : null,
            InstanceId = "host-7", Attributes = Attrs(("http.route", "/checkout"), ("tamp.session.id", "sess-1")),
            Fingerprint = fp, ReceiptId = "r-1", ReceivedAt = received,
        };
        IngestedLog L(long time, string body, string? spanId = null, string? fp = null) => new()
        {
            ProjectId = project, ServiceId = svc, EnvironmentId = fp is null ? null : env, VersionId = ver,
            TimeUnixNano = time, SeverityNumber = fp is null ? 9 : 17, SeverityText = fp is null ? "INFO" : "ERROR",
            Body = body, TraceId = "tr-parity", SpanId = spanId, InstanceId = "host-7",
            Attributes = Attrs(("log.category", "App.Checkout")), Fingerprint = fp, ReceiptId = "r-2", ReceivedAt = received,
        };

        // Stored out of order, with a start-time tie between two spans and a time tie between two logs.
        await db.Save(
            S("00000000000000c3", 300, status: 2, fp: "fp-checkout", parent: "00000000000000a1"),
            S("00000000000000b2", 200, parent: "00000000000000a1"),
            S("00000000000000a2", 200, parent: "00000000000000a1"),
            S("00000000000000a1", 100),
            L(250, "charging", spanId: "00000000000000b2"),
            L(310, "card declined", spanId: "00000000000000c3", fp: "fp-log"),
            L(310, "rolled back", spanId: "00000000000000c3"),
            OutsideTheTrace(L(400, "elsewhere")),
            // The same trace id in another project, inside the window: in neither project's trace view nor log page
            // (TOBS-199: the project is compared in Postgres now, as the floor compares it).
            InAnotherProject(S("00000000000000d4", 150)),
            InAnotherProject(L(150, "another project")));

        using var duck = new DuckDbObservabilityStore(db.ConnectionString);
        var expected = await Postgres.GetTraceAsync(project, "tr-parity");
        var actual = await duck.GetTraceAsync(project, "tr-parity");

        // Guard against a vacuous pass: the floor holds every field DuckDB used to drop.
        Assert.Equal(4, expected.Spans.Count);
        Assert.All(expected.Spans, s => Assert.NotEqual(Guid.Empty, s.Id));
        Assert.Contains(expected.Spans, s => s.Fingerprint == "fp-checkout" && s.EnvironmentId == env);
        Assert.Equal(3, expected.Logs.Count);
        Assert.Contains(expected.Logs, l => l.SpanId is not null && l.Fingerprint == "fp-log" && l.Attributes.Count == 1);
        Assert.Equal(TelemetryShape.Of(expected.Spans), TelemetryShape.Of(actual.Spans));
        Assert.Equal(TelemetryShape.Of(expected.Logs), TelemetryShape.Of(actual.Logs));

        // The order itself: spans by start then span id, logs by time then document id (as text).
        Assert.Equal(["00000000000000a1", "00000000000000a2", "00000000000000b2", "00000000000000c3"], actual.Spans.Select(s => s.SpanId));
        Assert.Equal(
            actual.Logs.OrderBy(l => l.TimeUnixNano).ThenBy(l => l.Id.ToString(), StringComparer.Ordinal).Select(l => l.Id),
            actual.Logs.Select(l => l.Id));

        // The log explorer, both directions, including a page that cuts through the time tie.
        foreach (var ascending in new[] { false, true })
        foreach (var limit in new[] { 200, 2 })
        {
            var query = new LogQuery(project, new TimeWindow(0, 1000), Limit: limit, Ascending: ascending);
            var floor = await Postgres.GetLogsAsync(query);
            Assert.NotEmpty(floor);
            Assert.Equal(TelemetryShape.Of(floor), TelemetryShape.Of(await duck.GetLogsAsync(query)));
        }
    }

    private static T InAnotherProject<T>(T doc)
    {
        switch (doc)
        {
            case IngestedSpan span: span.ProjectId = Guid.NewGuid(); break;
            case IngestedLog log: log.ProjectId = Guid.NewGuid(); break;
        }
        return doc;
    }

    // A log of the same project outside the trace: in the explorer's window, but not in the trace view.
    private static IngestedLog OutsideTheTrace(IngestedLog log)
    {
        log.TraceId = "tr-other";
        return log;
    }

    [Fact]
    public async Task Raw_percentiles_are_the_same_nearest_rank_values()
    {
        var project = Guid.NewGuid();
        var (web, worker) = (Guid.NewGuid(), Guid.NewGuid());
        const long ms = 1_000_000;
        // The live comparison's shape: four web spans whose median read 45 ms on Postgres (nearest-rank), 62.5 ms on
        // DuckDB (quantile_cont) and 80 ms on ClickHouse (quantileExact).
        await db.Save(
            Span(project, web, "GET /", 100, 20 * ms), Span(project, web, "GET /", 200, 45 * ms),
            Span(project, web, "GET /", 300, 80 * ms), Span(project, web, "GET /", 400, 120 * ms, status: 2),
            Span(project, worker, "job", 500, 7 * ms), Span(project, worker, "job", 600, 9 * ms),
            Span(project, worker, "job", 700, 11 * ms));

        using var duck = new DuckDbObservabilityStore(db.ConnectionString);
        foreach (var service in new Guid?[] { web, worker, null })
        {
            var query = new SpanQuery(project, new TimeWindow(0, 1000), service);
            Assert.Equal(await Postgres.GetLatencyPercentilesAsync(query), await duck.GetLatencyPercentilesAsync(query));
        }
        Assert.Equal(
            new LatencyPercentiles(4, 45 * ms, 120 * ms, 120 * ms, 1),
            await duck.GetLatencyPercentilesAsync(new SpanQuery(project, new TimeWindow(0, 1000), web)));
        // All seven: ranks 4, 7 and 7.
        Assert.Equal(
            new LatencyPercentiles(7, 20 * ms, 120 * ms, 120 * ms, 1),
            await duck.GetLatencyPercentilesAsync(new SpanQuery(project, new TimeWindow(0, 1000))));
    }

    [Fact]
    public async Task Raw_percentiles_agree_for_every_count_with_ties()
    {
        // TOBS-176: the floor ranks in the database with percentile_disc; this tier ranks a sorted list. Counts either
        // side of where the p95 and p99 ranks step, with ties straddling the ranked positions, and the scope narrowed.
        var project = Guid.NewGuid();
        var (env, ver) = (Guid.NewGuid(), Guid.NewGuid());
        var services = new List<Guid>();
        var docs = new List<object>();
        foreach (var n in new[] { 1, 2, 3, 5, 19, 20, 21, 99, 100, 101, 201 })
        {
            var service = Guid.NewGuid();
            services.Add(service);
            var rng = new Random(n);
            for (var i = 0; i < n; i++)
            {
                var span = Span(project, service, "op", rng.Next(0, 1000), 1000L * rng.Next(1, n / 3 + 2), status: i % 7 == 0 ? 2 : 0);
                if (i % 2 == 0)
                    (span.EnvironmentId, span.VersionId) = (env, ver);
                docs.Add(span);
            }
        }
        await db.Save(docs.ToArray());

        using var duck = new DuckDbObservabilityStore(db.ConnectionString);
        foreach (var service in services.Cast<Guid?>().Append(null))
        foreach (var (e, v) in new (Guid?, Guid?)[] { (null, null), (env, null), (null, ver) })
        {
            var query = new SpanQuery(project, new TimeWindow(0, 1000), service, e, v);
            var floor = await Postgres.GetLatencyPercentilesAsync(query);
            Assert.NotEqual(0, floor.Count);
            Assert.Equal(floor, await duck.GetLatencyPercentilesAsync(query));
        }
    }

    [Fact]
    public async Task Rollup_shaped_reads_count_the_same_events_on_windows_inside_a_minute()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid() };
        const long m = RollupGrid.BucketNanos;
        const long t0 = 1_800_000_000L * 1_000_000_000L; // on the grid
        var times = await SeedOnTheProductionGrid(project, services, t0);

        // Windows whose ends fall inside a minute, as a deploy time and "now" do, and one on the grid.
        var deploy = t0 + 5 * m + 23_456_789_012;
        TimeWindow[] windows =
        [
            new(deploy - 4 * m, deploy),                         // Releases: before
            new(deploy, t0 + 9 * m + 41_000_000_000),            // Releases: after, clipped at "now"
            new(t0 + 17_300_000_000, t0 + 11 * m + 2_000_000_000),
            new(t0, t0 + 10 * m),
        ];

        // Guard against a vacuous pass: the unaligned windows really cut through occupied minutes, so counting by exact
        // time would differ from counting by rollup bucket.
        Assert.Contains(windows, w => times.Count(t => t >= w.StartUnixNano && t < w.EndUnixNano)
                                      != times.Count(t => RollupGrid.BucketOf(t) >= w.StartUnixNano && RollupGrid.BucketOf(t) < w.EndUnixNano));

        using var duck = new DuckDbObservabilityStore(db.ConnectionString);
        foreach (var window in windows)
        {
            foreach (var service in new Guid?[] { null, services[0] })
            {
                var query = new SpanQuery(project, window, service);
                Assert.Equal(await Postgres.GetTopOperationsAsync(query), await duck.GetTopOperationsAsync(query));
                foreach (var buckets in new[] { 1, 3, 7 })
                {
                    Assert.Equal(Counts(await Postgres.GetSpanSeriesAsync(query, buckets)), Counts(await duck.GetSpanSeriesAsync(query, buckets)));
                    var pgOps = await Postgres.GetOperationSeriesAsync(query, buckets);
                    var duckOps = await duck.GetOperationSeriesAsync(query, buckets);
                    Assert.Equal(pgOps.Select(o => $"{o.Operation}:{o.Count}/{o.ErrorCount}:{o.P95Nano}:{string.Join(",", Counts(o.Buckets))}"),
                        duckOps.Select(o => $"{o.Operation}:{o.Count}/{o.ErrorCount}:{o.P95Nano}:{string.Join(",", Counts(o.Buckets))}"));
                }
            }
            foreach (var buckets in new[] { 1, 4 })
                Assert.Equal(Issues(await Postgres.GetIssueSeriesAsync(project, window, buckets)),
                    Issues(await duck.GetIssueSeriesAsync(project, window, buckets)));
        }

        // The Releases rail reads one bucket per side: before and after partition the spans around the deploy minute.
        var minute = RollupGrid.Floor(deploy);
        var before = (await duck.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(minute - 4 * m, minute)), 1)).Single().Count;
        var after = (await duck.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(minute, minute + 4 * m)), 1)).Single().Count;
        var both = (await duck.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(minute - 4 * m, minute + 4 * m)), 1)).Single().Count;
        Assert.True(before > 0 && after > 0);
        Assert.Equal(both, before + after);
    }

    [Fact]
    public async Task Top_operations_outlive_raw_retention_and_break_ties_in_one_order_on_both_tiers()
    {
        // TOBS-172: DuckDB answered the top operations and the operation series from raw spans, which are kept for the
        // telemetry retention only, while the floor reads its rollup, kept longer: for a window 60 days back the floor
        // listed the operations and DuckDB none. The floor also broke a tie in the database's collation.
        var project = Guid.NewGuid();
        var (web, worker) = (Guid.NewGuid(), Guid.NewGuid());
        const long m = RollupGrid.BucketNanos;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        var t0 = RollupGrid.Floor(now) - 60L * 24 * 60 * m;
        // Five operations tied at three calls, whose names sort differently by a linguistic collation than ordinally,
        // and one ahead of them. Each operation's first span failed.
        (string Name, int Calls)[] operations = [("b-op", 3), ("_op", 3), ("a_op", 3), ("z-op", 5), ("B-op", 3), ("A-op", 3)];
        var acc = new RollupAccumulator();
        var spans = new List<IngestedSpan>();
        foreach (var (name, calls) in operations)
            for (var i = 0; i < calls; i++)
            {
                var start = t0 + (spans.Count % 7) * m + (spans.Count * 7_919_000_000L) % m;
                var span = Span(project, i % 2 == 0 ? web : worker, name, start, 1_000_000 + i * 10_000, status: i == 0 ? 2 : 0);
                spans.Add(span);
                acc.AddStoredSpan(span);
            }
        await new MartenEventSink(db.Store).WriteAsync(new AdmittedBatch([], [], [], spans, [], [], acc.Build()));

        // Raw retention prunes the spans; the rollup keeps them.
        using var duck = new DuckDbObservabilityStore(db.ConnectionString);
        var all = new SpanQuery(project, new TimeWindow(t0, t0 + 7 * m));
        Assert.Equal(spans.Count, (await duck.GetLatencyPercentilesAsync(all)).Count);
        await using (var session = db.Store.LightweightSession())
        {
            session.DeleteWhere<IngestedSpan>(x => x.ProjectId == project);
            await session.SaveChangesAsync();
        }
        Assert.Equal(0, (await duck.GetLatencyPercentilesAsync(all)).Count);

        // Ordinal order, whatever the collation: "A-op" < "B-op" < "_op" < "a_op" < "b-op", and the limit cuts the tie.
        Assert.Equal([new("z-op", 5, 1), new("A-op", 3, 1), new("B-op", 3, 1)], await duck.GetTopOperationsAsync(all, 3));
        Assert.Equal(operations.Length, (await duck.GetTopOperationsAsync(all, 0)).Count); // non-positive: the default
        TimeWindow[] windows = [all.Window, new(t0 + 17_300_000_000, t0 + 4 * m + 2_000_000_000), new(t0 + m + 1, t0 + 6 * m - 1)];
        foreach (var window in windows)
        foreach (var service in new Guid?[] { null, web })
        foreach (var limit in new[] { 10, 3, 2, int.MaxValue })
        {
            var query = new SpanQuery(project, window, service);
            var floor = await Postgres.GetTopOperationsAsync(query, limit);
            Assert.NotEmpty(floor);
            Assert.Equal(floor, await duck.GetTopOperationsAsync(query, limit));
            // The operations the Overview joins its p95 and sparkline from are the same rows, in the same order.
            foreach (var tier in new IObservabilityStore[] { Postgres, duck })
                Assert.Equal(floor, (await tier.GetOperationSeriesAsync(query, 4, limit)).Select(o => new OperationStat(o.Operation, o.Count, o.ErrorCount)));
        }
    }

    [Fact]
    public async Task Series_p95_is_the_rollup_estimate_on_both_tiers_across_every_band_edge()
    {
        // TOBS-159: DuckDB used to report an exact nearest-rank p95 per series bucket where the floor estimates one from
        // the rollup's latency histogram, so the same spans charted differently by tier. Minute i holds one span just
        // under the floor of histogram band i and one exactly on it, so a duration put in the wrong band moves the
        // band the maximum falls in and with it the clamp, and the p95 no longer matches.
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        const long m = RollupGrid.BucketNanos;
        var t0 = RollupGrid.Floor(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L) - 40 * m;
        var acc = new RollupAccumulator();
        var spans = new List<IngestedSpan>();
        for (var band = 1; band < LatencyHistogram.Buckets; band++)
        {
            var floor = LatencyHistogram.BucketFloorNano(band);
            foreach (var duration in new[] { floor - 1, floor })
            {
                var s = Span(project, svc, $"op-{band % 3}", t0 + (band - 1) * m + duration % 1_000_000_000, duration);
                spans.Add(s);
                acc.AddStoredSpan(s);
            }
        }
        // A minute whose durations spread across several bands, where the estimate and the nearest rank differ.
        for (var i = 0; i < 40; i++)
        {
            var s = Span(project, svc, "op-spread", t0 + 32 * m + i * 1_000_000_000L, 1_000_000 + i * 150_000);
            spans.Add(s);
            acc.AddStoredSpan(s);
        }
        await new MartenEventSink(db.Store).WriteAsync(new AdmittedBatch([], [], [], spans, [], [], acc.Build()));

        using var duck = new DuckDbObservabilityStore(db.ConnectionString);
        var window = new TimeWindow(t0, t0 + 33 * m);
        foreach (var buckets in new[] { 33, 11, 1 })
        {
            var query = new SpanQuery(project, window);
            var floorSeries = await Postgres.GetSpanSeriesAsync(query, buckets);
            Assert.Equal(Counts(floorSeries), Counts(await duck.GetSpanSeriesAsync(query, buckets)));
            var floorOps = await Postgres.GetOperationSeriesAsync(query, buckets);
            Assert.Equal(floorOps.Select(o => $"{o.Operation}:{o.P95Nano}:{string.Join(",", Counts(o.Buckets))}"),
                (await duck.GetOperationSeriesAsync(query, buckets)).Select(o => $"{o.Operation}:{o.P95Nano}:{string.Join(",", Counts(o.Buckets))}"));
            if (buckets == 33)
            {
                // Guard against a vacuous pass: each band-edge minute clamps to the span on the floor, and the spread
                // minute's estimate is not the nearest-rank value the raw percentile read gives for the same spans.
                for (var band = 1; band < LatencyHistogram.Buckets; band++)
                    Assert.Equal(LatencyHistogram.BucketFloorNano(band), floorSeries[band - 1].P95Nano);
                var spread = new SpanQuery(project, new TimeWindow(t0 + 32 * m, t0 + 33 * m));
                Assert.NotEqual((long)(await duck.GetLatencyPercentilesAsync(spread)).P95, floorSeries[32].P95Nano);
            }
        }
    }

    // Each bucket's volume, errors and p95 (TOBS-159: the p95 is compared exactly, not within a tolerance).
    private static string[] Counts(IEnumerable<SeriesBucket> series) =>
        series.Select(b => $"{b.StartUnixNano}:{b.Count}/{b.ErrorCount}:{b.P95Nano}").ToArray();

    private static string[] Issues(IEnumerable<IssueSeries> series) =>
        series.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
            .Select(i => $"{i.Fingerprint}:{string.Join(",", i.Buckets)}:{i.Sessions}").ToArray();

    // Spans and logs admitted as the evaluator admits them, rolled up on the production 60s grid, spread over a dozen
    // minutes with several per minute. Returns the span start times.
    private async Task<List<long>> SeedOnTheProductionGrid(Guid project, Guid[] services, long t0)
    {
        var rng = new Random(143);
        var ops = new[] { "op-a", "op-b", "op-c" };
        var acc = new RollupAccumulator();
        var spans = new List<IngestedSpan>();
        var logs = new List<IngestedLog>();
        for (var i = 0; i < 240; i++)
        {
            var t = t0 + rng.NextInt64(-2 * RollupGrid.BucketNanos, 12 * RollupGrid.BucketNanos);
            var isError = rng.Next(100) < 25;
            var s = Span(project, services[rng.Next(services.Length)], ops[rng.Next(ops.Length)], t, rng.Next(1_000, 90_000_000),
                status: isError ? 2 : 0, fingerprint: isError ? $"fp-{rng.Next(3)}" : null,
                attrs: rng.Next(2) == 0 ? new() { ["tamp.session.id"] = $"s-{rng.Next(4)}" } : null);
            spans.Add(s);
            acc.AddStoredSpan(s);
        }
        for (var i = 0; i < 60; i++)
        {
            var l = Log(project, services[rng.Next(services.Length)], t0 + rng.NextInt64(0, 10 * RollupGrid.BucketNanos), "failed",
                severity: 17, fingerprint: $"fp-log-{rng.Next(2)}");
            logs.Add(l);
            acc.AddStoredLog(l);
        }
        await new MartenEventSink(db.Store).WriteAsync(new AdmittedBatch([], [], [], spans, logs, [], acc.Build()));
        return spans.Select(s => s.StartUnixNano).ToList();
    }
}
