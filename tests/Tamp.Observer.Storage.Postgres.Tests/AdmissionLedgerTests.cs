using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-134: the admission ledger on Postgres. The sink records a batch's receipt in the batch's own transaction,
/// marked as owing its telemetry when a separate tier write follows, and the tier's confirmation clears the mark; a
/// telemetry-only redelivery writes nothing to the system of record; and the retention pass forgets receipts admitted
/// before its window and keeps the rest.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AdmissionLedgerTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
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

    // One signal rollup row of three events, in the current minute so no retention pass prunes it.
    private static RollupDelta OneSignal()
    {
        var minute = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60 * 60 * 1_000_000_000L;
        return new([new SignalRollupRow(Guid.NewGuid(), Guid.NewGuid(), "traces", minute, 3, 1, 10, LatencyHistogram.Empty(), LatencyHistogram.Empty())],
            [], [], []);
    }

    [Fact]
    public async Task A_receipt_owing_its_telemetry_is_marked_until_the_tier_confirms_it()
    {
        var sink = new MartenEventSink(_store);
        var ledger = new PostgresAdmissionLedger(_store);

        await sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], OneSignal(), BatchId: "owing", TelemetryFollows: true));
        await sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], OneSignal(), BatchId: "done"));

        var found = await ledger.FindAsync(["owing", "done", "never"]);
        Assert.Equal(AdmissionState.TelemetryPending, found["owing"]);
        Assert.Equal(AdmissionState.Admitted, found["done"]);
        Assert.False(found.ContainsKey("never"));

        await ledger.TelemetryWrittenAsync("owing");
        Assert.Equal(AdmissionState.Admitted, (await ledger.FindAsync(["owing"]))["owing"]);
    }

    [Fact]
    public async Task A_telemetry_only_redelivery_writes_nothing_to_the_system_of_record()
    {
        var sink = new MartenEventSink(_store);
        await sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], OneSignal(), BatchId: "r1", TelemetryFollows: true));

        var span = new IngestedSpan { ProjectId = Guid.NewGuid(), TraceId = "t", SpanId = "s", Name = "GET /", ReceiptId = "r1", InstanceId = "i" };
        await sink.WriteAsync(new AdmittedBatch([], [], [], [span], [], [], OneSignal(), BatchId: "r1", TelemetryOnly: true));

        Assert.Equal(3L, await ScalarAsync($"SELECT coalesce(sum(event_count), 0) FROM observer.{RollupSchema.SignalTable}"));
        Assert.Equal(1L, await ScalarAsync($"SELECT count(*) FROM observer.{AdmissionLedgerSchema.Table}"));
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM pg_class WHERE relname = 'mt_doc_ingestedspan'"));
    }

    [Fact]
    public async Task The_retention_pass_forgets_receipts_admitted_before_its_window()
    {
        var sink = new MartenEventSink(_store);
        await sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], OneSignal(), BatchId: "old"));
        await sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [], OneSignal(), BatchId: "recent"));
        await ScalarAsync($"UPDATE observer.{AdmissionLedgerSchema.Table} SET admitted_at = now() - interval '8 days' WHERE receipt_id = 'old' RETURNING 0");

        var status = await RetentionRunner.RunOnceAsync(_conn, _store,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1), AdmissionLedger: TimeSpan.FromDays(7)),
            DateTimeOffset.UtcNow);

        Assert.Null(status.LastError);
        var found = await new PostgresAdmissionLedger(_store).FindAsync(["old", "recent"]);
        Assert.Equal(["recent"], found.Keys);
        // Bookkeeping, like the outbox: not reported as removed rows.
        Assert.Equal(0, RetentionRunner.Removed(status));
    }

    [Fact]
    public async Task Pruning_before_the_table_exists_removes_nothing()
    {
        Assert.Equal(0, await AdmissionLedgerSchema.PruneAsync(_conn, DateTimeOffset.UtcNow));
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
