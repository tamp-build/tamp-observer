using ClickHouse.Client.ADO;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// Proves the ClickHouse top tier (ADR 0005) behind the same capability interface (ADR 0006): a batch
/// written via the ClickHouse sink is read back through the same IObservabilityStore intents, with the
/// analytical reductions pushed down natively (nearest-rank percentiles, GROUP BY). Mirrors the Postgres store's
/// read-interface coverage. Runs against a real ClickHouse via Testcontainers.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ClickHouseTierTests(ClickHouseFixture fx)
{
    private readonly ClickHouseEventSink _sink = fx.Sink;
    private readonly ClickHouseObservabilityStore _reads = fx.Reads;

    [Fact]
    public async Task Write_then_read_percentiles_top_ops_and_trace()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        // Times an honest agent would send, just before receipt, so the rollup charts them at their own time (TOBS-156).
        // A millisecond into a minute, so the window below starts inside it.
        var t = RollupGrid.Floor(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L) - 2 * RollupGrid.BucketNanos + 1_000_000;

        var spans = new[]
        {
            Span(project, service, version, "trace-1", "op1", start: t + 1000, duration: 10, status: 0),
            Span(project, service, version, "trace-1", "op1", t + 1100, 20, 0),
            Span(project, service, version, "trace-2", "op1", t + 1200, 30, 0),
            Span(project, service, version, "trace-2", "op2", t + 1300, 40, 2),   // error
            Span(project, service, version, "trace-2", "op2", t + 1400, 50, 0),
            Span(project, Guid.NewGuid(), version, "trace-3", "other", t + 1500, 999, 0), // other service
        };
        var logs = new[] { Log(project, service, version, "trace-1", "boom") };

        // Admitted as the evaluator admits them, with their rollup: top operations are read from it (TOBS-172).
        var rollup = new RollupAccumulator();
        foreach (var span in spans) rollup.AddStoredSpan(span);
        await _sink.WriteAsync(new AdmittedBatch([], [], [], spans, logs, [], rollup.Build()));

        var query = new SpanQuery(project, new TimeWindow(t + 1000, t + 2000), ServiceId: service);

        // Percentiles pushed down natively. Assert count + monotonic + bounds (not CH's exact algorithm).
        var p = await _reads.GetLatencyPercentilesAsync(query);
        Assert.Equal(5, p.Count); // only `service`, in-window
        Assert.InRange(p.P50, 10, 50);
        Assert.True(p.P50 <= p.P95 && p.P95 <= p.P99);
        Assert.InRange(p.P99, 40, 50);

        // Top operations from the operation rollup (TOBS-172), which resolves time only to the minute: the window has to
        // hold the start of the minute these spans sit in.
        Assert.Empty(await _reads.GetTopOperationsAsync(query));
        var minute = RollupGrid.Floor(t);
        var top = await _reads.GetTopOperationsAsync(query with { Window = new TimeWindow(minute, minute + RollupGrid.BucketNanos) });
        Assert.Equal(2, top.Count);
        Assert.Equal(new OperationStat("op1", 3, 0), top[0]);
        Assert.Equal(new OperationStat("op2", 2, 1), top[1]);

        // Correlation walk.
        var view = await _reads.GetTraceAsync(project, "trace-1");
        Assert.Equal(2, view.Spans.Count);
        Assert.Single(view.Logs);
        Assert.Equal("boom", view.Logs[0].Body);
    }

    [Fact]
    public async Task Window_and_service_filters_apply()
    {
        var project = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var v = Guid.NewGuid();
        await _sink.WriteAsync(new AdmittedBatch([], [], [],
        [
            Span(project, a, v, "t", "op", 100, 10, 0),
            Span(project, a, v, "t", "op", 200, 20, 0),
            Span(project, b, v, "t", "op", 300, 30, 0),
            Span(project, a, v, "t", "op", 5000, 40, 0), // outside the window
            Span(Guid.NewGuid(), a, v, "t", "op", 150, 99, 0), // another project
        ], [], []));

        var window = new TimeWindow(0, 1000);
        Assert.Equal(3, (await _reads.GetLatencyPercentilesAsync(new SpanQuery(project, window))).Count);
        Assert.Equal(2, (await _reads.GetLatencyPercentilesAsync(new SpanQuery(project, window, a))).Count);

        // An empty scope reports zeros rather than throwing.
        var none = await _reads.GetLatencyPercentilesAsync(new SpanQuery(Guid.NewGuid(), window));
        Assert.Equal(new LatencyPercentiles(0, 0, 0, 0), none);
        Assert.Empty(await _reads.GetTopOperationsAsync(new SpanQuery(Guid.NewGuid(), window)));
    }

    [Fact]
    public async Task Trace_view_round_trips_attributes_and_the_fingerprint()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        var span = Span(project, service, version, "trace-x", "GET /a", 1000, 10, 2, fingerprint: "fp-x",
            attrs: Session("sess-1", ("http.route", "/a")));
        span.ParentSpanId = "parent-1";
        span.StatusMessage = "boom";
        var log = Log(project, service, version, "trace-x", "failed", 1005, severity: 17, fingerprint: "fp-x",
            attrs: Session("sess-1"));
        log.SpanId = span.SpanId;
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [span], [log], []));

        var view = await _reads.GetTraceAsync(project, "trace-x");

        var s = Assert.Single(view.Spans);
        Assert.Equal("fp-x", s.Fingerprint);
        Assert.Equal("/a", s.Attributes["http.route"]);
        Assert.Equal("sess-1", s.Attributes["tamp.session.id"]);
        Assert.Equal("parent-1", s.ParentSpanId);
        Assert.Equal("boom", s.StatusMessage);
        Assert.Equal(2, s.StatusCode);
        Assert.Equal(span.EnvironmentId, s.EnvironmentId);
        var l = Assert.Single(view.Logs);
        Assert.Equal("fp-x", l.Fingerprint);
        Assert.Equal(span.SpanId, l.SpanId);
        Assert.Equal("sess-1", l.Attributes["tamp.session.id"]);

        // A trace in another project is invisible.
        var other = await _reads.GetTraceAsync(Guid.NewGuid(), "trace-x");
        Assert.Empty(other.Spans);
        Assert.Empty(other.Logs);
    }

    [Fact]
    public async Task Non_error_rows_carry_a_null_fingerprint()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        await _sink.WriteAsync(new AdmittedBatch([], [], [],
            [Span(project, service, version, "trace-n", "op", 1000, 10, 0)],
            [Log(project, service, version, "trace-n", "fine", 1001)], []));

        var view = await _reads.GetTraceAsync(project, "trace-n");
        Assert.Null(Assert.Single(view.Spans).Fingerprint);
        Assert.Null(Assert.Single(view.Logs).Fingerprint);
    }

    [Fact]
    public async Task Empty_batch_is_a_no_op()
    {
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [], []));
        Assert.Empty(await _reads.GetLogsAsync(new LogQuery(Guid.NewGuid(), new TimeWindow(0, long.MaxValue))));
    }

    [Fact]
    public async Task Log_query_filters_narrow_the_result_set()
    {
        var project = Guid.NewGuid();
        var svcA = Guid.NewGuid();
        var svcB = Guid.NewGuid();
        var verA = Guid.NewGuid();
        var env = Guid.NewGuid();
        IngestedLog Rich(Guid svc, long time, int sev, string category, string body, string session, string? trace = null) =>
            Log(project, svc, verA, trace, body, time, sev,
                attrs: Session(session, ("log.category", category)), env: svc == svcA ? env : null);

        await _sink.WriteAsync(new AdmittedBatch([], [], [], [],
        [
            Rich(svcA, 1000, 17, "db.query", "Timeout connecting to primary", "sess-1", "trace-1"),
            Rich(svcA, 2000, 9, "db.query", "slow query WARN", "sess-1"),       // below min severity
            Rich(svcB, 3000, 17, "app.auth", "login TIMEOUT for user", "sess-2"),
            Rich(svcA, 4000, 17, "db.query", "another timeout here", "sess-1"),
            Rich(svcA, 9000, 17, "db.query", "outside window", "sess-1"),        // outside window
        ], []));

        var window = new TimeWindow(0, 5000);

        var byCategory = await _reads.GetLogsAsync(new LogQuery(project, window, Category: "db.query"));
        Assert.All(byCategory, l => Assert.Equal("db.query", l.Attributes["log.category"]));
        Assert.Equal(3, byCategory.Count);

        var bySearch = await _reads.GetLogsAsync(new LogQuery(project, window, Search: "timeout"));
        Assert.Equal(3, bySearch.Count); // case-insensitive

        var errorsOnly = await _reads.GetLogsAsync(new LogQuery(project, window, MinSeverityNumber: 17, Category: "db.query"));
        Assert.Equal(2, errorsOnly.Count);

        var bySession = await _reads.GetLogsAsync(new LogQuery(project, window, SessionId: "sess-2"));
        Assert.Equal(svcB, Assert.Single(bySession).ServiceId);

        var byService = await _reads.GetLogsAsync(new LogQuery(project, window, ServiceId: svcB));
        Assert.Single(byService);

        var byEnv = await _reads.GetLogsAsync(new LogQuery(project, window, EnvironmentId: env));
        Assert.Equal(3, byEnv.Count);
        Assert.Equal(3, (await _reads.GetLogsAsync(new LogQuery(project, window, VersionId: verA, ServiceId: svcA))).Count);
        Assert.Empty(await _reads.GetLogsAsync(new LogQuery(project, window, VersionId: Guid.NewGuid())));

        var byTrace = await _reads.GetLogsAsync(new LogQuery(project, window, TraceId: "trace-1"));
        Assert.Equal(1000, Assert.Single(byTrace).TimeUnixNano);

        var older = await _reads.GetLogsAsync(new LogQuery(project, window, Before: new LogKey(4000, Guid.Empty)));
        Assert.Equal(3, older.Count);
        Assert.Equal(3000, older[0].TimeUnixNano); // newest-first among the older rows
    }

    [Fact]
    public async Task Log_tail_returns_rows_received_after_the_cursor_oldest_received_first()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        IngestedLog Received(IngestedLog log, DateTimeOffset when)
        {
            log.ReceivedAt = when;
            return log;
        }
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [],
        [
            Received(Log(project, service, version, null, "first", 3000), at),
            Received(Log(project, service, version, null, "second", 1000), at.AddSeconds(1)),
            Received(Log(project, service, version, null, "third", 2000), at.AddSeconds(2)),
        ], []));

        // Received order, not event time: the second row arrived after the first though its time is older.
        var tail = await _reads.TailLogsAsync(new LogTailQuery(project, LogReceipt.StartingAt(at.AddSeconds(1))));
        Assert.Equal(["second", "third"], tail.Logs.Select(l => l.Body));

        var caughtUp = await _reads.TailLogsAsync(new LogTailQuery(project, tail.Last!.Value));
        Assert.Empty(caughtUp.Logs);
    }

    /// <summary>
    /// GetLogsAsync's LIMIT is a bound {limit:UInt32} parameter (tamp-observer#17, csharpsquid:S2077). A bound
    /// LIMIT is not something to assume ClickHouse accepts, so this exercises it against the real server: a
    /// limit smaller than the match count must truncate, and the ordering flag must still decide which end of
    /// the window survives.
    /// </summary>
    [Fact]
    public async Task Logs_respect_the_bound_limit_and_the_ordering_flag()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();

        var logs = Enumerable.Range(0, 5)
            .Select(i => Log(project, service, version, $"trace-{i}", $"line-{i}", timeUnixNano: 1000 + i))
            .ToArray();
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], logs, []));

        var window = new TimeWindow(900, 2000);

        var all = await _reads.GetLogsAsync(new LogQuery(project, window, ServiceId: service));
        Assert.Equal(5, all.Count);

        var capped = await _reads.GetLogsAsync(new LogQuery(project, window, ServiceId: service, Limit: 2));
        Assert.Equal(2, capped.Count);
        Assert.Equal("line-4", capped[0].Body);

        var ascending = await _reads.GetLogsAsync(
            new LogQuery(project, window, ServiceId: service, Limit: 2, Ascending: true));
        Assert.Equal(2, ascending.Count);
        Assert.Equal("line-0", ascending[0].Body);
    }

    /// <summary>
    /// TOBS-35: a ClickHouse created before the fingerprint column existed is upgraded in place by EnsureAsync
    /// (idempotent ADD COLUMN / ADD INDEX), keeping its existing rows readable, and new rows carry the column.
    /// </summary>
    [Fact]
    public async Task Ensure_upgrades_a_pre_fingerprint_table_in_place()
    {
        var conn = await CreateDatabaseAsync($"legacy_{Guid.NewGuid():N}");
        await ExecAsync(conn, $@"
CREATE TABLE {ClickHouseSchema.SpansTable} (
    project_id UUID, service_id UUID, environment_id Nullable(UUID), version_id UUID, trace_id String,
    span_id String, parent_span_id Nullable(String), name String, kind Int32, start_unix_nano Int64,
    end_unix_nano Int64, duration_nano Int64, status_code Int32, status_message Nullable(String),
    instance_id String, attributes String, receipt_id String, received_at DateTime64(9, 'UTC')
) ENGINE = MergeTree ORDER BY (project_id, service_id, start_unix_nano)");
        var project = Guid.NewGuid();
        await ExecAsync(conn, $@"
INSERT INTO {ClickHouseSchema.SpansTable} VALUES
('{project}', '{Guid.NewGuid()}', NULL, '{Guid.NewGuid()}', 'legacy-trace', 's1', NULL, 'op', 2, 10, 20, 10, 0,
 NULL, 'host', '{{}}', 'r1', now64(9))");

        await ClickHouseSchema.EnsureAsync(conn);
        await ClickHouseSchema.EnsureAsync(conn); // idempotent

        var reads = new ClickHouseObservabilityStore(conn, NoSystemOfRecord.Instance);
        var legacy = Assert.Single((await reads.GetTraceAsync(project, "legacy-trace")).Spans);
        Assert.Null(legacy.Fingerprint);

        await new ClickHouseEventSink(conn).WriteAsync(new AdmittedBatch([], [], [],
            [Span(project, Guid.NewGuid(), Guid.NewGuid(), "new-trace", "op", 30, 5, 2, fingerprint: "fp-new")], [], []));
        Assert.Equal("fp-new", Assert.Single((await reads.GetTraceAsync(project, "new-trace")).Spans).Fingerprint);
        Assert.NotNull(await reads.GetLatestOccurrenceAsync(project, "fp-new"));
    }

    private async Task<string> CreateDatabaseAsync(string name)
    {
        await ExecAsync(fx.ConnectionString, $"CREATE DATABASE {name}");
        var builder = new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Database = name };
        return builder.ConnectionString;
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
