using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// The log text search treats its text literally on the DuckDB tier exactly as on the Postgres floor (TOBS-124):
/// '%', '_' and '\' match only themselves and quotes are plain characters. Same rows, same searches, same answer,
/// over the shared <see cref="LogSearchCases"/> table the ClickHouse tier is held to as well.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LogSearchParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private static readonly TimeWindow Window = new(0, 10_000);

    [Fact]
    public async Task Search_text_is_literal_and_matches_the_Postgres_floor()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await db.Save(LogSearchCases.Bodies.Select((b, i) => (object)Log(project, svc, 100 + i, b.Body)).ToArray());
        var floor = new MartenObservabilityStore(db.Store, db.ConnectionString);

        foreach (var c in LogSearchCases.Cases)
        {
            var query = new LogQuery(project, Window, Search: c.Search);
            var expected = LogSearchCases.Tags((await floor.GetLogsAsync(query)).Select(l => l.Body));
            var actual = LogSearchCases.Tags((await db.Reads.GetLogsAsync(query)).Select(l => l.Body));

            Assert.True(c.Expected.SequenceEqual(expected), $"postgres, search [{c.Search}]: {string.Join(",", expected)}");
            Assert.True(expected.SequenceEqual(actual), $"duckdb, search [{c.Search}]: {string.Join(",", actual)}");
        }
    }
}
