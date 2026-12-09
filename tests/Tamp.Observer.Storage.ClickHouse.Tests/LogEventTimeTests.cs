using Marten;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-LOGTIME on the ClickHouse tier: a log carrying only its observed time, one carrying neither time, a span with
/// no start time and a metric point with no time, admitted through the real evaluator writing to the tiered sink a
/// ClickHouse deployment runs, and read back from the ClickHouse store under the expectation the Postgres floor is
/// held to: whatever a chart bucket counts, a read over that bucket's window returns.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class LogEventTimeTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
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
    public async Task Logs_without_their_own_time_are_findable_where_they_are_charted_on_Postgres_and_ClickHouse()
    {
        var tiered = new CompositeTieredEventSink(new MartenEventSink(_store), fx.Sink);
        var admitted = await LogEventTimeIngest.AdmitAsync(_store, tiered, "logtime-ch-" + Guid.NewGuid().ToString("N")[..8]);
        // The tiered sink keeps logs and spans in ClickHouse only (metric points in Postgres, which the ClickHouse store
        // reads them through), so the ClickHouse store is the one that answers; the Postgres floor is held to the same
        // expectation by the Evaluator and DuckDB suites.
        var clickhouse = new ClickHouseObservabilityStore(fx.ConnectionString, new MartenObservabilityStore(_store, _conn));

        await LogEventTimeIngest.AssertFindableAsync(clickhouse, admitted);
    }
}
