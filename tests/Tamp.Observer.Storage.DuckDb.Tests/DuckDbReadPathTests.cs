using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// Span, trace, log and metric reads of the DuckDB tier against seeded Postgres rows: filters, ordering,
/// limits, bucketing and the empty cases. Every assertion is on rows that went through Marten into Postgres
/// and back out through DuckDB's postgres scanner.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DuckDbReadPathTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private DuckDbObservabilityStore Reads => db.Reads;

    [Fact]
    public async Task Latency_percentiles_are_zero_when_the_window_is_empty()
    {
        var p = await Reads.GetLatencyPercentilesAsync(new SpanQuery(Guid.NewGuid(), new TimeWindow(0, 1000)));

        Assert.Equal(new LatencyPercentiles(0, 0, 0, 0), p);
    }

    [Fact]
    public async Task Latency_percentiles_span_every_service_when_unfiltered()
    {
        var project = Guid.NewGuid();
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            Span(project, a, "op", 10, 100), Span(project, a, "op", 20, 200),
            Span(project, b, "op", 30, 300), Span(project, b, "op", 40, 400),
            Span(project, a, "op", 1000, 9999),         // end of the half-open window: excluded
            Span(Guid.NewGuid(), a, "op", 50, 9999));   // another project: excluded

        var p = await Reads.GetLatencyPercentilesAsync(new SpanQuery(project, new TimeWindow(0, 1000)));

        // Nearest-rank (TOBS-143) over [100, 200, 300, 400]: ranks ceil(2), ceil(3.8) and ceil(3.96).
        Assert.Equal(4, p.Count);
        Assert.Equal(200, p.P50);
        Assert.Equal(400, p.P95);
        Assert.Equal(400, p.P99);

        var onlyB = await Reads.GetLatencyPercentilesAsync(new SpanQuery(project, new TimeWindow(0, 1000), b));
        Assert.Equal(2, onlyB.Count);
        Assert.Equal(300, onlyB.P50);
    }

    [Fact]
    public async Task Top_operations_order_by_count_then_name_and_honour_the_limit()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await db.Save(
            Span(project, svc, "alpha", 1, 1), Span(project, svc, "alpha", 2, 1), Span(project, svc, "alpha", 3, 1),
            Span(project, svc, "charlie", 4, 1), Span(project, svc, "charlie", 5, 1, status: 2),
            Span(project, svc, "bravo", 6, 1, status: 2), Span(project, svc, "bravo", 7, 1, status: 2),
            Span(project, svc, "delta", 8, 1));
        var query = new SpanQuery(project, new TimeWindow(0, 100));

        var all = await Reads.GetTopOperationsAsync(query);
        Assert.Equal(
            [new("alpha", 3, 0), new("bravo", 2, 2), new("charlie", 2, 1), new("delta", 1, 0)],
            all);

        var two = await Reads.GetTopOperationsAsync(query, limit: 2);
        Assert.Equal([new OperationStat("alpha", 3, 0), new OperationStat("bravo", 2, 2)], two);

        // A non-positive limit clamps up to one row rather than producing invalid SQL.
        var clamped = await Reads.GetTopOperationsAsync(query, limit: 0);
        Assert.Equal([new OperationStat("alpha", 3, 0)], clamped);

        Assert.Empty(await Reads.GetTopOperationsAsync(new SpanQuery(Guid.NewGuid(), new TimeWindow(0, 100))));
    }

    [Fact]
    public async Task Trace_view_maps_every_span_and_log_field()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        var root = Span(project, svc, "GET /orders", 100, 50, trace: "trace-full", spanId: "root0001");
        root.VersionId = Guid.NewGuid();
        var child = Span(project, svc, "db.query", 110, 30, status: 2, trace: "trace-full", spanId: "child001",
            attrs: new() { ["db.system"] = "postgresql", ["retries"] = "3" });
        child.ParentSpanId = "root0001";
        child.Kind = 3;
        child.StatusMessage = "timeout";
        child.VersionId = root.VersionId;
        var log = Log(project, svc, 120, "query failed", severity: 17, trace: "trace-full");
        log.VersionId = root.VersionId;
        log.SeverityText = "ERROR";
        log.InstanceId = "host-7";
        await db.Save(root, child, log,
            Span(project, svc, "other", 100, 1, trace: "trace-other"),
            Span(Guid.NewGuid(), svc, "foreign", 100, 1, trace: "trace-full"));

        var view = await Reads.GetTraceAsync(project, "trace-full");

        Assert.Equal(2, view.Spans.Count);
        var c = view.Spans.Single(s => s.SpanId == "child001");
        Assert.Equal(project, c.ProjectId);
        Assert.Equal(svc, c.ServiceId);
        Assert.Equal(root.VersionId, c.VersionId);
        Assert.Equal("trace-full", c.TraceId);
        Assert.Equal("root0001", c.ParentSpanId);
        Assert.Equal("db.query", c.Name);
        Assert.Equal(3, c.Kind);
        Assert.Equal(110, c.StartUnixNano);
        Assert.Equal(140, c.EndUnixNano);
        Assert.Equal(30, c.DurationNano);
        Assert.Equal(2, c.StatusCode);
        Assert.Equal("timeout", c.StatusMessage);
        Assert.Equal("postgresql", c.Attributes["db.system"]);
        Assert.Equal("3", c.Attributes["retries"]);
        Assert.Equal("host-1", c.InstanceId);
        Assert.Equal(child.ReceiptId, c.ReceiptId);

        var r = view.Spans.Single(s => s.SpanId == "root0001");
        Assert.Null(r.ParentSpanId);
        Assert.Null(r.StatusMessage);
        Assert.Empty(r.Attributes);

        var l = Assert.Single(view.Logs);
        Assert.Equal(svc, l.ServiceId);
        Assert.Equal(root.VersionId, l.VersionId);
        Assert.Equal(120, l.TimeUnixNano);
        Assert.Equal(17, l.SeverityNumber);
        Assert.Equal("ERROR", l.SeverityText);
        Assert.Equal("query failed", l.Body);
        Assert.Equal("trace-full", l.TraceId);
        Assert.Equal("host-7", l.InstanceId);
        Assert.Equal(log.ReceiptId, l.ReceiptId);
    }

    [Fact]
    public async Task Trace_view_is_empty_for_an_unknown_trace()
    {
        var view = await Reads.GetTraceAsync(Guid.NewGuid(), "no-such-trace");

        Assert.Empty(view.Spans);
        Assert.Empty(view.Logs);
    }

    [Fact]
    public async Task Span_series_buckets_volume_errors_and_histogram_p95()
    {
        var project = Guid.NewGuid();
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            Span(project, a, "GET /a", 10, 100), Span(project, a, "GET /a", 20, 300, status: 2),
            Span(project, b, "GET /c", 300, 1000),
            Span(project, a, "GET /b", 600, 50),
            Span(project, a, "GET /a", 1000, 1)); // window end: excluded
        var window = new TimeWindow(0, 1000);

        var all = await Reads.GetSpanSeriesAsync(new SpanQuery(project, window), buckets: 4);
        Assert.Equal([0L, 250, 500, 750], all.Select(x => x.StartUnixNano));
        Assert.Equal([2L, 1, 1, 0], all.Select(x => x.Count));
        Assert.Equal([1L, 0, 0, 0], all.Select(x => x.ErrorCount));
        Assert.Equal([300L, 1000, 50, 0], all.Select(x => x.P95Nano)); // the histogram estimate, clamped to each slowest span

        var onlyA = await Reads.GetSpanSeriesAsync(new SpanQuery(project, window, a), buckets: 4);
        Assert.Equal([2L, 0, 1, 0], onlyA.Select(x => x.Count));

        // Bucket count clamps to at least one, covering the whole window.
        var one = await Reads.GetSpanSeriesAsync(new SpanQuery(project, new TimeWindow(0, 2500)), buckets: 0);
        var single = Assert.Single(one);
        Assert.Equal(0, single.StartUnixNano);
        Assert.Equal(5, single.Count);
        Assert.Equal(1, single.ErrorCount);
    }

    [Fact]
    public async Task Span_series_is_zero_filled_for_an_empty_window()
    {
        var series = await Reads.GetSpanSeriesAsync(new SpanQuery(Guid.NewGuid(), new TimeWindow(0, 300)), buckets: 3);

        Assert.Equal([0L, 100, 200], series.Select(x => x.StartUnixNano));
        Assert.All(series, x => Assert.Equal((0L, 0L, 0L), (x.Count, x.ErrorCount, x.P95Nano)));
    }

    [Fact]
    public async Task Operation_series_ranks_operations_and_spreads_each_over_buckets()
    {
        var project = Guid.NewGuid();
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            Span(project, a, "GET /a", 10, 100), Span(project, a, "GET /a", 20, 300, status: 2),
            Span(project, a, "GET /a", 800, 200),
            Span(project, b, "GET /c", 300, 1000),
            Span(project, a, "GET /b", 600, 50));
        var window = new TimeWindow(0, 1000);

        var top = await Reads.GetOperationSeriesAsync(new SpanQuery(project, window), buckets: 4, limit: 2);
        Assert.Equal(["GET /a", "GET /b"], top.Select(o => o.Operation)); // ties broken by name
        var opA = top[0];
        Assert.Equal((3L, 1L), (opA.Count, opA.ErrorCount));
        Assert.Equal(300, opA.P95Nano); // the histogram estimate over [100, 200, 300], clamped to the slowest
        Assert.Equal([2L, 0, 0, 1], opA.Buckets.Select(x => x.Count));
        Assert.Equal([1L, 0, 0, 0], opA.Buckets.Select(x => x.ErrorCount));
        Assert.Equal([0L, 250, 500, 750], opA.Buckets.Select(x => x.StartUnixNano));
        Assert.Equal([0L, 0, 1, 0], top[1].Buckets.Select(x => x.Count));

        // A non-positive limit falls back to the default of ten, so every operation is returned.
        var all = await Reads.GetOperationSeriesAsync(new SpanQuery(project, window), buckets: 4, limit: 0);
        Assert.Equal(["GET /a", "GET /b", "GET /c"], all.Select(o => o.Operation));

        var onlyB = await Reads.GetOperationSeriesAsync(new SpanQuery(project, window, b), buckets: 4);
        var c = Assert.Single(onlyB);
        Assert.Equal("GET /c", c.Operation);
        Assert.Equal([0L, 1, 0, 0], c.Buckets.Select(x => x.Count));

        Assert.Empty(await Reads.GetOperationSeriesAsync(new SpanQuery(Guid.NewGuid(), window), buckets: 4));
    }

    [Fact]
    public async Task Metric_reads_keep_the_latest_point_per_key_and_bucket()
    {
        var project = Guid.NewGuid();
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            Metric(project, a, "queue.depth", 2.5, 200),
            Metric(project, a, "queue.depth", 1.5, 100), // older point in the same bucket: superseded
            Metric(project, b, "queue.depth", 9, 150),
            Metric(project, a, "queue.depth", 3.25, 600),
            Metric(project, a, "alive", 1, 50),
            Metric(project, a, "queue.depth", 99, 1000),  // window end: excluded
            Metric(Guid.NewGuid(), a, "queue.depth", 42, 100));
        var window = new TimeWindow(0, 1000);

        var latest = await Reads.GetLatestMetricsAsync(project, window);
        Assert.Equal(["alive", "queue.depth", "queue.depth"], latest.Select(m => m.Name)); // ordinal by name
        Assert.Equal(new MetricLatest("alive", a, 1, 50, MetricKinds.Gauge, 1), latest[0]);
        Assert.Contains(new MetricLatest("queue.depth", a, 3.25, 600, MetricKinds.Gauge, 1), latest);
        Assert.Contains(new MetricLatest("queue.depth", b, 9, 150, MetricKinds.Gauge, 1), latest);

        // Across services, each bucket combines every service live at its newest instant (TOBS-158): b's 9 is the
        // gauge's other series in both, so they average with a's 2.5 and 3.25.
        var all = await Reads.GetMetricSeriesAsync(project, "queue.depth", window, buckets: 2);
        Assert.Equal([new MetricBucket(0, 5.75), new MetricBucket(500, 6.125)], all);

        var onlyB = await Reads.GetMetricSeriesAsync(project, "queue.depth", window, buckets: 2, serviceId: b);
        Assert.Equal([new MetricBucket(0, 9), new MetricBucket(500, null)], onlyB);

        var none = await Reads.GetMetricSeriesAsync(project, "no.such.metric", window, buckets: 0);
        Assert.Equal([new MetricBucket(0, null)], none);

        Assert.Empty(await Reads.GetLatestMetricsAsync(Guid.NewGuid(), window));
    }

    /// <summary>
    /// TOBS-155: the attribute sets of one metric that share a timestamp are combined the same way on both tiers,
    /// whatever order each scan returns them in: a sum adds them (in ascending order, so 0.1 + 0.2 + 0.3 is one fixed
    /// double), a gauge averages them, a non-finite point beside a finite one is left out, and an all-non-finite tie
    /// stays non-finite in the latest read but is a null bucket in the series. Points stored before the kind was
    /// recorded read as gauges. TOBS-158: the instances differ too, so DuckDB's series key, built from the document's
    /// instance and attributes, has to match the floor's.
    /// </summary>
    [Fact]
    public async Task Tied_metric_points_combine_identically_on_Postgres_and_DuckDB()
    {
        var project = Guid.NewGuid();
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            Metric(project, a, "bytes.sent", 0.3, 600, MetricKinds.Sum, "x"),
            Metric(project, a, "bytes.sent", 0.1, 600, MetricKinds.Sum, "y", instance: "instance-2"),
            Metric(project, a, "bytes.sent", 0.2, 600, MetricKinds.Sum, "z"),
            Metric(project, a, "bytes.sent", 50, 100, MetricKinds.Sum, "x"), // older point of x: not in the latest reading
            Metric(project, a, "temp", 30, 400, attribute: "p"),
            Metric(project, a, "temp", 20, 400, attribute: "q"),
            Metric(project, a, "temp", double.NaN, 400, attribute: "r"),
            Metric(project, b, "temp", 100, 300), // another service: its own reading
            Metric(project, a, "stale", double.NaN, 700, attribute: "s"),
            Metric(project, a, "stale", double.PositiveInfinity, 700, attribute: "t"),
            Metric(project, a, "stale", 1, 200, attribute: "s"));
        var window = new TimeWindow(0, 1000);
        var postgres = new Tamp.Observer.Storage.Postgres.MartenObservabilityStore(db.Store, db.ConnectionString);

        var latest = await Reads.GetLatestMetricsAsync(project, window);
        Assert.Equal(
            [
                new MetricLatest("bytes.sent", a, 0.1 + 0.2 + 0.3, 600, MetricKinds.Sum, 3),
                new MetricLatest("stale", a, double.NaN, 700, MetricKinds.Gauge, 2),
                new MetricLatest("temp", a, 25, 400, MetricKinds.Gauge, 2),
                new MetricLatest("temp", b, 100, 300, MetricKinds.Gauge, 1),
            ],
            latest.OrderBy(m => m.Name, StringComparer.Ordinal).ThenByDescending(m => m.TimeUnixNano));
        Assert.Equal(await postgres.GetLatestMetricsAsync(project, window), latest);

        foreach (var (name, expected) in new (string, double?[])[]
        {
            ("bytes.sent", [50, 0.1 + 0.2 + 0.3]),
            ("temp", [50, null]), // across services: a's 30 and 20 and b's 100, live at a's instant (TOBS-158)
            ("stale", [1, null]), // the newer bucket held only non-finite points
        })
        {
            var series = await Reads.GetMetricSeriesAsync(project, name, window, buckets: 2);
            Assert.Equal(expected, series.Select(x => x.Value));
            Assert.Equal(await postgres.GetMetricSeriesAsync(project, name, window, buckets: 2), series);
        }
    }
}
