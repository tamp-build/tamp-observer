using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-133: a batch's quarantined resources commit with it, each record with its bytes, idempotently by id; and the
/// bytes are bounded by the retention pass, by age and then by total size, oldest first, while the records stay.
/// </summary>
[Trait("Category", "Integration")]
public sealed class QuarantinePayloadTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task Quarantined_resources_commit_with_the_batch_and_a_second_write_keeps_one_of_each()
    {
        var sink = new MartenEventSink(_store);
        var now = DateTimeOffset.UtcNow;
        var batch = new AdmittedBatch([], [], [], [], [], [],
            Quarantined: [Quarantined(Guid.NewGuid(), now, [1, 2, 3]), Quarantined(Guid.NewGuid(), now, payload: null)]);

        await sink.WriteAsync(batch);
        await sink.WriteAsync(batch); // a retry of the same item

        await using var q = _store.QuerySession();
        Assert.Equal(2, await q.Query<QuarantinedEvent>().CountAsync());
        var kept = await QuarantinePayloads.ReadAsync(_conn, batch.Quarantined![0].Record.Id);
        Assert.Equal(new byte[] { 1, 2, 3 }, kept!.Payload);
        Assert.Equal("logs", kept.Signal);
        Assert.Null(await QuarantinePayloads.ReadAsync(_conn, batch.Quarantined[1].Record.Id));
    }

    [Fact]
    public async Task Retention_removes_old_bytes_then_the_oldest_past_the_size_cap_and_keeps_the_records()
    {
        var now = DateTimeOffset.UtcNow;
        var expired = Quarantined(Guid.NewGuid(), now.AddDays(-40), new byte[100]);
        var older = Quarantined(Guid.NewGuid(), now.AddHours(-3), new byte[100]);
        var middle = Quarantined(Guid.NewGuid(), now.AddHours(-2), new byte[100]);
        var newest = Quarantined(Guid.NewGuid(), now.AddHours(-1), new byte[100]);
        await new MartenEventSink(_store).WriteAsync(new AdmittedBatch([], [], [], [], [], [], Quarantined: [expired, older, middle, newest]));

        await RollupSchema.EnsureAsync(_conn); // the pass prunes the rollup too; it must exist for a clean report
        // Keep 30 days and at most 250 bytes: the expired one goes by age, then the oldest of the rest by size.
        var status = await RetentionRunner.RunOnceAsync(_conn, _store,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1),
                QuarantinePayloads: TimeSpan.FromDays(30), QuarantinePayloadMaxBytes: 250), now);

        Assert.Null(status.LastError);
        Assert.Null(await QuarantinePayloads.ReadAsync(_conn, expired.Record.Id));
        Assert.Null(await QuarantinePayloads.ReadAsync(_conn, older.Record.Id));
        Assert.NotNull(await QuarantinePayloads.ReadAsync(_conn, middle.Record.Id));
        Assert.NotNull(await QuarantinePayloads.ReadAsync(_conn, newest.Record.Id));
        await using var q = _store.QuerySession();
        Assert.Equal(4, await q.Query<QuarantinedEvent>().CountAsync()); // every record stays
    }

    [Fact]
    public async Task Pruning_before_anything_was_quarantined_is_a_no_op()
    {
        Assert.Equal(0, await QuarantinePayloadSchema.PruneAsync(_conn, DateTimeOffset.UtcNow, 0));
        Assert.Null(await QuarantinePayloads.ReadAsync(_conn, Guid.NewGuid()));
    }

    private static QuarantinedResource Quarantined(Guid id, DateTimeOffset at, byte[]? payload) => new(
        new QuarantinedEvent
        {
            Id = id, ReceiptId = "r-" + id.ToString("N")[..8], ReceivedAt = at, QuarantinedAt = at, Signal = "logs",
            Reason = "unknown project 'ghost'", ClaimedProjectKey = "ghost", PayloadBytes = payload?.Length ?? 0,
            ResourceIndex = 0, RecordCount = 1,
        },
        payload);
}
