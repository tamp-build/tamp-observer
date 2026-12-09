using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// Series bucketing on the DuckDB tier (TOBS-58): a row belongs to floor((t - start) / width), clamped to the last
/// bucket, exactly as the Postgres provider folds its rollup. Covers the two former defects (DuckDB's float "/"
/// plus a rounding CAST moved upper-half rows into the next bucket, and the span series overwrote rather than
/// accumulated colliding groups) and checks bucket-for-bucket parity with the Postgres provider on the same input,
/// including the per-issue session counts (TOBS-60).
/// </summary>
[Trait("Category", "Integration")]
public sealed class DuckDbBucketingTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private DuckDbObservabilityStore Reads => db.Reads;

    [Fact]
    public async Task Rows_in_the_upper_half_of_a_bucket_stay_in_it()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        // Width 250: each row sits at 80% or more of the way through its bucket.
        await db.SaveRolledUp(
            Span(project, svc, "op", 200, 1, fingerprint: "fp"),
            Span(project, svc, "op", 490, 1, fingerprint: "fp"),
            Span(project, svc, "op", 740, 1, fingerprint: "fp"),
            Log(project, svc, 999, "error", fingerprint: "fp"));
        var window = new TimeWindow(0, 1000);

        var spans = await Reads.GetSpanSeriesAsync(new SpanQuery(project, window), buckets: 4);
        Assert.Equal([1L, 1, 1, 0], spans.Select(b => b.Count));

        var op = Assert.Single(await Reads.GetOperationSeriesAsync(new SpanQuery(project, window), buckets: 4));
        Assert.Equal([1L, 1, 1, 0], op.Buckets.Select(b => b.Count));

        var issue = Assert.Single(await Reads.GetIssueSeriesAsync(project, window, buckets: 4));
        Assert.Equal([1L, 1, 1, 1], issue.Buckets);
    }

    [Fact]
    public async Task Rows_past_the_last_even_boundary_fold_into_the_last_bucket()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        // 1000 / 3 buckets = width 333, so [999, 1000) lies past the third even boundary.
        await db.SaveRolledUp(
            Span(project, svc, "op", 0, 10),
            Span(project, svc, "op", 700, 100),
            Span(project, svc, "op", 999, 300, status: 2));
        var window = new TimeWindow(0, 1000);

        var series = await Reads.GetSpanSeriesAsync(new SpanQuery(project, window), buckets: 3);

        Assert.Equal([0L, 333, 666], series.Select(b => b.StartUnixNano));
        Assert.Equal([1L, 0, 2], series.Select(b => b.Count));
        Assert.Equal([0L, 0, 1], series.Select(b => b.ErrorCount));
        // Both rows fold into the last bucket before the p95 is taken: the histogram estimate, clamped to the slowest.
        Assert.Equal(300, series[2].P95Nano);

        var op = Assert.Single(await Reads.GetOperationSeriesAsync(new SpanQuery(project, window), buckets: 3));
        Assert.Equal([1L, 0, 2], op.Buckets.Select(b => b.Count));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(10)]
    [InlineData(64)]
    public async Task Series_match_the_postgres_provider_bucket_for_bucket(int buckets)
    {
        var project = Guid.NewGuid();
        var (window, services) = await SeedThroughTheAdmitPath(project, seed: 58 + buckets);
        var postgres = new MartenObservabilityStore(db.Store, db.ConnectionString);

        foreach (var service in new Guid?[] { null, services[0] })
        {
            var query = new SpanQuery(project, window, service);

            var duck = await Reads.GetSpanSeriesAsync(query, buckets);
            var pg = await postgres.GetSpanSeriesAsync(query, buckets);
            Assert.Equal(Shape(pg), Shape(duck));

            var duckOps = await Reads.GetOperationSeriesAsync(query, buckets);
            var pgOps = await postgres.GetOperationSeriesAsync(query, buckets);
            Assert.Equal(pgOps.Select(o => (o.Operation, o.Count, o.ErrorCount)), duckOps.Select(o => (o.Operation, o.Count, o.ErrorCount)));
            for (var i = 0; i < pgOps.Count; i++)
                Assert.Equal(Shape(pgOps[i].Buckets), Shape(duckOps[i].Buckets));
        }

        var duckIssues = await Reads.GetIssueSeriesAsync(project, window, buckets);
        var pgIssues = await postgres.GetIssueSeriesAsync(project, window, buckets);
        Assert.Equal(
            pgIssues.OrderBy(i => i.Fingerprint, StringComparer.Ordinal).Select(i => (i.Fingerprint, string.Join(",", i.Buckets), i.Sessions)),
            duckIssues.OrderBy(i => i.Fingerprint, StringComparer.Ordinal).Select(i => (i.Fingerprint, string.Join(",", i.Buckets), i.Sessions)));
        // The seed carries null and empty fingerprints; the admit path makes neither an issue (TOBS-76).
        Assert.DoesNotContain(duckIssues, i => string.IsNullOrEmpty(i.Fingerprint));
    }

    private static string[] Shape(IEnumerable<SeriesBucket> series) =>
        series.Select(b => $"{b.StartUnixNano}:{b.Count}/{b.ErrorCount}").ToArray();

    // Seed spans and logs through the real admit path: the documents DuckDB reads plus the rollup the Postgres
    // provider reads, aggregated by the evaluator's RollupAccumulator. A 1ns rollup bucket keeps every event's exact
    // time, so the Postgres fold applies the same floor-and-clamp rule to the same timestamps. The window does not
    // divide evenly by most bucket counts, and some events fall outside it on both sides. Fingerprints are null,
    // empty or real: the rollup skips the first two, so neither may surface as an issue on either tier (TOBS-76).
    private async Task<(TimeWindow Window, Guid[] Services)> SeedThroughTheAdmitPath(Guid project, int seed)
    {
        const long start = 1_000_000;
        var window = new TimeWindow(start, start + 10_007);
        var rng = new Random(seed);
        var services = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var ops = new[] { "GET /a", "GET /b", "POST /c", "db.query" };
        var fps = new[] { "fp-a", "fp-b", "fp-c", "" };
        string? Maybe(string[] pick, int percent) => rng.Next(100) < percent ? pick[rng.Next(pick.Length)] : null;

        var acc = new RollupAccumulator(bucketNanos: 1);
        var spans = new List<IngestedSpan>();
        var logs = new List<IngestedLog>();
        for (var i = 0; i < 120; i++)
        {
            var svc = services[rng.Next(services.Length)];
            var t = start + rng.Next(-300, 10_300);
            var fp = Maybe(fps, 30);
            var sid = Maybe(["s1", "s2", "s3"], 50);
            var span = Span(project, svc, ops[rng.Next(ops.Length)], t, rng.Next(1, 5_000),
                status: rng.Next(100) < 20 ? 2 : 0, fingerprint: fp,
                attrs: sid is null ? null : new() { ["tamp.session.id"] = sid });
            spans.Add(span);
            acc.AddSpan(project, svc, span.Name, span.StartUnixNano, span.DurationNano, span.StatusCode == 2, fp, sid, t);
        }
        for (var i = 0; i < 40; i++)
        {
            var svc = services[rng.Next(services.Length)];
            var t = start + rng.Next(-300, 10_300);
            var fp = Maybe(fps, 60);
            logs.Add(Log(project, svc, t, "log", severity: 17, fingerprint: fp));
            acc.AddLog(project, svc, t, isError: true, fp, sessionId: null, t);
        }

        // Always at least one in-window empty-fingerprint span (with a session) and log, whatever the seed draws.
        var emptySpan = Span(project, services[0], "GET /a", start + 5, 10, status: 2, fingerprint: "",
            attrs: new() { ["tamp.session.id"] = "s1" });
        spans.Add(emptySpan);
        acc.AddSpan(project, services[0], emptySpan.Name, emptySpan.StartUnixNano, emptySpan.DurationNano, true, "", "s1",
            emptySpan.StartUnixNano);
        logs.Add(Log(project, services[1], start + 9_000, "log", severity: 17, fingerprint: ""));
        acc.AddLog(project, services[1], start + 9_000, isError: true, "", sessionId: null, start + 9_000);

        await new MartenEventSink(db.Store).WriteAsync(new AdmittedBatch([], [], [], spans, logs, [], acc.Build()));
        return (window, services);
    }
}
