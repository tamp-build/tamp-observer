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
/// the same events on windows whose ends fall inside a minute, which is what the Releases rail asks for.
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
            OutsideTheTrace(L(400, "elsewhere")));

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
                    Assert.Equal(pgOps.Select(o => $"{o.Operation}:{o.Count}/{o.ErrorCount}:{string.Join(",", Counts(o.Buckets))}"),
                        duckOps.Select(o => $"{o.Operation}:{o.Count}/{o.ErrorCount}:{string.Join(",", Counts(o.Buckets))}"));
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

    private static string[] Counts(IEnumerable<SeriesBucket> series) =>
        series.Select(b => $"{b.StartUnixNano}:{b.Count}/{b.ErrorCount}").ToArray();

    private static string[] Issues(IEnumerable<IssueSeries> series) =>
        series.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
            .Select(i => $"{i.Fingerprint}:{string.Join(",", i.Buckets)}:{i.Sessions}").ToArray();

    // Spans and logs admitted as the evaluator admits them, rolled up on the production 60s grid, spread over a dozen
    // minutes with several per minute. Returns the span start times.
    private async Task<List<long>> SeedOnTheProductionGrid(Guid project, Guid[] services, long t0)
    {
        var rng = new Random(143);
        // Lower-case names: the floor breaks a top-operations tie in the database's collation, the others ordinally.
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
