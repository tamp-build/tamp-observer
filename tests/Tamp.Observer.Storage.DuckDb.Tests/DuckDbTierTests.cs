using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.DuckDb;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// Proves the DuckDB on-demand accelerator (ADR 0005 middle tier) as a third IObservabilityStore
/// translator: spans written to the Postgres system of record (via Marten) are aggregated by an embedded
/// DuckDB attaching Postgres, with native nearest-rank percentiles / GROUP BY. Same interface as the Postgres and
/// ClickHouse providers.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DuckDbTierTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private DuckDbObservabilityStore _reads = null!;

    public async Task InitializeAsync()
    {
        // A database of its own per test: DuckDB attaches the database as it stands when first queried.
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        // The rollup tables the operation reads use (TOBS-172), before DuckDB first attaches.
        await RollupSchema.EnsureAsync(_conn);
        // Nanosecond timestamps: key the rollup-shaped reads by an exact grid (TOBS-143).
        _reads = new DuckDbObservabilityStore(_conn) { RollupBucketNanos = 1 };
    }

    public async Task DisposeAsync()
    {
        _reads.Dispose();
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task Exception_stacktraces_of_a_release_are_distinct_newest_first()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        var otherVersion = Guid.NewGuid();
        await using (var s = _store.LightweightSession())
        {
            IngestedLog Log(Guid v, long at, string? stack, string? fingerprint = "fp-stacks")
            {
                var attrs = new Dictionary<string, string>();
                if (stack is not null)
                    attrs["exception.stacktrace"] = stack;
                return new IngestedLog
                {
                    ProjectId = project,
                    ServiceId = service,
                    VersionId = v,
                    TimeUnixNano = at,
                    SeverityNumber = 17,
                    SeverityText = "ERROR",
                    Body = "boom",
                    Fingerprint = fingerprint,
                    Attributes = attrs,
                    InstanceId = "host-1",
                    ReceiptId = Guid.NewGuid().ToString("N"),
                    ReceivedAt = DateTimeOffset.UtcNow,
                };
            }
            s.Store(Log(version, 1000, "    at a (https://h/old.js:1:1)"));
            s.Store(Log(version, 2000, "    at b (https://h/app.min.js:1:2)"));
            s.Store(Log(version, 3000, "    at b (https://h/app.min.js:1:2)"));
            s.Store(Log(version, 4000, null));
            s.Store(Log(otherVersion, 5000, "    at c (https://h/other.js:1:1)"));
            s.Store(new IngestedSpan
            {
                ProjectId = project,
                ServiceId = service,
                VersionId = version,
                TraceId = "t-stacks",
                SpanId = "s-stacks",
                Name = "GET /",
                StartUnixNano = 2500,
                EndUnixNano = 2600,
                StatusCode = 2,
                Fingerprint = "fp-span",
                Attributes = new() { ["exception.stacktrace"] = "    at d (https://h/span.js:1:1)" },
                InstanceId = "host-1",
                ReceiptId = Guid.NewGuid().ToString("N"),
                ReceivedAt = DateTimeOffset.UtcNow,
            });
            await s.SaveChangesAsync();
        }

        var stacks = await _reads.GetExceptionStacktracesAsync(project, version);
        var limited = await _reads.GetExceptionStacktracesAsync(project, version, limit: 1);

        Assert.NotNull(stacks);
        Assert.Equal(
            ["    at b (https://h/app.min.js:1:2)", "    at d (https://h/span.js:1:1)", "    at a (https://h/old.js:1:1)"],
            stacks);
        Assert.Equal(["    at b (https://h/app.min.js:1:2)"], limited);
    }

    [Fact]
    public async Task Latest_exception_carries_the_release_it_came_from()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var oldVersion = Guid.NewGuid();
        var newVersion = Guid.NewGuid();
        // The DuckDB read attaches both Marten tables, which Marten only creates on first write: seed a span.
        await StoreSpans(project, service, oldVersion, "trace-r", ("op", 500, 1, 0));
        await using (var s = _store.LightweightSession())
        {
            foreach (var (version, at, message) in new[] { (oldVersion, 1000L, "old"), (newVersion, 2000L, "new") })
            {
                s.Store(new IngestedLog
                {
                    ProjectId = project,
                    ServiceId = service,
                    VersionId = version,
                    TimeUnixNano = at,
                    SeverityNumber = 17,
                    SeverityText = "ERROR",
                    Body = message,
                    Fingerprint = "fp-release",
                    Attributes = new()
                    {
                        ["exception.type"] = "TypeError",
                        ["exception.message"] = message,
                        ["exception.stacktrace"] = "    at u (https://h/app.min.js:1:2)",
                    },
                    InstanceId = "host-1",
                    ReceiptId = Guid.NewGuid().ToString("N"),
                    ReceivedAt = DateTimeOffset.UtcNow,
                });
            }
            await s.SaveChangesAsync();
        }

        var ex = await _reads.GetLatestExceptionAsync(project, "fp-release");

        Assert.NotNull(ex);
        Assert.Equal("new", ex!.Message);
        Assert.Equal(service, ex.ServiceId);
        Assert.Equal(newVersion, ex.VersionId);
    }

    [Fact]
    public async Task Aggregates_over_postgres_via_duckdb()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();

        await StoreSpans(project, service, version, "trace-1",
            ("op1", 1000, 10, 0), ("op1", 1010, 20, 0), ("op1", 1020, 30, 0),
            ("op2", 1030, 40, 2), ("op2", 1040, 50, 0));
        await StoreSpans(project, Guid.NewGuid(), version, "trace-x", ("other", 5000, 999, 0)); // out of window / other service
        await StoreLog(project, service, version, "trace-1", "boom");

        var query = new SpanQuery(project, new TimeWindow(1000, 2000), ServiceId: service);

        var p = await _reads.GetLatencyPercentilesAsync(query);
        Assert.Equal(5, p.Count);
        Assert.InRange(p.P50, 10, 50);
        Assert.True(p.P50 <= p.P95 && p.P95 <= p.P99);
        Assert.InRange(p.P99, 40, 50);

        var top = await _reads.GetTopOperationsAsync(query);
        Assert.Equal(2, top.Count);
        Assert.Equal(new OperationStat("op1", 3, 0), top[0]);
        Assert.Equal(new OperationStat("op2", 2, 1), top[1]);

        var view = await _reads.GetTraceAsync(project, "trace-1");
        Assert.Equal(5, view.Spans.Count);
        Assert.Single(view.Logs);
        Assert.Equal("boom", view.Logs[0].Body);
    }

    [Fact]
    public async Task Span_series_has_native_p95_and_operation_series()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        await StoreSpans(project, service, version, "trace-s",
            ("op1", 1000, 10, 0), ("op1", 1010, 20, 0), ("op1", 1020, 30, 0),
            ("op2", 1030, 40, 2), ("op2", 1040, 50, 0));
        var query = new SpanQuery(project, new TimeWindow(1000, 2000), ServiceId: service);

        var series = await _reads.GetSpanSeriesAsync(query, buckets: 1);
        Assert.Single(series);
        Assert.Equal(5, series[0].Count);
        Assert.Equal(50, series[0].P95Nano); // the histogram estimate over [10..50], clamped to the slowest

        var ops = await _reads.GetOperationSeriesAsync(query, buckets: 1);
        Assert.Equal(2, ops.Count);
        var op1 = ops.Single(o => o.Operation == "op1");
        Assert.Equal(3, op1.Count);
        Assert.Equal(3, op1.Buckets[0].Count);
        var op2 = ops.Single(o => o.Operation == "op2");
        Assert.Equal(2, op2.Count);
        Assert.Equal(1, op2.ErrorCount);
        Assert.True(op2.P95Nano >= op1.P95Nano); // op2 is slower
    }

    [Fact]
    public async Task Metrics_latest_and_series_via_duckdb()
    {
        var project = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await using (var s = _store.LightweightSession())
        {
            s.Store(new IngestedMetric { ProjectId = project, ServiceId = a, Name = "sample.active_count", Value = 10, TimeUnixNano = 1000, ReceiptId = "r", ReceivedAt = DateTimeOffset.UtcNow });
            s.Store(new IngestedMetric { ProjectId = project, ServiceId = a, Name = "sample.active_count", Value = 25, TimeUnixNano = 2000, ReceiptId = "r", ReceivedAt = DateTimeOffset.UtcNow });
            s.Store(new IngestedMetric { ProjectId = project, ServiceId = a, Name = "up", Value = 1, TimeUnixNano = 2000, ReceiptId = "r", ReceivedAt = DateTimeOffset.UtcNow });
            s.Store(new IngestedMetric { ProjectId = project, ServiceId = b, Name = "up", Value = 0, TimeUnixNano = 2000, ReceiptId = "r", ReceivedAt = DateTimeOffset.UtcNow });
            await s.SaveChangesAsync();
        }

        var latest = await _reads.GetLatestMetricsAsync(project, new TimeWindow(1000, 3000));
        Assert.Equal(25, latest.Single(m => m.Name == "sample.active_count").Value);
        Assert.Equal(2, latest.Count(m => m.Name == "up"));
        Assert.Equal(0, latest.Single(m => m.Name == "up" && m.ServiceId == b).Value);

        var series = await _reads.GetMetricSeriesAsync(project, "sample.active_count", new TimeWindow(1000, 3000), buckets: 2);
        Assert.Equal(2, series.Count);
        Assert.Equal(10, series[0].Value);
        Assert.Equal(25, series[1].Value);
    }

    [Fact]
    public async Task Session_occurrences_and_issue_counts_via_duckdb()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        await using (var s = _store.LightweightSession())
        {
            IngestedSpan Span(string session, long at, string? fp) => new()
            {
                ProjectId = project, ServiceId = service, VersionId = Guid.NewGuid(), TraceId = $"t-{at}",
                SpanId = Guid.NewGuid().ToString("N")[..16], Name = "op", StartUnixNano = at, EndUnixNano = at + 1,
                DurationNano = 1, StatusCode = fp is null ? 0 : 2, Fingerprint = fp,
                Attributes = new Dictionary<string, string> { ["tamp.session.id"] = session },
                ReceiptId = "r", ReceivedAt = DateTimeOffset.UtcNow,
            };
            s.Store(Span("s1", 3000, "fp-b"));
            s.Store(Span("s1", 1000, "fp-a"));
            s.Store(Span("s1", 1500, null));
            s.Store(Span("s2", 1200, "fp-a"));
            s.Store(new IngestedLog
            {
                ProjectId = project, ServiceId = service, VersionId = Guid.NewGuid(), TimeUnixNano = 2000,
                SeverityNumber = 17, Body = "boom", Fingerprint = "fp-a",
                Attributes = new Dictionary<string, string> { ["tamp.session.id"] = "s1" },
                ReceiptId = "r", ReceivedAt = DateTimeOffset.UtcNow,
            });
            await s.SaveChangesAsync();
        }

        var occ = await _reads.GetOccurrencesBySessionAsync(project, "s1");
        Assert.Equal([1000L, 2000L, 3000L], occ.Select(o => o.AtUnixNano));
        Assert.Equal(["span", "log", "span"], occ.Select(o => o.Source));
        Assert.Equal("t-1000", occ[0].TraceId);
        Assert.Equal(service, occ[0].ServiceId);

        var counts = await _reads.GetSessionIssueCountsAsync(project, ["s1", "s2", "s-none"]);
        Assert.NotNull(counts);
        Assert.Equal(2, counts!["s1"]);
        Assert.Equal(1, counts["s2"]);
        Assert.False(counts.ContainsKey("s-none"));
        Assert.Empty((await _reads.GetSessionIssueCountsAsync(project, []))!);
    }

    [Fact]
    public async Task Top_issue_per_operation_via_duckdb()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        await using (var s = _store.LightweightSession())
        {
            foreach (var (name, start, fp) in new[] { ("op1", 1000L, "fpA"), ("op1", 1010L, "fpB"), ("op1", 1020L, "fpB"), ("op2", 1030L, "fpC"), ("op2", 1040L, (string?)null) })
            {
                s.Store(new IngestedSpan
                {
                    ProjectId = project, ServiceId = service, VersionId = Guid.NewGuid(), TraceId = "t", SpanId = Guid.NewGuid().ToString("N")[..16],
                    Name = name, StartUnixNano = start, EndUnixNano = start + 1, DurationNano = 1, StatusCode = fp is null ? 0 : 2,
                    Fingerprint = fp, InstanceId = "host-1", ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
                });
            }
            await s.SaveChangesAsync();
        }

        var top = await _reads.GetOperationIssuesAsync(new SpanQuery(project, new TimeWindow(1000, 2000), service));

        Assert.Equal([new OperationIssue("op1", "fpB", 2), new OperationIssue("op2", "fpC", 1)], top);
    }

    private async Task StoreSpans(Guid project, Guid service, Guid version, string trace,
        params (string name, long start, long duration, int status)[] spans)
    {
        // Admitted with their rollup, which the operation reads use (TOBS-172).
        var docs = new List<IngestedSpan>();
        await using var s = _store.LightweightSession();
        foreach (var (name, start, duration, status) in spans)
        {
            docs.Add(new IngestedSpan
            {
                ProjectId = project,
                ServiceId = service,
                VersionId = version,
                TraceId = trace,
                SpanId = Guid.NewGuid().ToString("N")[..16],
                Name = name,
                Kind = 2,
                StartUnixNano = start,
                EndUnixNano = start + duration,
                DurationNano = duration,
                StatusCode = status,
                InstanceId = "host-1",
                ReceiptId = Guid.NewGuid().ToString("N"),
                ReceivedAt = DuckDbPostgresFixture.ReceivedWith(start), // an honest clock (TOBS-156)
            });
        }
        s.Store(docs.ToArray());
        await s.SaveChangesAsync();
        await DuckDbPostgresFixture.WriteRollup(_store, docs);
    }

    private async Task StoreLog(Guid project, Guid service, Guid version, string trace, string body)
    {
        await using var s = _store.LightweightSession();
        s.Store(new IngestedLog
        {
            ProjectId = project,
            ServiceId = service,
            VersionId = version,
            TraceId = trace,
            TimeUnixNano = 1000,
            SeverityNumber = 9,
            SeverityText = "INFO",
            Body = body,
            InstanceId = "host-1",
            ReceiptId = Guid.NewGuid().ToString("N"),
            ReceivedAt = DateTimeOffset.UtcNow,
        });
        await s.SaveChangesAsync();
    }
}
