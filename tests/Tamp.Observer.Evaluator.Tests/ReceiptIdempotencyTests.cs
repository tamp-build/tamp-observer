using System.Text.Json;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Tamp.Observer.Domain;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.RawBucket.FileSpool;
using Tamp.Observer.RawBucket.Valkey;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-134: admission is idempotent by receipt, on the file spool and on Valkey. An evaluator that dies after the
/// Postgres commit and before the raw-bucket acknowledgement delivers the item again after a restart, and the admission
/// ledger turns that delivery into an acknowledgement: no span or log is stored twice, and no Issue count, rollup count
/// or alert grows. On a tiered sink a telemetry write that fails once after the Postgres commit is retried on its own:
/// the Issue counts and the Postgres rollup are not projected again, and the telemetry lands exactly once.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReceiptIdempotencyTests(PostgresFixture pg, ValkeyFixture valkey)
    : IClassFixture<PostgresFixture>, IClassFixture<ValkeyFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private string _spoolDir = null!;
    private readonly string _stream = "tobs134-" + Guid.NewGuid().ToString("N");

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _spoolDir = Path.Combine(Path.GetTempPath(), "tobs-receipt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_spoolDir);
        await SeedProjectAsync("acme");
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
        try { Directory.Delete(_spoolDir, recursive: true); } catch { /* best effort */ }
    }

    public static TheoryData<string> Buckets => new() { "spool", "valkey" };

    [Theory]
    [MemberData(nameof(Buckets))]
    public async Task A_crash_after_the_commit_and_before_the_acknowledgement_admits_nothing_twice(string kind)
    {
        await LandAsync(kind, "traces", Traces());
        await LandAsync(kind, "logs", Logs());

        // The first evaluator dies at its first acknowledgement: the traces item is committed and still in the bucket,
        // the logs item was read but never reached.
        await using (var first = Reader(kind))
        {
            var dying = NewEvaluator(new DiesOnAcknowledge(first.Reader), new MartenEventSink(_store));
            await Assert.ThrowsAsync<SimulatedCrash>(() => dying.DrainAsync());
        }
        var afterCrash = await SnapshotAsync();
        Assert.Equal(new Snapshot(Spans: 3, Logs: 0, IssueCount: 1, Issues: 1, SignalEvents: 3, Operations: 3, IssueRollup: 1, Alerts: 1, Ledger: 1, Pending: 0), afterCrash);

        // A restarted evaluator, with a new reader on the same bucket, is handed the traces item again.
        await using (var restarted = Reader(kind))
        {
            var stats = await NewEvaluator(restarted.Reader, new MartenEventSink(_store)).DrainAsync();
            Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0, AlreadyAdmitted: 1), stats);
        }

        Assert.Equal(new Snapshot(Spans: 3, Logs: 2, IssueCount: 2, Issues: 2, SignalEvents: 5, Operations: 3, IssueRollup: 2, Alerts: 2, Ledger: 2, Pending: 0),
            await SnapshotAsync());
        Assert.Equal(0, await RemainingAsync(kind));

        // And once more for good measure: a third delivery of anything changes nothing either.
        await using (var again = Reader(kind))
            Assert.Equal(new DrainStats(0, 0), await NewEvaluator(again.Reader, new MartenEventSink(_store)).DrainAsync());
    }

    [Theory]
    [MemberData(nameof(Buckets))]
    public async Task A_telemetry_tier_write_that_fails_once_is_retried_alone(string kind)
    {
        await LandAsync(kind, "traces", Traces());
        await LandAsync(kind, "logs", Logs());
        var telemetry = new FlakyTelemetrySink(failures: 1);
        var tiered = new CompositeTieredEventSink(new MartenEventSink(_store), telemetry, new PostgresAdmissionLedger(_store));

        await using var reader = Reader(kind);
        var evaluator = NewEvaluator(reader.Reader, tiered);

        // The Postgres part of the traces item commits, then the telemetry tier refuses its write for now.
        var thrown = await Assert.ThrowsAsync<TransientStoreException>(() => evaluator.DrainAsync());
        Assert.True(IngestFailures.IsTransient(thrown));
        var afterFailure = await SnapshotAsync();
        Assert.Equal(new Snapshot(Spans: 0, Logs: 0, IssueCount: 1, Issues: 1, SignalEvents: 3, Operations: 3, IssueRollup: 1, Alerts: 1, Ledger: 1, Pending: 1), afterFailure);
        Assert.Empty(telemetry.Landed);

        // The retry writes the traces item's telemetry and nothing else for it, then admits the logs item as usual.
        Assert.Equal(new DrainStats(Admitted: 2, Quarantined: 0), await evaluator.DrainAsync());

        // Postgres: each Issue counted once, the rollup once, one alert each, no telemetry (it is the other tier's).
        Assert.Equal(new Snapshot(Spans: 0, Logs: 0, IssueCount: 2, Issues: 2, SignalEvents: 5, Operations: 3, IssueRollup: 2, Alerts: 2, Ledger: 2, Pending: 0),
            await SnapshotAsync());
        // The telemetry tier: every span and log exactly once, with the rollup copy of each item once.
        Assert.Equal(3, telemetry.Landed.Sum(b => b.Spans.Count));
        Assert.Equal(2, telemetry.Landed.Sum(b => b.Logs.Count));
        Assert.Equal(5, telemetry.Landed.Sum(b => b.Rollups!.Signals.Sum(r => r.EventCount)));
        Assert.Equal(2, telemetry.Landed.Select(b => b.BatchId).Distinct().Count());
        Assert.All(telemetry.Landed, b => Assert.Empty(b.Issues));
        Assert.Equal(0, await RemainingAsync(kind));
    }

    [Theory]
    [MemberData(nameof(Buckets))]
    public async Task A_crash_after_the_telemetry_write_and_before_its_confirmation_writes_only_the_telemetry_again(string kind)
    {
        await LandAsync(kind, "traces", Traces());
        var telemetry = new FlakyTelemetrySink(failures: 0);
        var ledger = new PostgresAdmissionLedger(_store);

        // The telemetry lands, then the evaluator dies before the ledger hears of it.
        await using (var first = Reader(kind))
        {
            var dying = new CompositeTieredEventSink(new MartenEventSink(_store), telemetry, new DiesOnConfirm(ledger));
            await Assert.ThrowsAsync<SimulatedCrash>(() => NewEvaluator(first.Reader, dying).DrainAsync());
        }
        Assert.Single(telemetry.Landed);

        await using (var restarted = Reader(kind))
        {
            var tiered = new CompositeTieredEventSink(new MartenEventSink(_store), telemetry, ledger);
            Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await NewEvaluator(restarted.Reader, tiered).DrainAsync());
        }

        // The telemetry was written a second time under the same batch id (the tier drops it by its deduplication
        // token; the ClickHouse suite proves that end to end), and Postgres was not touched again.
        Assert.Equal(2, telemetry.Landed.Count);
        Assert.Equal(telemetry.Landed[0].BatchId, telemetry.Landed[1].BatchId);
        Assert.Equal(new Snapshot(Spans: 0, Logs: 0, IssueCount: 1, Issues: 1, SignalEvents: 3, Operations: 3, IssueRollup: 1, Alerts: 1, Ledger: 1, Pending: 0),
            await SnapshotAsync());
        Assert.Equal(0, await RemainingAsync(kind));
    }

    [Theory]
    [MemberData(nameof(Buckets))]
    public async Task A_telemetry_tier_refusing_every_attempt_counts_once_and_quarantines_once(string kind)
    {
        // A failure that is not transient, on every attempt up to the poison limit: each retry writes only the
        // telemetry tier, so the Issue and the Postgres rollup stay counted once, and at the limit the item's one
        // resource gets one quarantine record (not a whole-item record on top).
        await LandAsync(kind, "traces", Traces());
        const int limit = 3;
        var counted = new Snapshot(Spans: 0, Logs: 0, IssueCount: 1, Issues: 1, SignalEvents: 3, Operations: 3, IssueRollup: 1, Alerts: 1, Ledger: 1, Pending: 1);

        var (failures, last) = await DrainWithRefusingTelemetryAsync(kind, limit, counted);

        Assert.Equal(limit, failures);
        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), last);
        // The receipt no longer owes the tier anything (TOBS-206): its telemetry is in quarantine now.
        Assert.Equal(counted with { Pending = 0 }, await SnapshotAsync());
        await using var q = _store.QuerySession();
        var record = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Equal(0, record.ResourceIndex);
        Assert.StartsWith("admitted to the system of record, but its telemetry never reached the telemetry tier", record.Reason);
        Assert.Equal(3, record.RecordCount);
        Assert.Equal("acme", record.ClaimedProjectKey);
        Assert.Equal(0, await RemainingAsync(kind));
    }

    /// <summary>
    /// TOBS-206: the telemetry tier is switched off (the evaluator restarts with the Postgres floor sink) while an item
    /// still owes its tier write. The item is not acknowledged as if its telemetry had landed: its spans are not written
    /// to Postgres either (tier moves are upward only, and the Issues and rollup already counted them), and its one
    /// resource is quarantined with its bytes, saying why. The receipt then owes nothing, and a further delivery of the
    /// item is acknowledged and nothing else.
    /// </summary>
    [Theory]
    [MemberData(nameof(Buckets))]
    public async Task Telemetry_owed_to_a_tier_that_was_switched_off_is_quarantined_with_its_bytes(string kind)
    {
        await LandAsync(kind, "traces", Traces());
        var counted = new Snapshot(Spans: 0, Logs: 0, IssueCount: 1, Issues: 1, SignalEvents: 3, Operations: 3, IssueRollup: 1, Alerts: 1, Ledger: 1, Pending: 1);

        // With the tier: the Postgres part commits, then the tier refuses the write for now.
        await using (var tiered = Reader(kind))
        {
            var sink = new CompositeTieredEventSink(new MartenEventSink(_store), new FlakyTelemetrySink(failures: 1), new PostgresAdmissionLedger(_store));
            await Assert.ThrowsAsync<TransientStoreException>(() => NewEvaluator(tiered.Reader, sink).DrainAsync());
        }
        Assert.Equal(counted, await SnapshotAsync());
        Assert.Equal(1, await AdmissionLedgerSchema.CountTelemetryOwedAsync(_conn));

        // Restarted without the tier.
        await using (var floor = Reader(kind))
            Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), await NewEvaluator(floor.Reader, new MartenEventSink(_store)).DrainAsync());

        Assert.Equal(counted with { Pending = 0 }, await SnapshotAsync());
        Assert.Equal(0, await AdmissionLedgerSchema.CountTelemetryOwedAsync(_conn));
        await using (var q = _store.QuerySession())
        {
            var record = await q.Query<QuarantinedEvent>().SingleAsync();
            Assert.Equal(0, record.ResourceIndex);
            Assert.Equal(
                "admitted to the system of record, but its telemetry never reached the telemetry tier: " + IngestEvaluator.TierSwitchedOffReason,
                record.Reason);
            Assert.Equal(3, record.RecordCount);
            Assert.Equal("acme", record.ClaimedProjectKey);
            var kept = await QuarantinePayloads.ReadAsync(_conn, record.Id);
            Assert.NotNull(kept);
            Assert.Equal("traces", kept.Signal);
        }
        Assert.Equal(0, await RemainingAsync(kind));

        // Delivered once more (a lost acknowledgement): acknowledged, nothing quarantined or counted again.
        var envelope = new RawEnvelope { ReceiptId = (await LedgerReceiptsAsync()).Single(), ReceivedAt = DateTimeOffset.UtcNow, Signal = "traces" };
        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 0, AlreadyAdmitted: 1),
            await NewEvaluator(new ListBucket(new RawBucketItem(envelope, Traces(), "again")), new MartenEventSink(_store)).DrainAsync());
        Assert.Equal(counted with { Pending = 0 }, await SnapshotAsync());
        await using (var q = _store.QuerySession())
            Assert.Equal(1, await q.Query<QuarantinedEvent>().CountAsync());
    }

    private async Task<List<string>> LedgerReceiptsAsync()
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"SELECT receipt_id FROM observer.{AdmissionLedgerSchema.Table}", conn);
        await using var r = await cmd.ExecuteReaderAsync();
        var ids = new List<string>();
        while (await r.ReadAsync())
            ids.Add(r.GetString(0));
        return ids;
    }

    /// <summary>TOBS-195: a resource admitted under a padded project key (trimmed on admit, TOBS-192) whose telemetry
    /// the tier then gives up on is quarantined under the trimmed key, the project it was admitted to, not the padded
    /// one as sent.</summary>
    [Fact]
    public async Task A_padded_project_key_given_up_on_by_the_telemetry_tier_is_quarantined_under_its_trimmed_name()
    {
        await LandAsync("spool", "traces", Traces(projectKey: "  acme\t"));
        var counted = new Snapshot(Spans: 0, Logs: 0, IssueCount: 1, Issues: 1, SignalEvents: 3, Operations: 3, IssueRollup: 1, Alerts: 1, Ledger: 1, Pending: 1);

        var (_, last) = await DrainWithRefusingTelemetryAsync("spool", limit: 2, counted);

        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), last);
        await using var q = _store.QuerySession();
        var record = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.StartsWith("admitted to the system of record, but its telemetry never reached the telemetry tier", record.Reason);
        Assert.Equal(("acme", "api"), (record.ClaimedProjectKey, record.ClaimedServiceName));
    }

    // Drain against a telemetry tier that refuses every write (not transiently) until the raw bucket gives up after
    // limit attempts: each failed drain leaves Postgres as counted. The failed drains, and the one that gave up.
    private async Task<(int Failures, DrainStats? Last)> DrainWithRefusingTelemetryAsync(string kind, int limit, Snapshot counted)
    {
        var tiered = new CompositeTieredEventSink(new MartenEventSink(_store), new RefusingTelemetrySink(), new PostgresAdmissionLedger(_store));
        await using var reader = new OpenReader(kind == "spool"
            ? new FileSpoolRawBucketReader(_spoolDir) { RetryBackoff = TimeSpan.Zero, MaxAttempts = limit }
            : new ValkeyRawBucketReader(valkey.ConnectionString, _stream) { RetryBackoff = TimeSpan.Zero, MaxDeliveries = limit });
        var evaluator = NewEvaluator(reader.Reader, tiered);

        var failures = 0;
        DrainStats? last = null;
        while (last is null && failures <= limit + 1)
        {
            try
            {
                last = await evaluator.DrainAsync();
            }
            catch (InvalidOperationException)
            {
                failures++;
                Assert.Equal(counted, await SnapshotAsync());
            }
        }
        return (failures, last);
    }

    [Fact]
    public async Task The_same_receipt_twice_in_one_batch_is_admitted_once()
    {
        var payload = Traces();
        var envelope = new RawEnvelope { ReceiptId = "same-receipt", ReceivedAt = DateTimeOffset.UtcNow, Signal = "traces" };
        var bucket = new ListBucket(new RawBucketItem(envelope, payload, "h1"), new RawBucketItem(envelope, payload, "h2"));

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0, AlreadyAdmitted: 1),
            await NewEvaluator(bucket, new MartenEventSink(_store)).DrainAsync());
        Assert.Equal(3, (await SnapshotAsync()).Spans);
    }

    [Fact]
    public async Task The_sink_refuses_a_receipt_the_ledger_already_holds_and_writes_nothing()
    {
        // The ledger's primary key is the backstop behind the lookup: a second write of the same receipt fails whole.
        var sink = new MartenEventSink(_store);
        var issue = new Issue
        {
            Id = Guid.NewGuid(), ProjectId = Guid.NewGuid(), ServiceId = Guid.NewGuid(), Fingerprint = "fp", Title = "boom",
            FirstSeenAtUtc = DateTimeOffset.UtcNow, LastSeenAtUtc = DateTimeOffset.UtcNow, Count = 1,
        };
        await sink.WriteAsync(new AdmittedBatch([], [], [], [], [], [issue], BatchId: "r1"));

        var log = new IngestedLog { ProjectId = issue.ProjectId, ServiceId = issue.ServiceId, ReceiptId = "r1", InstanceId = "i" };
        var refused = await Assert.ThrowsAsync<BatchAlreadyAdmittedException>(
            () => sink.WriteAsync(new AdmittedBatch([], [], [], [], [log], [], BatchId: "r1")));
        Assert.Equal("r1", refused.BatchId);

        await using var q = _store.QuerySession();
        Assert.Equal(0, await q.Query<IngestedLog>().CountAsync());
        Assert.Equal(AdmissionState.Admitted, (await new PostgresAdmissionLedger(_store).FindAsync(["r1", "r2"]))["r1"]);
    }

    // ---- raw buckets ----

    private sealed record OpenReader(IRawBucketReader Reader) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Reader is IAsyncDisposable d ? d.DisposeAsync() : ValueTask.CompletedTask;
    }

    // A new reader over the bucket, as a restarted evaluator would open: the same spool directory, or the same stream,
    // group and consumer name. No backoff, so a redelivery is handed out at once.
    private OpenReader Reader(string kind) => new(kind == "spool"
        ? new FileSpoolRawBucketReader(_spoolDir) { RetryBackoff = TimeSpan.Zero }
        : new ValkeyRawBucketReader(valkey.ConnectionString, _stream) { RetryBackoff = TimeSpan.Zero });

    private async Task LandAsync(string kind, string signal, byte[] payload)
    {
        Thread.Sleep(5); // arrival order is landing order
        var id = Guid.NewGuid().ToString("N");
        var envelope = new RawEnvelope
        {
            ReceiptId = id, ReceivedAt = DateTimeOffset.UtcNow, Source = "otlp", Signal = signal, Format = "otlp-proto",
            PayloadFile = $"{id}.{signal}.otlp", PayloadBytes = payload.Length,
        };
        if (kind == "spool")
        {
            File.WriteAllBytes(Path.Combine(_spoolDir, envelope.PayloadFile), payload);
            File.WriteAllBytes(Path.Combine(_spoolDir, $"{id}.{signal}.json"), JsonSerializer.SerializeToUtf8Bytes(envelope));
            return;
        }
        await using var writer = new ValkeyRawBucketWriter(valkey.ConnectionString, _stream);
        await writer.WriteAsync(envelope, payload);
    }

    // What a fresh reader still finds in the bucket.
    private async Task<int> RemainingAsync(string kind)
    {
        await using var reader = Reader(kind);
        return (await reader.Reader.ReadReadyAsync(100)).Count;
    }

    private sealed class SimulatedCrash() : Exception("the evaluator died here");

    private sealed class DiesOnAcknowledge(IRawBucketReader inner) : IRawBucketReader
    {
        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default) =>
            inner.ReadReadyAsync(maxItems, ct);

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default) => throw new SimulatedCrash();
    }

    private sealed class DiesOnConfirm(IAdmissionLedger inner) : IAdmissionLedger
    {
        public Task<IReadOnlyDictionary<string, AdmissionState>> FindAsync(IReadOnlyCollection<string> receiptIds, CancellationToken ct = default) =>
            inner.FindAsync(receiptIds, ct);

        public Task TelemetryWrittenAsync(string receiptId, CancellationToken ct = default) => throw new SimulatedCrash();

        public Task TelemetryAbandonedAsync(string receiptId, CancellationToken ct = default) =>
            inner.TelemetryAbandonedAsync(receiptId, ct);
    }

    // The telemetry tier refusing every write with an error that is not transient (the same every time).
    private sealed class RefusingTelemetrySink : IEventSink
    {
        public bool WritesTelemetryTier => false;
        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default) =>
            throw new InvalidOperationException("the telemetry tier refuses this write");
    }

    private sealed class ListBucket(params RawBucketItem[] items) : IRawBucketReader
    {
        private readonly List<RawBucketItem> _items = [.. items];

        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<RawBucketItem>>(_items.Take(maxItems).ToList());

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default)
        {
            _items.Remove(item);
            return Task.CompletedTask;
        }
    }

    // The telemetry tier: refuses its first writes for now (a transient error, as an overloaded server gives), then
    // keeps every batch it accepted.
    private sealed class FlakyTelemetrySink(int failures) : IEventSink
    {
        public bool WritesTelemetryTier => false;
        private int _failures = failures;

        public List<AdmittedBatch> Landed { get; } = [];

        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            if (_failures-- > 0)
                throw new TransientStoreException("the telemetry tier refused the write for now", new TimeoutException());
            Landed.Add(batch);
            return Task.CompletedTask;
        }
    }

    private IngestEvaluator NewEvaluator(IRawBucketReader bucket, IEventSink sink) =>
        new(_store, bucket, sink, NullLogger<IngestEvaluator>.Instance);

    // ---- what Postgres holds ----

    private sealed record Snapshot(
        long Spans, long Logs, long IssueCount, long Issues, long SignalEvents, long Operations, long IssueRollup, long Alerts,
        long Ledger, long Pending);

    private async Task<Snapshot> SnapshotAsync()
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        return new Snapshot(
            await CountAsync(conn, "SELECT count(*) FROM observer.mt_doc_ingestedspan"),
            await CountAsync(conn, "SELECT count(*) FROM observer.mt_doc_ingestedlog"),
            await CountAsync(conn, "SELECT coalesce(sum((data->>'Count')::bigint), 0) FROM observer.mt_doc_issue"),
            await CountAsync(conn, "SELECT count(*) FROM observer.mt_doc_issue"),
            await CountAsync(conn, $"SELECT coalesce(sum(event_count), 0) FROM observer.{RollupSchema.SignalTable}"),
            await CountAsync(conn, $"SELECT coalesce(sum(count), 0) FROM observer.{RollupSchema.OperationTable}"),
            await CountAsync(conn, $"SELECT coalesce(sum(count), 0) FROM observer.{RollupSchema.IssueTable}"),
            await CountAsync(conn, $"SELECT count(*) FROM observer.{AlertOutboxSchema.Table}"),
            await CountAsync(conn, $"SELECT count(*) FROM observer.{AdmissionLedgerSchema.Table}"),
            await CountAsync(conn, $"SELECT count(*) FROM observer.{AdmissionLedgerSchema.Table} WHERE telemetry_pending"));
    }

    // The count, or 0 while the table it reads has not been created yet (Marten creates a document table on first use).
    private static async Task<long> CountAsync(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        try
        {
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return 0;
        }
    }

    // ---- payloads ----

    private async Task SeedProjectAsync(string key)
    {
        await using var s = _store.LightweightSession();
        s.Store(new Project { Key = key, Name = key, CreatedAtUtc = DateTimeOffset.UtcNow });
        await s.SaveChangesAsync();
    }

    private static Resource Resource(string projectKey = "acme")
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, projectKey));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "api"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "1.0"));
        return resource;
    }

    private static ulong Now => (ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);

    // Three spans of one operation, one of them an error: one Issue, one alert.
    private static byte[] Traces(string projectKey = "acme")
    {
        var spans = Enumerable.Range(0, 3).Select(i =>
        {
            var span = new Span
            {
                TraceId = ByteString.CopyFrom(Enumerable.Repeat((byte)(i + 1), 16).ToArray()),
                SpanId = ByteString.CopyFrom(Enumerable.Repeat((byte)(i + 1), 8).ToArray()),
                Name = "GET /cart",
                Kind = Span.Types.SpanKind.Server,
                StartTimeUnixNano = Now,
                EndTimeUnixNano = Now + 1_000_000,
            };
            if (i == 0)
            {
                span.Status = new Status { Code = Status.Types.StatusCode.Error, Message = "boom" };
                span.Attributes.Add(Attr(ResourceKeys.ExceptionType, "CartException"));
            }
            return span;
        });
        return new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = Resource(projectKey), ScopeSpans = { new ScopeSpans { Spans = { spans } } } } },
        }.ToByteArray();
    }

    // Two logs, one at error severity: a second Issue, a second alert.
    private static byte[] Logs() => new LogsData
    {
        ResourceLogs =
        {
            new ResourceLogs
            {
                Resource = Resource(),
                ScopeLogs =
                {
                    new ScopeLogs
                    {
                        LogRecords =
                        {
                            new LogRecord { TimeUnixNano = Now, SeverityNumber = SeverityNumber.Info, SeverityText = "INFO", Body = new AnyValue { StringValue = "cart opened" } },
                            new LogRecord { TimeUnixNano = Now, SeverityNumber = SeverityNumber.Error, SeverityText = "ERROR", Body = new AnyValue { StringValue = "payment declined" } },
                        },
                    },
                },
            },
        },
    }.ToByteArray();

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };
}
