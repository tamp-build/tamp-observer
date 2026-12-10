using Tamp.Observer.Storage.Abstractions;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// The Issue-side reads of the DuckDB tier: latest occurrence by fingerprint / session / trace (the correlation
/// walk anchors), the latest exception detail, and the per-fingerprint occurrence series. Each "latest" read
/// races a span against a log, so every winner combination is seeded: span newer, log newer, one side only,
/// and neither.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DuckDbIssueReadTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private DuckDbObservabilityStore Reads => db.Reads;

    private static Dictionary<string, string> Session(string id) => new() { ["tamp.session.id"] = id };

    private static Dictionary<string, string> ExceptionAttrs(string type, string message, string stack) => new()
    {
        ["exception.type"] = type,
        ["exception.message"] = message,
        ["exception.stacktrace"] = stack,
    };

    [Fact]
    public async Task Latest_occurrence_by_fingerprint_picks_the_newer_of_span_and_log()
    {
        var project = Guid.NewGuid();
        var (svc, logSvc) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            Span(project, svc, "op", 500, 1, trace: "tr-a", fingerprint: "fp-span-newer", attrs: Session("sess-a"), spanId: "spanaaaa"),
            Log(project, logSvc, 400, "older log", fingerprint: "fp-span-newer"),
            Span(project, svc, "op", 100, 1, fingerprint: "fp-log-newer"),
            Log(project, logSvc, 900, "newer log", trace: "tr-b", fingerprint: "fp-log-newer"),
            Span(project, svc, "op", 300, 1, fingerprint: "fp-span-only"),
            Log(project, logSvc, 200, "log only", fingerprint: "fp-log-only"),
            Span(Guid.NewGuid(), svc, "op", 9999, 1, fingerprint: "fp-span-newer")); // other project

        var spanWins = await Reads.GetLatestOccurrenceAsync(project, "fp-span-newer");
        Assert.Equal(new IssueOccurrence("span", 500, "tr-a", "spanaaaa", "sess-a", svc, "fp-span-newer"), spanWins);

        var logWins = await Reads.GetLatestOccurrenceAsync(project, "fp-log-newer");
        Assert.Equal(new IssueOccurrence("log", 900, "tr-b", null, null, logSvc, "fp-log-newer"), logWins);

        Assert.Equal(("span", 300L), Pick(await Reads.GetLatestOccurrenceAsync(project, "fp-span-only")));
        Assert.Equal(("log", 200L), Pick(await Reads.GetLatestOccurrenceAsync(project, "fp-log-only")));
        Assert.Null(await Reads.GetLatestOccurrenceAsync(project, "fp-unknown"));
    }

    [Fact]
    public async Task Latest_occurrence_by_session_ignores_rows_without_a_fingerprint()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await db.Save(
            Span(project, svc, "op", 100, 1, fingerprint: "fp-1", attrs: Session("sess-mixed")),
            Log(project, svc, 300, "error", fingerprint: "fp-2", attrs: Session("sess-mixed")),
            Log(project, svc, 900, "plain info, no fingerprint", attrs: Session("sess-mixed")),
            Span(project, svc, "op", 700, 1, fingerprint: "fp-3", attrs: Session("sess-span")),
            Log(project, svc, 200, "error", fingerprint: "fp-3", attrs: Session("sess-span")),
            Log(project, svc, 50, "error", fingerprint: "fp-4", attrs: Session("sess-log")),
            Span(project, svc, "op", 60, 1, fingerprint: "fp-5", attrs: Session("sess-span-only")),
            Span(project, svc, "op", 800, 1, attrs: Session("sess-clean")));

        var mixed = await Reads.GetLatestOccurrenceBySessionAsync(project, "sess-mixed");
        Assert.Equal(("log", 300L), Pick(mixed));
        Assert.Equal("fp-2", mixed!.Fingerprint);
        Assert.Equal("sess-mixed", mixed.SessionId);

        Assert.Equal(("span", 700L), Pick(await Reads.GetLatestOccurrenceBySessionAsync(project, "sess-span")));
        Assert.Equal(("log", 50L), Pick(await Reads.GetLatestOccurrenceBySessionAsync(project, "sess-log")));
        Assert.Equal(("span", 60L), Pick(await Reads.GetLatestOccurrenceBySessionAsync(project, "sess-span-only")));
        Assert.Null(await Reads.GetLatestOccurrenceBySessionAsync(project, "sess-clean"));
        Assert.Null(await Reads.GetLatestOccurrenceBySessionAsync(project, "sess-unknown"));
    }

    [Fact]
    public async Task Latest_occurrence_by_trace_ignores_rows_without_a_fingerprint()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await db.Save(
            Span(project, svc, "op", 700, 1, trace: "tr-1", fingerprint: "fp-span", spanId: "spanwin1"),
            Log(project, svc, 600, "error", trace: "tr-1", fingerprint: "fp-log"),
            Span(project, svc, "op", 900, 1, trace: "tr-1"),
            Log(project, svc, 400, "error", trace: "tr-2", fingerprint: "fp-log"),
            Span(project, svc, "op", 100, 1, trace: "tr-2", fingerprint: "fp-span"),
            Log(project, svc, 50, "info", trace: "tr-3"),
            Span(project, svc, "op", 20, 1, trace: "tr-4", fingerprint: "fp-span"),
            Log(project, svc, 30, "error", trace: "tr-5", fingerprint: "fp-log"));

        var t1 = await Reads.GetLatestOccurrenceByTraceAsync(project, "tr-1");
        Assert.Equal(("span", 700L), Pick(t1));
        Assert.Equal("spanwin1", t1!.SpanId);
        Assert.Equal("fp-span", t1.Fingerprint);

        var t2 = await Reads.GetLatestOccurrenceByTraceAsync(project, "tr-2");
        Assert.Equal(("log", 400L), Pick(t2));
        Assert.Equal("fp-log", t2!.Fingerprint);

        Assert.Equal(("span", 20L), Pick(await Reads.GetLatestOccurrenceByTraceAsync(project, "tr-4")));
        Assert.Equal(("log", 30L), Pick(await Reads.GetLatestOccurrenceByTraceAsync(project, "tr-5")));
        Assert.Null(await Reads.GetLatestOccurrenceByTraceAsync(project, "tr-3"));
    }

    [Fact]
    public async Task Latest_exception_reads_the_exception_attributes_of_the_newest_occurrence()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await db.Save(
            Span(project, svc, "op", 100, 1, fingerprint: "ex-log-newer", attrs: ExceptionAttrs("SpanError", "from span", "at Span()")),
            Log(project, svc, 200, "boom", fingerprint: "ex-log-newer", attrs: ExceptionAttrs("LogError", "from log", "at Log()")),
            Span(project, svc, "op", 800, 1, fingerprint: "ex-span-newer", attrs: ExceptionAttrs("SpanError", "newest", "at Span()")),
            Log(project, svc, 300, "boom", fingerprint: "ex-span-newer", attrs: ExceptionAttrs("LogError", "older", "at Log()")),
            Span(project, svc, "op", 100, 1, fingerprint: "ex-span-only", attrs: ExceptionAttrs("OnlySpan", "m", "s")),
            Log(project, svc, 100, "boom", fingerprint: "ex-log-only", attrs: ExceptionAttrs("OnlyLog", "m", "s")),
            Log(project, svc, 100, "no exception attributes", fingerprint: "ex-bare"));

        Assert.Equal(("LogError", "from log", "at Log()", (Guid?)svc),
            Core(await Reads.GetLatestExceptionAsync(project, "ex-log-newer")));
        Assert.Equal(("SpanError", "newest", "at Span()", (Guid?)svc),
            Core(await Reads.GetLatestExceptionAsync(project, "ex-span-newer")));
        Assert.Equal(("OnlySpan", "m", "s", (Guid?)svc), Core(await Reads.GetLatestExceptionAsync(project, "ex-span-only")));
        Assert.Equal(("OnlyLog", "m", "s", (Guid?)svc), Core(await Reads.GetLatestExceptionAsync(project, "ex-log-only")));

        // An occurrence without exception.* attributes still resolves, with every field null.
        Assert.Equal(((string?)null, (string?)null, (string?)null, (Guid?)svc), Core(await Reads.GetLatestExceptionAsync(project, "ex-bare")));
        Assert.Null(await Reads.GetLatestExceptionAsync(project, "ex-unknown"));
    }

    [Fact]
    public async Task Latest_exception_names_a_log_exporter_exception_by_its_full_type()
    {
        // The OTel .NET log exporter stores exception.type as the short Type.Name; the read gives the full name the
        // stack trace states, the one the Issue was grouped by (TOBS-120), and a closed generic its open form.
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        const string stack = "App.Errors.BoomException: it broke\n   at App.Orders.Place()";
        await db.Save(
            Log(project, svc, 100, "boom", fingerprint: "ex-exporter", attrs: ExceptionAttrs("BoomException", "it broke", stack)),
            Span(project, svc, "op", 100, 1, fingerprint: "ex-generic",
                attrs: ExceptionAttrs("App.Failure`1[System.String]", "generic", "at A.B()")));

        Assert.Equal(("App.Errors.BoomException", "it broke", stack, (Guid?)svc),
            Core(await Reads.GetLatestExceptionAsync(project, "ex-exporter")));
        Assert.Equal(("App.Failure`1", "generic", "at A.B()", (Guid?)svc),
            Core(await Reads.GetLatestExceptionAsync(project, "ex-generic")));
    }

    [Fact]
    public async Task Latest_exception_reads_a_go_crash_dump_from_a_log_body_with_no_exception_attributes()
    {
        // TOBS-248: a Go program's crash collected from stderr is a log whose body is the runtime's dump; the detail's
        // type, message and stack are the dump's, as on the floor. A recorded attribute, or a span, is read as stored.
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        const string body = "fatal error: all goroutines are asleep - deadlock!\n\n" +
                            "goroutine 1 [chan receive]:\nmain.main()\n\t/src/cmd/importer/main.go:22 +0xdf\n";
        await db.Save(
            Log(project, svc, 100, body, severity: 17, fingerprint: "ex-go-crash"),
            Log(project, svc, 100, body, severity: 17, fingerprint: "ex-go-crash-attr", attrs: new() { ["exception.message"] = "m" }),
            Log(project, svc, 100, body, severity: 17, fingerprint: "ex-go-crash-span"),
            Span(project, svc, "op", 200, 1, fingerprint: "ex-go-crash-span"));

        Assert.Equal(("fatal error: deadlock", "all goroutines are asleep - deadlock!",
                "goroutine 1 [chan receive]:\nmain.main()\n\t/src/cmd/importer/main.go:22 +0xdf\n", (Guid?)svc),
            Core(await Reads.GetLatestExceptionAsync(project, "ex-go-crash")));
        Assert.Equal(((string?)null, "m", (string?)null, (Guid?)svc), Core(await Reads.GetLatestExceptionAsync(project, "ex-go-crash-attr")));
        Assert.Equal(((string?)null, (string?)null, (string?)null, (Guid?)svc), Core(await Reads.GetLatestExceptionAsync(project, "ex-go-crash-span")));
    }

    // The type, message and stack of the newest occurrence, plus the service it came from (TOBS-27 added the
    // release ids to ExceptionDetail; the version is whatever the fixture stamped).
    private static (string?, string?, string?, Guid?)? Core(ExceptionDetail? d) =>
        d is null ? null : (d.Type, d.Message, d.Stacktrace, d.ServiceId);

    [Fact]
    public async Task Issue_series_buckets_spans_and_logs_per_fingerprint_with_distinct_sessions()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await db.Save(
            Span(project, svc, "op", 100, 1, fingerprint: "fp-a", attrs: Session("s1")),
            Span(project, svc, "op", 600, 1, fingerprint: "fp-a", attrs: Session("s2")),
            Log(project, svc, 700, "error", fingerprint: "fp-a", attrs: Session("s1")), // repeat session: counted once
            Log(project, svc, 200, "error", fingerprint: "fp-b"),
            Span(project, svc, "op", 300, 1, attrs: Session("s3")),                     // no fingerprint: not an issue
            Span(project, svc, "op", 1000, 1, fingerprint: "fp-a"),                     // window end: excluded
            Log(Guid.NewGuid(), svc, 100, "error", fingerprint: "fp-a"));               // other project

        var series = await Reads.GetIssueSeriesAsync(project, new TimeWindow(0, 1000), buckets: 2);

        Assert.Equal(2, series.Count);
        var a = series.Single(s => s.Fingerprint == "fp-a");
        Assert.Equal([1L, 2], a.Buckets);
        Assert.Equal(2, a.Sessions);
        var b = series.Single(s => s.Fingerprint == "fp-b");
        Assert.Equal([1L, 0], b.Buckets);
        Assert.Equal(0, b.Sessions);

        Assert.Empty(await Reads.GetIssueSeriesAsync(Guid.NewGuid(), new TimeWindow(0, 1000), buckets: 2));
    }

    [Fact]
    public async Task Issue_sessions_count_by_last_occurrence_in_the_window()
    {
        // Windowed like the Postgres provider's session dedup set: a session counts for an issue when its LAST
        // occurrence of that issue (spans and logs together, per service) falls inside the window.
        var project = Guid.NewGuid();
        var (svc, other) = (Guid.NewGuid(), Guid.NewGuid());
        await db.Save(
            Span(project, svc, "op", 100, 1, fingerprint: "fp", attrs: Session("in")),
            Log(project, svc, 900, "error", fingerprint: "fp", attrs: Session("in")),
            Span(project, svc, "op", 200, 1, fingerprint: "fp", attrs: Session("before")),
            Span(project, svc, "op", -50, 1, fingerprint: "fp", attrs: Session("only-before")),
            Span(project, svc, "op", 300, 1, fingerprint: "fp", attrs: Session("moved-on")),
            Log(project, svc, 5000, "error", fingerprint: "fp", attrs: Session("moved-on")),
            Span(project, svc, "op", 400, 1, fingerprint: "fp", attrs: Session("two-services")),
            Span(project, other, "op", 5000, 1, fingerprint: "fp", attrs: Session("two-services")),
            Span(project, svc, "op", 500, 1, fingerprint: "fp", attrs: Session("")));

        var fp = Assert.Single(await Reads.GetIssueSeriesAsync(project, new TimeWindow(0, 1000), buckets: 1));

        // "in", "before" and "two-services" (its last sighting on this service is in the window). "only-before" was
        // never seen in the window, "moved-on" was last seen after it, and an empty session id is not a session.
        Assert.Equal(3, fp.Sessions);
        Assert.Equal([6L], fp.Buckets);
    }

    private static (string Source, long At) Pick(IssueOccurrence? o)
    {
        Assert.NotNull(o);
        return (o.Source, o.AtUnixNano);
    }
}
