using System.Text.Json;
using ClickHouse.Client.ADO;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Evaluator.Otlp;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.RawBucket.FileSpool;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-134 on the ClickHouse telemetry tier, through the real evaluator, file spool, composite sink and admission
/// ledger (entities, Issues, the canonical rollup and the ledger in Postgres; spans, logs and the rollup copy in
/// ClickHouse). Postgres commits and then: ClickHouse refuses the write once; or ClickHouse takes the write and the
/// answer is lost; or the evaluator dies before acknowledging. In each case the retry leaves every span once in
/// ClickHouse, the ClickHouse rollup counting each once, and the Issue count and Postgres rollup untouched by it.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ReceiptIdempotencyTierTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private string _spoolDir = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _spoolDir = Path.Combine(Path.GetTempPath(), "tobs-ch-receipt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_spoolDir);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
        try { Directory.Delete(_spoolDir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public async Task ClickHouse_refusing_the_write_once_is_retried_without_projecting_again()
    {
        var project = await SeedProjectAsync("tobs134-ch-refused");
        Land(Traces("tobs134-ch-refused"));
        var evaluator = Evaluator(Spool(), Tiered(new Flaky(fx.Sink, failBefore: 1)));

        var thrown = await Assert.ThrowsAsync<TransientStoreException>(() => evaluator.DrainAsync());
        Assert.True(IngestFailures.IsTransient(thrown));
        Assert.Equal(0, await ClickHouseAsync($"SELECT count() FROM {ClickHouseSchema.SpansTable} WHERE project_id = '{project}'"));

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());

        await AssertCountedOnceAsync(project);
    }

    [Fact]
    public async Task ClickHouse_taking_the_write_and_the_answer_being_lost_lands_it_once()
    {
        var project = await SeedProjectAsync("tobs134-ch-lost");
        Land(Traces("tobs134-ch-lost"));
        var evaluator = Evaluator(Spool(), Tiered(new Flaky(fx.Sink, failAfter: 1)));

        await Assert.ThrowsAsync<TransientStoreException>(() => evaluator.DrainAsync());
        Assert.Equal(3, await ClickHouseAsync($"SELECT count() FROM {ClickHouseSchema.SpansTable} WHERE project_id = '{project}'"));

        // The retry sends the same telemetry under the same deduplication tokens; ClickHouse drops every block.
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());

        await AssertCountedOnceAsync(project);
    }

    [Fact]
    public async Task A_crash_after_both_writes_and_before_the_acknowledgement_writes_nothing_again()
    {
        var project = await SeedProjectAsync("tobs134-ch-crash");
        Land(Traces("tobs134-ch-crash"));

        await Assert.ThrowsAsync<SimulatedCrash>(() => Evaluator(new DiesOnAcknowledge(Spool()), Tiered(fx.Sink)).DrainAsync());
        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 0, AlreadyAdmitted: 1), await Evaluator(Spool(), Tiered(fx.Sink)).DrainAsync());

        await AssertCountedOnceAsync(project);
        Assert.Empty(Directory.GetFiles(_spoolDir));
    }

    // Three spans, one an error: one Issue counted once, the rollups counting three events, once, in both stores.
    private async Task AssertCountedOnceAsync(Guid project)
    {
        Assert.Equal(3, await ClickHouseAsync($"SELECT count() FROM {ClickHouseSchema.SpansTable} WHERE project_id = '{project}'"));
        Assert.Equal(3, await ClickHouseAsync($"SELECT sum(event_count) FROM {ClickHouseRollupSchema.SignalTable} WHERE project_id = '{project}'"));
        Assert.Equal(1, await ClickHouseAsync($"SELECT sum(count) FROM {ClickHouseRollupSchema.IssueTable} WHERE project_id = '{project}'"));

        await using (var q = _store.QuerySession())
            Assert.Equal(1L, (await q.Query<Issue>().SingleAsync()).Count);
        Assert.Equal(3, await PostgresAsync($"SELECT coalesce(sum(event_count), 0) FROM observer.{RollupSchema.SignalTable}"));
        Assert.Equal(1, await PostgresAsync($"SELECT coalesce(sum(count), 0) FROM observer.{RollupSchema.IssueTable}"));
        Assert.Equal(1, await PostgresAsync($"SELECT count(*) FROM observer.{AlertOutboxSchema.Table}"));
        Assert.Equal(0, await PostgresAsync($"SELECT count(*) FROM observer.{AdmissionLedgerSchema.Table} WHERE telemetry_pending"));
    }

    private IEventSink Tiered(IEventSink clickHouse) =>
        new CompositeTieredEventSink(new MartenEventSink(_store), clickHouse, new PostgresAdmissionLedger(_store));

    private IngestEvaluator Evaluator(IRawBucketReader bucket, IEventSink sink) =>
        new(_store, bucket, sink, NullLogger<IngestEvaluator>.Instance);

    private FileSpoolRawBucketReader Spool() => new(_spoolDir) { RetryBackoff = TimeSpan.Zero };

    private async Task<Guid> SeedProjectAsync(string key)
    {
        var project = new Project { Key = key, Name = key, CreatedAtUtc = DateTimeOffset.UtcNow };
        await using var s = _store.LightweightSession();
        s.Store(project);
        await s.SaveChangesAsync();
        return project.Id;
    }

    private async Task<long> ClickHouseAsync(string sql)
    {
        await using var conn = new ClickHouseConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<long> PostgresAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static byte[] Traces(string projectKey)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, projectKey));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "api"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "1.0"));
        var now = (ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
        var scope = new ScopeSpans();
        for (var i = 0; i < 3; i++)
        {
            var span = new Span
            {
                TraceId = ByteString.CopyFrom(Enumerable.Repeat((byte)(i + 1), 16).ToArray()),
                SpanId = ByteString.CopyFrom(Enumerable.Repeat((byte)(i + 1), 8).ToArray()),
                Name = "GET /cart",
                Kind = 2, // SERVER
                StartTimeUnixNano = now,
                EndTimeUnixNano = now + 1_000_000,
            };
            if (i == 0)
            {
                span.Status = new Status { Code = 2, Message = "boom" }; // ERROR
                span.Attributes.Add(Attr(ResourceKeys.ExceptionType, "CartException"));
            }
            scope.Spans.Add(span);
        }
        return new TracesData { ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { scope } } } }.ToByteArray();
    }

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };

    private void Land(byte[] payload)
    {
        var id = Guid.NewGuid().ToString("N");
        var payloadName = $"{id}.traces.otlp";
        File.WriteAllBytes(Path.Combine(_spoolDir, payloadName), payload);
        var env = new RawEnvelope
        {
            ReceiptId = id, ReceivedAt = DateTimeOffset.UtcNow, Source = "otlp", Signal = "traces", Format = "otlp-proto",
            PayloadFile = payloadName, PayloadBytes = payload.Length,
        };
        File.WriteAllBytes(Path.Combine(_spoolDir, $"{id}.traces.json"), JsonSerializer.SerializeToUtf8Bytes(env));
    }

    private sealed class SimulatedCrash() : Exception("the evaluator died here");

    private sealed class DiesOnAcknowledge(IRawBucketReader inner) : IRawBucketReader
    {
        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default) =>
            inner.ReadReadyAsync(maxItems, ct);

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default) => throw new SimulatedCrash();
    }

    // ClickHouse with a fault: the first failBefore writes are refused before they reach it, the first failAfter writes
    // reach it and then report a failure (the answer was lost), both as the transient error an overloaded server gives.
    private sealed class Flaky(IEventSink inner, int failBefore = 0, int failAfter = 0) : IEventSink
    {
        private int _before = failBefore;
        private int _after = failAfter;

        public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            if (_before-- > 0)
                throw new TransientStoreException("ClickHouse refused the write for now", new TimeoutException());
            await inner.WriteAsync(batch, ct);
            if (_after-- > 0)
                throw new TransientStoreException("the answer from ClickHouse was lost", new TimeoutException());
        }
    }
}
