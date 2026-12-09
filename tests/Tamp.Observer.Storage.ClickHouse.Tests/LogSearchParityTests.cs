using Marten;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// The log text search treats its text literally on the ClickHouse tier exactly as on the Postgres floor (TOBS-124):
/// '%', '_' and '\' match only themselves and quotes are plain characters, through the bound parameter as much as
/// through the match function. Same rows, same searches, same answer, over the shared <see cref="LogSearchCases"/>
/// table the DuckDB tier is held to as well.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class LogSearchParityTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly TimeWindow Window = new(0, 10_000);

    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task Search_text_is_literal_and_matches_the_Postgres_floor()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        var ver = Guid.NewGuid();
        var batch = new AdmittedBatch([], [], [], [],
            LogSearchCases.Bodies.Select((b, i) => Log(project, svc, ver, null, b.Body, timeUnixNano: 100 + i)).ToList(), []);
        await new MartenEventSink(_store).WriteAsync(batch);
        await fx.Sink.WriteAsync(batch);
        var floor = new MartenObservabilityStore(_store, _conn);

        foreach (var c in LogSearchCases.Cases)
        {
            var query = new LogQuery(project, Window, Search: c.Search);
            var expected = LogSearchCases.Tags((await floor.GetLogsAsync(query)).Select(l => l.Body));
            var actual = LogSearchCases.Tags((await fx.Reads.GetLogsAsync(query)).Select(l => l.Body));

            Assert.True(c.Expected.SequenceEqual(expected), $"postgres, search [{c.Search}]: {string.Join(",", expected)}");
            Assert.True(expected.SequenceEqual(actual), $"clickhouse, search [{c.Search}]: {string.Join(",", actual)}");
        }
    }
}
