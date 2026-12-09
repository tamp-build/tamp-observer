using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// Proves the capability-based read interface (ADR 0006): latency percentiles, top operations, and the
/// trace correlation walk, translated by the Postgres/Marten provider. Each test scopes to a unique
/// ProjectId for isolation.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReadInterfaceTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private IDocumentStore _store = null!;
    private MartenObservabilityStore _reads = null!;

    public async Task InitializeAsync()
    {
        // Every test scopes to its own ProjectId, so the class shares the server's database.
        var conn = pg.ConnectionString;
        await RollupSchema.EnsureAsync(conn);
        _store = ObserverStore.For(conn);
        _reads = new MartenObservabilityStore(_store, conn);
    }

    public Task DisposeAsync()
    {
        _store.Dispose();
        return Task.CompletedTask;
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
    public async Task Latest_exception_names_a_log_exporter_exception_by_its_full_type()
    {
        // The OTel .NET log exporter stores exception.type as the short Type.Name; the read gives the full name the
        // stack trace states, the one the Issue was grouped by (TOBS-120). The stored attribute is left as it was.
        var project = Guid.NewGuid();
        const string stack = "App.Errors.BoomException: it broke\n   at App.Orders.Place()";
        await using (var s = _store.LightweightSession())
        {
            s.Store(new IngestedLog
            {
                ProjectId = project,
                ServiceId = Guid.NewGuid(),
                VersionId = Guid.NewGuid(),
                TimeUnixNano = 1000,
                SeverityNumber = 17,
                SeverityText = "ERROR",
                Body = "boom",
                Fingerprint = "fp-exporter",
                Attributes = new()
                {
                    ["exception.type"] = "BoomException",
                    ["exception.message"] = "it broke",
                    ["exception.stacktrace"] = stack,
                },
                InstanceId = "host-1",
                ReceiptId = Guid.NewGuid().ToString("N"),
                ReceivedAt = DateTimeOffset.UtcNow,
            });
            await s.SaveChangesAsync();
        }

        var ex = await _reads.GetLatestExceptionAsync(project, "fp-exporter");

        Assert.NotNull(ex);
        Assert.Equal("App.Errors.BoomException", ex!.Type);
        Assert.Equal(stack, ex.Stacktrace);
        await using var q = _store.QuerySession();
        var stored = await q.Query<IngestedLog>().SingleAsync(l => l.ProjectId == project);
        Assert.Equal("BoomException", stored.Attributes["exception.type"]);
    }

    [Fact]
    public async Task Latency_percentiles_over_the_window()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        await StoreSpans(project, service, trace: "t",
            (name: "op", start: 1000, duration: 10, status: 0),
            ("op", 1100, 20, 0),
            ("op", 1200, 30, 0),
            ("op", 1300, 40, 2),
            ("op", 1400, 50, 2),
            ("op", 9000, 60, 2)); // outside the window

        var p = await _reads.GetLatencyPercentilesAsync(new SpanQuery(project, new TimeWindow(1000, 2000)));

        Assert.Equal(5, p.Count);
        Assert.Equal(30, p.P50);
        Assert.Equal(50, p.P95);
        Assert.Equal(50, p.P99);
        // The failures among the same spans the count covers (TOBS-140).
        Assert.Equal(2, p.ErrorCount);
    }

    [Fact]
    public async Task Window_and_service_filters_apply()
    {
        var project = Guid.NewGuid();
        var svcA = Guid.NewGuid();
        var svcB = Guid.NewGuid();
        await StoreSpans(project, svcA, "t", ("a", 1000, 10, 0), ("a", 1500, 20, 0));
        await StoreSpans(project, svcB, "t", ("b", 1200, 99, 0));
        await StoreSpans(project, svcA, "t", ("a", 5000, 77, 0)); // outside window

        var p = await _reads.GetLatencyPercentilesAsync(
            new SpanQuery(project, new TimeWindow(1000, 2000), ServiceId: svcA));

        Assert.Equal(2, p.Count); // only svcA, only in-window
    }

    // NOTE: GetTopOperationsAsync is now served from the operation rollup (TOBS-25), not a raw span scan, so it
    // is exercised against seeded rollup rows in RollupIntegrationTests.Operation_and_issue_and_session_rollups_read_back.
    // A raw-span-seeded test here would assert behavior the method no longer has.

    [Fact]
    public async Task Trace_view_returns_spans_and_logs_for_the_trace()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        await StoreSpans(project, service, "trace-1", ("root", 1000, 10, 0), ("child", 1005, 5, 0));
        await StoreSpans(project, service, "trace-2", ("other", 1000, 10, 0));
        await StoreLog(project, service, "trace-1", "boom");

        var view = await _reads.GetTraceAsync(project, "trace-1");

        Assert.Equal(2, view.Spans.Count);
        Assert.Single(view.Logs);
        Assert.Equal("boom", view.Logs[0].Body);
    }

    [Fact]
    public async Task Log_query_filters_narrow_the_result_set()
    {
        var project = Guid.NewGuid();
        var svcA = Guid.NewGuid();
        var svcB = Guid.NewGuid();
        // (time, severity, category, body, session, service)
        await StoreRichLog(project, svcA, 1000, 17, "db.query", "Timeout connecting to primary", "sess-1");
        await StoreRichLog(project, svcA, 2000, 9, "db.query", "slow query WARN", "sess-1");       // below min severity
        await StoreRichLog(project, svcB, 3000, 17, "app.auth", "login TIMEOUT for user", "sess-2");
        await StoreRichLog(project, svcA, 4000, 17, "db.query", "another timeout here", "sess-1");
        await StoreRichLog(project, svcA, 9000, 17, "db.query", "outside window", "sess-1");        // outside window

        var window = new TimeWindow(0, 5000);

        // Category filter.
        var byCategory = await _reads.GetLogsAsync(new LogQuery(project, window, Category: "db.query"));
        Assert.All(byCategory, l => Assert.Equal("db.query", l.Attributes["log.category"]));
        Assert.Equal(3, byCategory.Count); // the three in-window db.query rows (incl. the WARN)

        // Case-insensitive body search.
        var bySearch = await _reads.GetLogsAsync(new LogQuery(project, window, Search: "timeout"));
        Assert.Equal(3, bySearch.Count); // "Timeout", "TIMEOUT", "timeout" all match

        // Min severity + category together.
        var errorsOnly = await _reads.GetLogsAsync(
            new LogQuery(project, window, MinSeverityNumber: 17, Category: "db.query"));
        Assert.Equal(2, errorsOnly.Count); // drops the severity-9 WARN row

        // Session correlation key.
        var bySession = await _reads.GetLogsAsync(new LogQuery(project, window, SessionId: "sess-2"));
        Assert.Single(bySession);
        Assert.Equal(svcB, bySession[0].ServiceId);

        // Keyset "load older" paging: only rows strictly older than the cursor, newest first. An old time-only cursor
        // (the empty id) excludes its whole nanosecond.
        var older = await _reads.GetLogsAsync(new LogQuery(project, window, Before: new LogKey(4000, Guid.Empty)));
        Assert.Equal(3, older.Count);
        Assert.True(older[0].TimeUnixNano < 4000);
        Assert.Equal(3000, older[0].TimeUnixNano); // newest-first among those older than 4000
    }

    [Fact]
    public async Task Log_tail_returns_rows_received_after_the_cursor_oldest_received_first()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        await StoreRichLog(project, service, 3000, 17, "db.query", "first", "s", at);
        await StoreRichLog(project, service, 1000, 17, "db.query", "second", "s", at.AddSeconds(1));
        await StoreRichLog(project, service, 2000, 17, "db.query", "third", "s", at.AddSeconds(2));

        // Received order, not event time: the second row arrived after the first though its time is older.
        var tail = await _reads.TailLogsAsync(new LogTailQuery(project, LogReceipt.StartingAt(at.AddSeconds(1))));
        Assert.Equal(["second", "third"], tail.Logs.Select(l => l.Body));

        // Resuming at the last row served returns nothing until more arrives.
        var caughtUp = await _reads.TailLogsAsync(new LogTailQuery(project, tail.Last!.Value));
        Assert.Empty(caughtUp.Logs);
        Assert.Null(caughtUp.Last);
    }

    [Fact]
    public async Task Session_occurrences_are_listed_oldest_first_across_signals()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        const string session = "sess-occ";
        await StoreSessionError(project, service, session, isSpan: true, at: 3000, fingerprint: "fp-b", trace: "t-3");
        await StoreSessionError(project, service, session, isSpan: false, at: 2000, fingerprint: "fp-a", trace: null);
        await StoreSessionError(project, service, session, isSpan: true, at: 1000, fingerprint: "fp-a", trace: "t-1");
        await StoreSessionError(project, service, session, isSpan: true, at: 1500, fingerprint: null, trace: "t-ok"); // not an error
        await StoreSessionError(project, service, "other", isSpan: true, at: 1200, fingerprint: "fp-a", trace: "t-x");

        var all = await _reads.GetOccurrencesBySessionAsync(project, session);
        Assert.Equal([1000L, 2000L, 3000L], all.Select(o => o.AtUnixNano));
        Assert.Equal(["span", "log", "span"], all.Select(o => o.Source));
        Assert.Equal("t-1", all[0].TraceId);
        Assert.Equal("fp-b", all[2].Fingerprint);
        Assert.All(all, o => Assert.Equal(session, o.SessionId));

        var bounded = await _reads.GetOccurrencesBySessionAsync(project, session, limit: 2);
        Assert.Equal([1000L, 2000L], bounded.Select(o => o.AtUnixNano));
    }

    [Fact]
    public async Task Session_issue_counts_come_from_the_rollup_session_set()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        // Seed the dedup set the way the evaluator's sink does (Marten-queued upserts).
        await using (var s = _store.LightweightSession())
        {
            foreach (var (fp, sid) in new[] { ("fp-a", "s1"), ("fp-b", "s1"), ("fp-a", "s2"), ("fp-a", "s3") })
                s.QueueSqlCommand(RollupSchema.UpsertSessionSql, project, service, fp, sid, 1000L);
            await s.SaveChangesAsync();
        }

        var counts = await _reads.GetSessionIssueCountsAsync(project, ["s1", "s2", "s-none"]);

        Assert.NotNull(counts);
        Assert.Equal(2, counts!["s1"]);
        Assert.Equal(1, counts["s2"]);
        Assert.False(counts.ContainsKey("s-none"));
        Assert.False(counts.ContainsKey("s3")); // not asked for
        Assert.Empty((await _reads.GetSessionIssueCountsAsync(project, []))!);
    }

    private async Task StoreSessionError(
        Guid project, Guid service, string session, bool isSpan, long at, string? fingerprint, string? trace)
    {
        var attrs = new Dictionary<string, string> { ["tamp.session.id"] = session };
        await using var s = _store.LightweightSession();
        if (isSpan)
            s.Store(new IngestedSpan
            {
                ProjectId = project, ServiceId = service, VersionId = Guid.NewGuid(), TraceId = trace ?? "t",
                SpanId = Guid.NewGuid().ToString("N")[..16], Name = "op", StartUnixNano = at, EndUnixNano = at + 1,
                DurationNano = 1, StatusCode = fingerprint is null ? 0 : 2, Fingerprint = fingerprint, Attributes = attrs,
                ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
            });
        else
            s.Store(new IngestedLog
            {
                ProjectId = project, ServiceId = service, VersionId = Guid.NewGuid(), TraceId = trace, TimeUnixNano = at,
                SeverityNumber = 17, SeverityText = "ERROR", Body = "boom", Fingerprint = fingerprint, Attributes = attrs,
                ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
            });
        await s.SaveChangesAsync();
    }

    private async Task StoreRichLog(
        Guid project, Guid service, long time, int severity, string category, string body, string session,
        DateTimeOffset? receivedAt = null)
    {
        await using var s = _store.LightweightSession();
        s.Store(new IngestedLog
        {
            ProjectId = project,
            ServiceId = service,
            VersionId = Guid.NewGuid(),
            TimeUnixNano = time,
            SeverityNumber = severity,
            SeverityText = severity >= 17 ? "ERROR" : "WARN",
            Body = body,
            Attributes = new Dictionary<string, string>
            {
                ["log.category"] = category,
                ["tamp.session.id"] = session,
            },
            ReceiptId = Guid.NewGuid().ToString("N"),
            ReceivedAt = receivedAt ?? DateTimeOffset.UtcNow,
        });
        await s.SaveChangesAsync();
    }

    private async Task StoreSpans(Guid project, Guid service, string trace,
        params (string name, long start, long duration, int status)[] spans)
    {
        await using var s = _store.LightweightSession();
        foreach (var (name, start, duration, status) in spans)
        {
            s.Store(new IngestedSpan
            {
                ProjectId = project,
                ServiceId = service,
                VersionId = Guid.NewGuid(),
                TraceId = trace,
                SpanId = Guid.NewGuid().ToString("N")[..16],
                Name = name,
                StartUnixNano = start,
                EndUnixNano = start + duration,
                DurationNano = duration,
                StatusCode = status,
                ReceiptId = Guid.NewGuid().ToString("N"),
                ReceivedAt = DateTimeOffset.UtcNow,
            });
        }
        await s.SaveChangesAsync();
    }

    private async Task StoreLog(Guid project, Guid service, string trace, string body)
    {
        await using var s = _store.LightweightSession();
        s.Store(new IngestedLog
        {
            ProjectId = project,
            ServiceId = service,
            VersionId = Guid.NewGuid(),
            TraceId = trace,
            TimeUnixNano = 1000,
            SeverityText = "ERROR",
            Body = body,
            ReceiptId = Guid.NewGuid().ToString("N"),
            ReceivedAt = DateTimeOffset.UtcNow,
        });
        await s.SaveChangesAsync();
    }
}
