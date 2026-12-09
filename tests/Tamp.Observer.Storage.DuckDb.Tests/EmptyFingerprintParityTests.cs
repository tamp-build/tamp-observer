using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// A row with an empty-string fingerprint belongs to no Issue (the rollup skips it, TOBS-76), so no read may treat
/// it as an error occurrence (TOBS-77). Every lookup that filters on "has a fingerprint" runs against the Postgres
/// floor and DuckDB over the same rows, and both must ignore the empty ones even when they are the newest.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EmptyFingerprintParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private static Dictionary<string, string> Session(string id) => new() { ["tamp.session.id"] = id };

    private IEnumerable<(string Tier, IObservabilityStore Store)> Tiers()
    {
        yield return ("postgres", new MartenObservabilityStore(db.Store, db.ConnectionString));
        yield return ("duckdb", db.Reads);
    }

    [Fact]
    public async Task Occurrence_lookups_ignore_empty_fingerprints_on_every_tier()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await db.Save(
            // The real occurrences: one span and one log, both older than the empty-fingerprint rows below.
            Span(project, svc, "checkout", 100, 1, trace: "tr-1", fingerprint: "fp-real", attrs: Session("sess-1"), spanId: "realspan"),
            Log(project, svc, 200, "error", trace: "tr-1", fingerprint: "fp-real", attrs: Session("sess-1")),
            // Newer rows whose fingerprint is the empty string: they must never win or be listed.
            Span(project, svc, "checkout", 900, 1, trace: "tr-1", fingerprint: "", attrs: Session("sess-1"), spanId: "emptyspn"),
            Log(project, svc, 950, "error", trace: "tr-1", fingerprint: "", attrs: Session("sess-1")),
            // A session and a trace that only ever saw empty fingerprints have no occurrence at all.
            Span(project, svc, "checkout", 500, 1, trace: "tr-empty", fingerprint: "", attrs: Session("sess-empty")),
            Log(project, svc, 600, "error", trace: "tr-empty", fingerprint: "", attrs: Session("sess-empty")),
            // Another project's newer real occurrences on the same session and trace ids: never this project's (TOBS-199).
            Span(Guid.NewGuid(), svc, "checkout", 990, 1, trace: "tr-1", fingerprint: "fp-other", attrs: Session("sess-1")),
            Log(Guid.NewGuid(), svc, 995, "error", trace: "tr-empty", fingerprint: "fp-other", attrs: Session("sess-empty")));

        foreach (var (tier, store) in Tiers())
        {
            var bySession = await store.GetLatestOccurrenceBySessionAsync(project, "sess-1");
            Assert.True(bySession is { Source: "log", AtUnixNano: 200, Fingerprint: "fp-real" }, $"{tier}: latest by session");

            var byTrace = await store.GetLatestOccurrenceByTraceAsync(project, "tr-1");
            Assert.True(byTrace is { Source: "log", AtUnixNano: 200, Fingerprint: "fp-real" }, $"{tier}: latest by trace");

            var listed = await store.GetOccurrencesBySessionAsync(project, "sess-1");
            Assert.True(listed.Select(o => o.AtUnixNano).SequenceEqual([100L, 200L]), $"{tier}: occurrences by session");

            Assert.True(await store.GetLatestOccurrenceBySessionAsync(project, "sess-empty") is null, $"{tier}: empty-only session");
            Assert.True(await store.GetLatestOccurrenceByTraceAsync(project, "tr-empty") is null, $"{tier}: empty-only trace");
            Assert.True((await store.GetOccurrencesBySessionAsync(project, "sess-empty")).Count == 0, $"{tier}: empty-only list");

            var ops = await store.GetOperationIssuesAsync(new SpanQuery(project, new TimeWindow(0, 10_000)));
            Assert.True(ops.Count == 1 && ops[0] is { Operation: "checkout", Fingerprint: "fp-real", Count: 1 },
                $"{tier}: operation issues were [{string.Join(", ", ops)}]");
        }
    }

    [Fact]
    public async Task Duckdb_session_issue_counts_ignore_empty_fingerprints()
    {
        // The Postgres floor counts sessions from the rollup, which never holds an empty fingerprint; DuckDB counts
        // from the stored documents, so it has to skip them itself to agree.
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await db.Save(
            Span(project, svc, "op", 100, 1, fingerprint: "fp-a", attrs: Session("s-1")),
            Log(project, svc, 200, "error", fingerprint: "", attrs: Session("s-1")),
            Span(project, svc, "op", 300, 1, fingerprint: "", attrs: Session("s-2")));

        var counts = await db.Reads.GetSessionIssueCountsAsync(project, ["s-1", "s-2"]);

        Assert.NotNull(counts);
        Assert.Equal(1, counts.GetValueOrDefault("s-1"));
        Assert.Equal(0, counts.GetValueOrDefault("s-2"));
    }
}
