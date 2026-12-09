using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-150 on the Postgres floor: "load older" pages on (time, id), so rows sharing the boundary's nanosecond are
/// neither skipped nor repeated, and live tail follows received order, so a late row with an old event time appears.
/// The shared <see cref="LogCursorCases"/> hold every tier to the same walks. The poll's plan is checked in
/// <see cref="LogProjectIndexTests"/> (TOBS-188).
/// </summary>
[Trait("Category", "Integration")]
public sealed class LogCursorTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private IDocumentStore _store = null!;
    private MartenObservabilityStore _reads = null!;

    public async Task InitializeAsync()
    {
        var conn = pg.ConnectionString;
        await RollupSchema.EnsureAsync(conn);
        _store = ObserverStore.For(conn);
        await _store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        _reads = new MartenObservabilityStore(_store, conn);
    }

    public Task DisposeAsync()
    {
        _store.Dispose();
        return Task.CompletedTask;
    }

    private async Task Write(IReadOnlyList<IngestedLog> logs)
    {
        await using var s = _store.LightweightSession();
        s.Store(logs.ToArray());
        await s.SaveChangesAsync();
    }

    [Fact]
    public Task Paging_and_tail_walk_every_row_once_in_order_and_a_late_row_appears() =>
        LogCursorCases.AssertAllAsync(_reads, Write);

    [Fact]
    public Task A_tail_walk_over_sub_microsecond_receipts_serves_each_row_once() =>
        // Postgres keeps microseconds and rounds the rest, so the cursor must be the stored value, not the document's.
        LogCursorCases.AssertSubMicrosecondReceiptsWalkOnceAsync(_reads, Write);
}
