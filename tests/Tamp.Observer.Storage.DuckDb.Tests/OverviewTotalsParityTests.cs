using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// The Overview's totals (TOBS-140) read the same on the Postgres floor and on DuckDB: the request count and its
/// failures come from one latency read, and "sessions hit an error" is the distinct sessions across every Issue.
/// The floor serves the session count from its session dedup set (written on admit), DuckDB from the raw spans and
/// logs, so the input is admitted the way the evaluator admits it: documents plus their rollup deltas.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OverviewTotalsParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private static Dictionary<string, string> Session(string id) => new() { ["tamp.session.id"] = id };

    private IEnumerable<(string Tier, IObservabilityStore Store)> Tiers()
    {
        yield return ("postgres", new MartenObservabilityStore(db.Store, db.ConnectionString));
        yield return ("duckdb", db.Reads);
    }

    private async Task Admit(IReadOnlyList<IngestedSpan> spans, IReadOnlyList<IngestedLog> logs)
    {
        var accum = new RollupAccumulator();
        foreach (var s in spans) accum.AddStoredSpan(s);
        foreach (var l in logs) accum.AddStoredLog(l);
        await new MartenEventSink(db.Store).WriteAsync(new AdmittedBatch([], [], [], spans, logs, [], accum.Build()));
    }

    [Fact]
    public async Task Distinct_issue_sessions_agree_on_every_tier()
    {
        var project = Guid.NewGuid();
        var (svcA, svcB) = (Guid.NewGuid(), Guid.NewGuid());
        await Admit(
        [
            Span(project, svcA, "op", 100, 1, status: 2, fingerprint: "fp-a", attrs: Session("s1")),
            Span(project, svcA, "op", 200, 1, status: 2, fingerprint: "fp-b", attrs: Session("s1")),  // s1 again, other issue
            Span(project, svcB, "op", 300, 1, status: 2, fingerprint: "fp-a", attrs: Session("s1")),  // s1 again, other service
            Span(project, svcA, "op", 400, 1, status: 2, fingerprint: "fp-b", attrs: Session("s2")),
            Span(project, svcA, "op", 450, 1, status: 2, fingerprint: "fp-c", attrs: Session("moved-on")),
            Span(project, svcA, "op", 5000, 1, status: 2, fingerprint: "fp-c", attrs: Session("moved-on")), // last seen after
            Span(project, svcA, "op", 500, 1, attrs: Session("healthy")),                              // not an occurrence
        ],
        [
            Log(project, svcA, 600, "boom", severity: 17, fingerprint: "fp-log", attrs: Session("s3")),
            Log(Guid.NewGuid(), svcA, 600, "boom", severity: 17, fingerprint: "fp-log", attrs: Session("other-project")),
        ]);

        var window = new TimeWindow(0, 1000);
        foreach (var (tier, store) in Tiers())
        {
            var perIssue = (await store.GetIssueSeriesAsync(project, window, buckets: 1)).Sum(i => i.Sessions);
            Assert.True(perIssue == 4, $"{tier}: per-issue sessions summed to {perIssue}"); // fp-a: s1; fp-b: s1, s2; fp-log: s3
            var distinct = await store.GetIssueSessionCountAsync(project, window);
            Assert.True(distinct == 3, $"{tier}: distinct sessions were {distinct}");         // s1, s2, s3
            Assert.True(await store.GetIssueSessionCountAsync(Guid.NewGuid(), window) == 0, $"{tier}: empty project");
        }
    }

    [Fact]
    public async Task Latency_count_and_failures_agree_on_every_tier()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await Admit(
        [
            Span(project, svc, "a", 100, 10),
            Span(project, svc, "a", 200, 20, status: 2, fingerprint: "fp"),
            Span(project, svc, "b", 300, 30, status: 1),                      // OTLP OK: not a failure
            Span(project, svc, "b", 400, 40, status: 2, fingerprint: "fp"),
            Span(project, svc, "b", 9000, 50, status: 2, fingerprint: "fp"), // outside the window
        ], []);

        foreach (var (tier, store) in Tiers())
        {
            var p = await store.GetLatencyPercentilesAsync(new SpanQuery(project, new TimeWindow(0, 1000)));
            Assert.True((p.Count, p.ErrorCount) == (4, 2), $"{tier}: {p.Count} spans, {p.ErrorCount} failed");
            var none = await store.GetLatencyPercentilesAsync(new SpanQuery(Guid.NewGuid(), new TimeWindow(0, 1000)));
            Assert.True(none == new LatencyPercentiles(0, 0, 0, 0), $"{tier}: empty window was {none}");
        }
    }
}
