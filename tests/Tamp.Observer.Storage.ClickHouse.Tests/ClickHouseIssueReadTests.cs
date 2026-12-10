using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-35: the Issue reads that hang off the fingerprint column on the ClickHouse tier: the correlation walk
/// anchored on an Issue, a session or a trace (ADR 0014), the stack-trace panel's latest exception (TOBS-27),
/// and the per-Issue occurrence series with distinct-session counts. Semantics mirror the Postgres provider.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ClickHouseIssueReadTests(ClickHouseFixture fx)
{
    private readonly ClickHouseEventSink _sink = fx.Sink;
    private readonly ClickHouseObservabilityStore _reads = fx.Reads;

    [Fact]
    public async Task Latest_occurrence_picks_the_newer_of_span_and_log()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        await _sink.WriteAsync(new AdmittedBatch([], [], [],
        [
            Span(project, service, version, "trace-old", "op", 1000, 5, 2, "fp-1", Session("sess-a")),
            Span(project, service, version, "trace-mid", "op", 2000, 5, 2, "fp-1", Session("sess-b")),
            Span(project, service, version, "trace-other", "op", 9000, 5, 2, "fp-2"),
        ],
        [Log(project, service, version, "trace-log", "boom", 1500, 17, "fp-1", Session("sess-c"))], []));

        // The span at 2000 is newer than the log at 1500.
        var occ = await _reads.GetLatestOccurrenceAsync(project, "fp-1");
        Assert.NotNull(occ);
        Assert.Equal("span", occ.Source);
        Assert.Equal(2000, occ.AtUnixNano);
        Assert.Equal("trace-mid", occ.TraceId);
        Assert.Equal("sess-b", occ.SessionId);
        Assert.Equal(service, occ.ServiceId);
        Assert.Equal("fp-1", occ.Fingerprint);
        Assert.NotNull(occ.SpanId);

        // A newer log wins over the span.
        var log = Log(project, service, version, "trace-newlog", "again", 2500, 17, "fp-1");
        log.SpanId = "span-of-log";
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [], [log], []));
        occ = await _reads.GetLatestOccurrenceAsync(project, "fp-1");
        Assert.NotNull(occ);
        Assert.Equal("log", occ.Source);
        Assert.Equal(2500, occ.AtUnixNano);
        Assert.Equal("trace-newlog", occ.TraceId);
        Assert.Equal("span-of-log", occ.SpanId);
        Assert.Null(occ.SessionId); // no session attribute on this log

        // Unknown fingerprint, or the right fingerprint in another project: nothing.
        Assert.Null(await _reads.GetLatestOccurrenceAsync(project, "fp-missing"));
        Assert.Null(await _reads.GetLatestOccurrenceAsync(Guid.NewGuid(), "fp-1"));
    }

    [Fact]
    public async Task A_tie_between_span_and_log_resolves_to_the_span()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        await _sink.WriteAsync(new AdmittedBatch([], [], [],
            [Span(project, service, version, "trace-tie", "op", 4000, 5, 2, "fp-tie")],
            [Log(project, service, version, "trace-tie", "same instant", 4000, 17, "fp-tie")], []));

        var occ = await _reads.GetLatestOccurrenceAsync(project, "fp-tie");
        Assert.Equal("span", occ?.Source);
    }

    [Fact]
    public async Task Session_and_trace_anchors_only_match_error_occurrences()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        await _sink.WriteAsync(new AdmittedBatch([], [], [],
        [
            Span(project, service, version, "trace-s", "op", 1000, 5, 2, "fp-s", Session("sess-1")),
            // Newer but NOT an error occurrence (no fingerprint): must be skipped by both anchors.
            Span(project, service, version, "trace-s", "op", 5000, 5, 0, null, Session("sess-1")),
        ],
        [
            Log(project, service, version, "trace-s", "err", 3000, 17, "fp-s2", Session("sess-1")),
            Log(project, service, version, "trace-s", "info", 6000, 9, null, Session("sess-1")),
        ], []));

        var bySession = await _reads.GetLatestOccurrenceBySessionAsync(project, "sess-1");
        Assert.NotNull(bySession);
        Assert.Equal("log", bySession.Source);
        Assert.Equal(3000, bySession.AtUnixNano);
        Assert.Equal("fp-s2", bySession.Fingerprint);

        var byTrace = await _reads.GetLatestOccurrenceByTraceAsync(project, "trace-s");
        Assert.NotNull(byTrace);
        Assert.Equal(3000, byTrace.AtUnixNano);
        Assert.Equal("fp-s2", byTrace.Fingerprint);

        Assert.Null(await _reads.GetLatestOccurrenceBySessionAsync(project, "sess-none"));
        Assert.Null(await _reads.GetLatestOccurrenceByTraceAsync(project, "trace-none"));
    }

    [Fact]
    public async Task Latest_exception_names_a_log_exporter_exception_by_its_full_type()
    {
        // The OTel .NET log exporter stores exception.type as the short Type.Name; the read gives the full name the
        // stack trace states, the one the Issue was grouped by (TOBS-120).
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        const string stack = "App.Errors.BoomException: it broke\n   at App.Orders.Place()";
        var attrs = new Dictionary<string, string>
        {
            ["exception.type"] = "BoomException",
            ["exception.message"] = "it broke",
            ["exception.stacktrace"] = stack,
        };
        await _sink.WriteAsync(new AdmittedBatch([], [], [], [],
            [Log(project, service, version, "t", "boom", 2000, 17, "fp-exporter", attrs)], []));

        var detail = await _reads.GetLatestExceptionAsync(project, "fp-exporter");

        Assert.NotNull(detail);
        Assert.Equal("App.Errors.BoomException", detail.Type);
        Assert.Equal("it broke", detail.Message);
        Assert.Equal(stack, detail.Stacktrace);
    }

    [Fact]
    public async Task Latest_exception_reads_the_newest_occurrences_exception_attributes()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        var older = new Dictionary<string, string>
        {
            ["exception.type"] = "System.TimeoutException",
            ["exception.message"] = "old",
            ["exception.stacktrace"] = "at A.B()",
        };
        var newer = new Dictionary<string, string>
        {
            ["exception.type"] = "System.InvalidOperationException",
            ["exception.message"] = "new",
            ["exception.stacktrace"] = "at C.D()\n   at E.F()",
        };
        await _sink.WriteAsync(new AdmittedBatch([], [], [],
            [Span(project, service, version, "t", "op", 1000, 5, 2, "fp-e", older)],
            [Log(project, service, version, "t", "boom", 2000, 17, "fp-e", newer)], []));

        var detail = await _reads.GetLatestExceptionAsync(project, "fp-e");
        Assert.Equal(new ExceptionDetail("System.InvalidOperationException", "new", "at C.D()\n   at E.F()", service, version), detail);

        // An occurrence that carries no exception attributes yields a detail of nulls, not null.
        await _sink.WriteAsync(new AdmittedBatch([], [], [],
            [Span(project, service, version, "t2", "op", 3000, 5, 2, "fp-e")], [], []));
        Assert.Equal(new ExceptionDetail(null, null, null, service, version), await _reads.GetLatestExceptionAsync(project, "fp-e"));

        Assert.Null(await _reads.GetLatestExceptionAsync(project, "fp-unknown"));
    }

    [Fact]
    public async Task Latest_exception_reads_a_go_crash_dump_from_a_log_body_with_no_exception_attributes()
    {
        // TOBS-248: a Go program's crash collected from stderr is a log whose body is the runtime's dump; the detail's
        // type, message and stack are the dump's, as on the floor. A recorded attribute, or a span, is read as stored.
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        const string body = "fatal error: all goroutines are asleep - deadlock!\n\n" +
                            "goroutine 1 [chan receive]:\nmain.main()\n\t/src/cmd/importer/main.go:22 +0xdf\n";
        await _sink.WriteAsync(new AdmittedBatch([], [], [],
            [Span(project, service, version, "t2", "op", 3000, 5, 2, "fp-go-crash-span")],
            [
                Log(project, service, version, "t", body, 2000, 17, "fp-go-crash"),
                Log(project, service, version, "t", body, 2000, 17, "fp-go-crash-attr", new Dictionary<string, string> { ["exception.message"] = "m" }),
                Log(project, service, version, "t", body, 2000, 17, "fp-go-crash-span"),
            ], []));

        Assert.Equal(new ExceptionDetail("fatal error: deadlock", "all goroutines are asleep - deadlock!",
                "goroutine 1 [chan receive]:\nmain.main()\n\t/src/cmd/importer/main.go:22 +0xdf\n", service, version),
            await _reads.GetLatestExceptionAsync(project, "fp-go-crash"));
        Assert.Equal(new ExceptionDetail(null, "m", null, service, version), await _reads.GetLatestExceptionAsync(project, "fp-go-crash-attr"));
        Assert.Equal(new ExceptionDetail(null, null, null, service, version), await _reads.GetLatestExceptionAsync(project, "fp-go-crash-span"));
    }

    /// <summary>End to end through the evaluator's accumulator: the per-Issue series is served from the issue
    /// rollup (TOBS-25 stage 5) at its 60s granularity, and sessions follow the last-seen-in-window semantics.</summary>
    [Fact]
    public async Task Issue_series_buckets_occurrences_and_counts_distinct_sessions()
    {
        const long m = RollupAccumulator.DefaultBucketNanos; // one rollup bucket (60s)
        var t0 = ClickHouseRollupTests.RecentBucket() - 40 * m;
        var project = Guid.NewGuid();
        var svcA = Guid.NewGuid();
        var svcB = Guid.NewGuid();
        var version = Guid.NewGuid();
        await WriteWithRollup(
        [
            Span(project, svcA, version, "t", "op", t0 + 1, 5, 2, "fp-1", Session("sess-1")),
            Span(project, svcA, version, "t", "op", t0 + m + 2, 5, 2, "fp-1", Session("sess-2")),
            Span(project, svcB, version, "t", "op", t0 + 2 * m + 3, 5, 2, "fp-1", Session("sess-1")), // other service
            Span(project, svcA, version, "t", "op", t0 + 4, 5, 0), // not an occurrence
            Span(project, svcA, version, "t", "op", t0 + 9 * m, 5, 2, "fp-1", Session("sess-late")), // outside the window
        ],
        [
            Log(project, svcA, version, null, "e", t0 + 2 * m + 9, 17, "fp-2"),
            Log(project, svcA, version, null, "e", t0 + 3 * m + 1, 17, "fp-1", Session("sess-3")),
        ]);

        var window = new TimeWindow(t0, t0 + 4 * m);
        var series = await _reads.GetIssueSeriesAsync(project, window, buckets: 2);
        Assert.Equal(2, series.Count);

        var fp1 = series.Single(s => s.Fingerprint == "fp-1");
        Assert.Equal([2L, 2L], fp1.Buckets);   // minutes 0-1: two; minutes 2-3: two
        Assert.Equal(3, fp1.Sessions);          // sess-1 (deduped across services), sess-2, sess-3

        var fp2 = series.Single(s => s.Fingerprint == "fp-2");
        Assert.Equal([0L, 1L], fp2.Buckets);
        Assert.Equal(0, fp2.Sessions);

        // A session whose latest hit is after the window does not count in it (the Postgres floor's semantics).
        await WriteWithRollup([Span(project, svcA, version, "t", "op", t0 + 8 * m, 5, 2, "fp-1", Session("sess-2"))], []);
        var again = await _reads.GetIssueSeriesAsync(project, window, buckets: 1);
        var fp1Again = again.Single(s => s.Fingerprint == "fp-1");
        Assert.Equal([4L], fp1Again.Buckets);
        Assert.Equal(2, fp1Again.Sessions); // sess-2 moved out; sess-1 + sess-3 remain

        Assert.Empty(await _reads.GetIssueSeriesAsync(Guid.NewGuid(), window, buckets: 4));
    }

    /// <summary>TOBS-140: the Overview's "sessions hit an error" counts each session once across every Issue, with
    /// the per-Issue windowing (latest hit per Issue and service in the window).</summary>
    [Fact]
    public async Task Issue_session_count_is_distinct_across_issues()
    {
        const long m = RollupAccumulator.DefaultBucketNanos;
        var t0 = ClickHouseRollupTests.RecentBucket() - 40 * m;
        var project = Guid.NewGuid();
        var (svcA, svcB) = (Guid.NewGuid(), Guid.NewGuid());
        var version = Guid.NewGuid();
        await WriteWithRollup(
        [
            Span(project, svcA, version, "t", "op", t0 + 1, 5, 2, "fp-1", Session("sess-1")),
            Span(project, svcA, version, "t", "op", t0 + 2, 5, 2, "fp-2", Session("sess-1")), // same session, other issue
            Span(project, svcB, version, "t", "op", t0 + 3, 5, 2, "fp-1", Session("sess-1")), // other service
            Span(project, svcA, version, "t", "op", t0 + 4, 5, 2, "fp-2", Session("sess-2")),
            Span(project, svcA, version, "t", "op", t0 + 9 * m, 5, 2, "fp-1", Session("sess-late")), // outside the window
        ],
        [Log(project, svcA, version, null, "e", t0 + m, 17, "fp-3", Session("sess-3"))]);

        var window = new TimeWindow(t0, t0 + 4 * m);
        Assert.Equal(4, (await _reads.GetIssueSeriesAsync(project, window, buckets: 1)).Sum(i => i.Sessions));
        Assert.Equal(3, await _reads.GetIssueSessionCountAsync(project, window));

        // sess-2's only pair moves out of the window; sess-1 still counts once.
        await WriteWithRollup([Span(project, svcA, version, "t", "op", t0 + 8 * m, 5, 2, "fp-2", Session("sess-2"))], []);
        Assert.Equal(2, await _reads.GetIssueSessionCountAsync(project, window));
        Assert.Equal(0, await _reads.GetIssueSessionCountAsync(Guid.NewGuid(), window));
    }

    // Admit like the evaluator does: the telemetry plus the rollup deltas its accumulator folds from it.
    private Task WriteWithRollup(IReadOnlyList<IngestedSpan> spans, IReadOnlyList<IngestedLog> logs)
    {
        var accum = new RollupAccumulator();
        foreach (var s in spans)
            accum.AddSpan(s.ProjectId, s.ServiceId, s.Name, s.StartUnixNano, s.DurationNano, s.StatusCode == 2,
                s.Fingerprint, s.Attributes.GetValueOrDefault("tamp.session.id"), s.StartUnixNano);
        foreach (var l in logs)
            accum.AddLog(l.ProjectId, l.ServiceId, l.TimeUnixNano, l.SeverityNumber >= 17,
                l.Fingerprint, l.Attributes.GetValueOrDefault("tamp.session.id"), l.TimeUnixNano);
        return _sink.WriteAsync(new AdmittedBatch([], [], [], spans, logs, [], accum.Build()));
    }
}
