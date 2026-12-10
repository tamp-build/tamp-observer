using Marten;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-91 tier parity: an exception recorded only as an OTel span event, admitted through the real evaluator, reads
/// back the same from ClickHouse as from the Postgres floor. The admitted batch is written to both tiers, as the
/// rollup parity suite does, so both hold exactly what the admit path produced.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class SpanEventExceptionParityTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        // The Postgres floor gets a database of its own per test, as it had a server of its own before (TOBS-89).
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
    public async Task An_event_only_exception_reads_the_same_on_Postgres_and_ClickHouse()
    {
        var at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        var both = new BothTiers(new MartenEventSink(_store), fx.Sink);
        var admitted = await SpanExceptionIngest.AdmitEventOnlyErrorAsync(_store, both, "tobs91-ch", at);
        Assert.Equal(1, both.Writes);
        var postgres = new MartenObservabilityStore(_store, _conn);

        Assert.Equal(SpanExceptionIngest.Type, admitted.Issue.ErrorType);

        // ClickHouse's detail carries no release ids (the stack-trace panel then falls back to the Issue's last-seen
        // version), so the exception itself is what is compared across tiers.
        var expected = (SpanExceptionIngest.Type, SpanExceptionIngest.Message, SpanExceptionIngest.Stack);
        Assert.Equal(expected, Core(await postgres.GetLatestExceptionAsync(admitted.ProjectId, admitted.Issue.Fingerprint)));
        Assert.Equal(expected, Core(await fx.Reads.GetLatestExceptionAsync(admitted.ProjectId, admitted.Issue.Fingerprint)));

        var pgOccurrence = await postgres.GetLatestOccurrenceAsync(admitted.ProjectId, admitted.Issue.Fingerprint);
        var chOccurrence = await fx.Reads.GetLatestOccurrenceAsync(admitted.ProjectId, admitted.Issue.Fingerprint);
        Assert.NotNull(pgOccurrence);
        Assert.Equal(("span", at), (pgOccurrence.Source, pgOccurrence.AtUnixNano));
        Assert.Equal(pgOccurrence, chOccurrence);
    }

    private static (string?, string?, string?)? Core(ExceptionDetail? d) =>
        d is null ? null : (d.Type, d.Message, d.Stacktrace);

    /// <summary>Writes every admitted batch to the Postgres floor and to ClickHouse.</summary>
    private sealed class BothTiers(IEventSink postgres, IEventSink clickhouse) : IEventSink
    {
        public bool WritesTelemetryTier => true;
        public int Writes { get; private set; }

        public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            Writes++;
            await postgres.WriteAsync(batch, ct);
            await clickhouse.WriteAsync(batch, ct);
        }
    }
}
