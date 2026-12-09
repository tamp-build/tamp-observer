using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-150 on the ClickHouse tier, held to the same <see cref="LogCursorCases"/> as the Postgres floor: "load older"
/// over (time, id) and live tail in received order, with ties at every page boundary and a late arrival. Each batch
/// goes to both tiers, the floor first, so both hold the same ids, and both answer the same walks.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class LogCursorParityTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenObservabilityStore _pg = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _pg = new MartenObservabilityStore(_store, _conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private async Task WriteBoth(IReadOnlyList<IngestedLog> logs)
    {
        var batch = new AdmittedBatch([], [], [], [], [.. logs], []);
        await new MartenEventSink(_store).WriteAsync(batch);
        await fx.Sink.WriteAsync(batch);
    }

    [Fact]
    public async Task Paging_and_tail_walk_every_row_once_in_order_and_a_late_row_appears()
    {
        await LogCursorCases.AssertAllAsync(fx.Reads, WriteBoth);
        await LogCursorCases.AssertAllAsync(_pg, WriteBoth);
    }

    [Fact]
    public Task A_tail_walk_over_sub_microsecond_receipts_serves_each_row_once() =>
        // This tier keeps nanoseconds and the position truncates to the microsecond: a tie the id then breaks.
        LogCursorCases.AssertSubMicrosecondReceiptsWalkOnceAsync(fx.Reads, WriteBoth);

    [Fact]
    public async Task An_old_time_only_cursor_pages_strictly_before_its_nanosecond()
    {
        // The empty id sorts before every id, so (500, empty) excludes the whole nanosecond.
        var project = Guid.NewGuid();
        var rows = LogCursorCases.Seed(project, Guid.NewGuid(), Guid.NewGuid());
        await WriteBoth(rows);
        var older = await fx.Reads.GetLogsAsync(new LogQuery(project, new TimeWindow(0, 1000), Before: new LogKey(500, Guid.Empty)));
        Assert.Equal([400, 400], older.Select(l => l.TimeUnixNano));
    }
}
