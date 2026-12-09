using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// The Postgres floor groups error spans per (operation, fingerprint) in SQL (TOBS-81) instead of reading every
/// span into memory. It must give the same answer as DuckDB over the same rows: top fingerprint per operation,
/// ties broken on the fingerprint, empty and missing fingerprints ignored, and the window and service scope honored.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OperationIssuesParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private IEnumerable<(string Tier, IObservabilityStore Store)> Tiers()
    {
        yield return ("postgres", new MartenObservabilityStore(db.Store, db.ConnectionString));
        yield return ("duckdb", db.Reads);
    }

    [Fact]
    public async Task Operation_issues_group_identically_on_every_tier()
    {
        var project = Guid.NewGuid();
        var other = Guid.NewGuid();
        var svcA = Guid.NewGuid();
        var svcB = Guid.NewGuid();
        await db.Save(
            // checkout: fp-b wins 3 to 2.
            Span(project, svcA, "checkout", 100, 1, fingerprint: "fp-a"),
            Span(project, svcA, "checkout", 110, 1, fingerprint: "fp-a"),
            Span(project, svcA, "checkout", 120, 1, fingerprint: "fp-b"),
            Span(project, svcB, "checkout", 130, 1, fingerprint: "fp-b"),
            Span(project, svcB, "checkout", 140, 1, fingerprint: "fp-b"),
            // search: a tie, so the lower fingerprint wins.
            Span(project, svcA, "search", 150, 1, fingerprint: "fp-z"),
            Span(project, svcA, "search", 160, 1, fingerprint: "fp-m"),
            // ignored: no fingerprint, empty fingerprint, outside the window, another project.
            Span(project, svcA, "healthy", 170, 1),
            Span(project, svcA, "search", 180, 1, fingerprint: ""),
            Span(project, svcA, "checkout", 99_999, 1, fingerprint: "fp-late"),
            Span(other, svcA, "checkout", 190, 1, fingerprint: "fp-other"));

        foreach (var (tier, store) in Tiers())
        {
            var all = await store.GetOperationIssuesAsync(new SpanQuery(project, new TimeWindow(0, 10_000)));
            Assert.True(all.SequenceEqual([
                new OperationIssue("checkout", "fp-b", 3),
                new OperationIssue("search", "fp-m", 1),
            ]), $"{tier}: all services were [{string.Join(", ", all)}]");

            var onlyA = await store.GetOperationIssuesAsync(new SpanQuery(project, new TimeWindow(0, 10_000), svcA));
            Assert.True(onlyA.SequenceEqual([
                new OperationIssue("checkout", "fp-a", 2),
                new OperationIssue("search", "fp-m", 1),
            ]), $"{tier}: service A was [{string.Join(", ", onlyA)}]");
        }
    }

    [Fact]
    public async Task Operation_issues_agree_between_tiers_on_an_empty_window()
    {
        var project = Guid.NewGuid();
        foreach (var (tier, store) in Tiers())
        {
            var none = await store.GetOperationIssuesAsync(new SpanQuery(project, new TimeWindow(0, 10_000)));
            Assert.True(none.Count == 0, $"{tier}: expected no rows");
        }
    }
}
