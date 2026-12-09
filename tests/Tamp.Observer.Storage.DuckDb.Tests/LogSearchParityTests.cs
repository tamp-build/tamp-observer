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

    [Fact]
    public async Task Window_text_filters_are_literal_and_match_the_Postgres_floor()
    {
        // TOBS-199: the window read runs in Postgres (postgres_query takes no parameters), so its trace id, category,
        // session and search are written into the remote query. Quotes, backslashes, LIKE wildcards and non-ASCII must
        // reach Postgres as plain characters, as the floor binds them: each value selects its own rows only, in the
        // floor's order, and the same text in another project selects nothing of it.
        var (project, other) = (Guid.NewGuid(), Guid.NewGuid());
        var svc = Guid.NewGuid();
        var rows = new List<object>();
        foreach (var p in new[] { project, other })
            rows.AddRange(LogSearchCases.Bodies.Select((b, i) =>
            {
                var text = b.Body[4..];
                return (object)Log(p, svc, 100 + i, b.Body, trace: text,
                    attrs: new() { ["log.category"] = text, ["tamp.session.id"] = text });
            }));
        await db.Save([.. rows]);
        var floor = new MartenObservabilityStore(db.Store, db.ConnectionString);

        foreach (var (tag, body) in LogSearchCases.Bodies)
        {
            var text = body[4..];
            foreach (var query in new[]
                     {
                         new LogQuery(project, Window, TraceId: text),
                         new LogQuery(project, Window, Category: text),
                         new LogQuery(project, Window, SessionId: text, Ascending: true),
                         new LogQuery(project, Window, TraceId: text, Category: text, SessionId: text, Search: text),
                     })
            {
                var expected = (await floor.GetLogsAsync(query)).Select(l => l.Id).ToList();
                var actual = (await db.Reads.GetLogsAsync(query)).Select(l => l.Id).ToList();
                Assert.True(expected.SequenceEqual(actual), $"[{text}]: floor {expected.Count}, duckdb {actual.Count}");
                Assert.Equal(tag, LogSearchCases.Tags((await db.Reads.GetLogsAsync(query)).Select(l => l.Body)).Single());
            }
        }
    }
}
