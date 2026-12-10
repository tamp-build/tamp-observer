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
/// TOBS-214: the <c>quarantine-readmit</c> one-shot against real Postgres and ClickHouse, on telemetry quarantined the
/// two ways it can miss the tier (the tier switched off while an item owed its write, TOBS-206; the tier refusing the
/// write until the raw bucket gave up, TOBS-134), produced through the real evaluator, file spool, composite sink and
/// admission ledger. The telemetry lands in ClickHouse once, spans and rollup copy alike; Postgres (the Issue, its
/// rollup, the alert, the ledger) is not counted again; content quarantine is never touched; a dry run changes
/// nothing; and a second run re-admits nothing.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class QuarantineReadmissionTierTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private string _spoolDir = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _spoolDir = Path.Combine(Path.GetTempPath(), "tobs-ch-readmit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_spoolDir);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
        try { Directory.Delete(_spoolDir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public async Task Telemetry_owed_to_a_switched_off_tier_is_readmitted_once_and_content_quarantine_is_untouched()
    {
        // One item from two senders: an unknown project (content) and a valid one with three spans, one an error.
        var key = Key("off");
        var project = await SeedProjectAsync(key);
        var receipt = Land(Traces(("ghost-" + key, 2), (key, 3)));
        await QuarantineWithTierSwitchedOffAsync();
        await AssertPostgresCountedOnceAsync(project);
        var (tierRecord, contentRecord) = await RecordsAsync(receipt);
        Assert.Equal(QuarantineReasons.TierSwitchedOff, QuarantineReasons.Classify(tierRecord.Reason));
        Assert.Equal($"unknown project 'ghost-{key}'", contentRecord.Reason);
        Assert.Equal(0, await SpansAsync(project));

        var first = await Readmission().RunAsync(new QuarantineReadmitOptions());

        var group = Assert.Single(first.Groups);
        Assert.Equal(new ReadmitGroup(receipt, key, "traces", QuarantineReasons.TierSwitchedOff, 1, 3, ReadmitOutcome.Readmitted), group);
        Assert.Equal(1, first.ContentRecordsLeft);
        await AssertTierCountedOnceAsync(project, receipt);
        await AssertPostgresCountedOnceAsync(project);
        await using (var q = _store.QuerySession())
            Assert.Equal(contentRecord.Id, (await q.Query<QuarantinedEvent>().SingleAsync()).Id);
        Assert.Null(await QuarantinePayloads.ReadAsync(_conn, tierRecord.Id));
        Assert.NotNull(await QuarantinePayloads.ReadAsync(_conn, contentRecord.Id)); // still kept for replay

        // A second run finds nothing to re-admit and writes nothing.
        var second = await Readmission().RunAsync(new QuarantineReadmitOptions());

        Assert.Empty(second.Groups);
        Assert.Equal(1, second.ContentRecordsLeft);
        await AssertTierCountedOnceAsync(project, receipt);
        await AssertPostgresCountedOnceAsync(project);
    }

    [Fact]
    public async Task A_dry_run_lists_what_it_would_readmit_and_changes_nothing()
    {
        var key = Key("dry");
        var project = await SeedProjectAsync(key);
        var receipt = Land(Traces(("ghost-" + key, 2), (key, 3)));
        await QuarantineWithTierSwitchedOffAsync();
        var (tierRecord, _) = await RecordsAsync(receipt);

        var dry = await Readmission().RunAsync(new QuarantineReadmitOptions(DryRun: true));

        Assert.Equal(
            [new ReadmitGroup(receipt, key, "traces", QuarantineReasons.TierSwitchedOff, 1, 3, ReadmitOutcome.WouldReadmit)],
            dry.Groups);
        Assert.Equal(1, dry.RecordsReadmitted);
        Assert.Contains("tier-switched-off: would re-admit 1 resource(s), would remove 0 already in the tier, left 0 in quarantine", dry.Lines());
        Assert.Equal(0, await SpansAsync(project));
        Assert.Equal(0, await ClickHouseAsync($"SELECT count() FROM {ClickHouseRollupSchema.SignalTable} WHERE project_id = '{project}'"));
        await using (var q = _store.QuerySession())
            Assert.Equal(2, await q.Query<QuarantinedEvent>().CountAsync());
        Assert.NotNull(await QuarantinePayloads.ReadAsync(_conn, tierRecord.Id));

        // The real run after it does what the dry run said.
        var run = await Readmission().RunAsync(new QuarantineReadmitOptions());
        Assert.Equal(ReadmitOutcome.Readmitted, Assert.Single(run.Groups).Outcome);
        await AssertTierCountedOnceAsync(project, receipt);
    }

    [Fact]
    public async Task Telemetry_the_tier_refused_until_the_limit_is_readmitted_once_the_tier_takes_it()
    {
        // ClickHouse refuses every attempt (no tables), not transiently, until the spool gives up on the item.
        var key = Key("poison");
        var project = await SeedProjectAsync(key);
        var receipt = Land(Traces((key, 3)));
        const int limit = 2;
        var evaluator = Evaluator(new FileSpoolRawBucketReader(_spoolDir) { MaxAttempts = limit, RetryBackoff = TimeSpan.Zero },
            Tiered(new ClickHouseEventSink(await EmptyDatabaseAsync())));
        for (var attempt = 1; attempt <= limit; attempt++)
            await Assert.ThrowsAnyAsync<Exception>(() => evaluator.DrainAsync());
        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), await evaluator.DrainAsync());
        await using (var q = _store.QuerySession())
            Assert.Equal(QuarantineReasons.TierGaveUp, QuarantineReasons.Classify((await q.Query<QuarantinedEvent>().SingleAsync()).Reason));

        var run = await Readmission().RunAsync(new QuarantineReadmitOptions());

        Assert.Equal(new ReadmitGroup(receipt, key, "traces", QuarantineReasons.TierGaveUp, 1, 3, ReadmitOutcome.Readmitted), Assert.Single(run.Groups));
        await AssertTierCountedOnceAsync(project, receipt);
        await AssertPostgresCountedOnceAsync(project);
        await using (var q = _store.QuerySession())
            Assert.Equal(0, await q.Query<QuarantinedEvent>().CountAsync());
        Assert.Empty((await Readmission().RunAsync(new QuarantineReadmitOptions())).Groups);
        await AssertTierCountedOnceAsync(project, receipt);
    }

    [Fact]
    public async Task A_first_write_that_landed_before_the_quarantine_is_not_written_again()
    {
        // ClickHouse took the write and the answer was lost; the tier was then switched off, so the item was
        // quarantined although its spans are in the tier. The rows are found by receipt: nothing is written again (a
        // different deduplication id would not have stopped it), and the record leaves quarantine.
        var key = Key("landed");
        var project = await SeedProjectAsync(key);
        var receipt = Land(Traces((key, 3)));
        await Assert.ThrowsAsync<TransientStoreException>(() => Evaluator(Spool(), Tiered(new Flaky(fx.Sink, failAfter: 1))).DrainAsync());
        Assert.Equal(3, await SpansAsync(project));
        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), await Evaluator(Spool(), new MartenEventSink(_store)).DrainAsync());

        var run = await Readmission().RunAsync(new QuarantineReadmitOptions());

        Assert.Equal(ReadmitOutcome.AlreadyInTier, Assert.Single(run.Groups).Outcome);
        Assert.Equal(0, run.RecordsReadmitted);
        await AssertTierCountedOnceAsync(project, receipt);
        await using (var q = _store.QuerySession())
            Assert.Equal(0, await q.Query<QuarantinedEvent>().CountAsync());
    }

    [Fact]
    public async Task The_filters_select_by_project_and_time_and_each_project_of_a_receipt_lands()
    {
        // One receipt, two valid projects: re-admitted one project at a time, each lands, though the original admission
        // wrote both in one batch (each run's write has its own deduplication id).
        var (keyA, keyB) = (Key("a"), Key("b"));
        var (projectA, projectB) = (await SeedProjectAsync(keyA), await SeedProjectAsync(keyB));
        var receipt = Land(Traces((keyA, 3), (keyB, 3)));
        await QuarantineWithTierSwitchedOffAsync();

        Assert.Empty((await Readmission().RunAsync(new QuarantineReadmitOptions(Since: DateTimeOffset.UtcNow.AddMinutes(5)))).Groups);
        Assert.Empty((await Readmission().RunAsync(new QuarantineReadmitOptions(ProjectKey: "nobody"))).Groups);
        var onlyA = await Readmission().RunAsync(new QuarantineReadmitOptions(Since: DateTimeOffset.UtcNow.AddHours(-1), ProjectKey: keyA));

        Assert.Equal(keyA, Assert.Single(onlyA.Groups).ProjectKey);
        await AssertTierCountedOnceAsync(projectA, receipt);
        Assert.Equal(0, await SpansAsync(projectB));

        var onlyB = await Readmission().RunAsync(new QuarantineReadmitOptions(ProjectKey: keyB));

        Assert.Equal((keyB, ReadmitOutcome.Readmitted), (Assert.Single(onlyB.Groups).ProjectKey, onlyB.Groups[0].Outcome));
        await AssertTierCountedOnceAsync(projectA, receipt);
        await AssertTierCountedOnceAsync(projectB, receipt);
    }

    [Fact]
    public async Task A_second_run_while_one_is_writing_is_refused_and_writes_nothing()
    {
        var key = Key("lock");
        var project = await SeedProjectAsync(key);
        Land(Traces((key, 3)));
        await QuarantineWithTierSwitchedOffAsync();

        await using (var other = new HeldAdvisoryLock(_conn, 0x746F62735F726D31)) // "tobs_rm1", another run's
        {
            Assert.True((await other.TryHoldAsync()).Held);

            await Assert.ThrowsAsync<ReadmitInProgressException>(() => Readmission().RunAsync(new QuarantineReadmitOptions()));
            Assert.Equal(ReadmitOutcome.WouldReadmit,
                Assert.Single((await Readmission().RunAsync(new QuarantineReadmitOptions(DryRun: true))).Groups).Outcome);
            Assert.Equal(0, await SpansAsync(project));
        }

        Assert.Equal(ReadmitOutcome.Readmitted, Assert.Single((await Readmission().RunAsync(new QuarantineReadmitOptions())).Groups).Outcome);
        Assert.Equal(3, await SpansAsync(project));
    }

    // The tier takes the Postgres part and then refuses the ClickHouse write for now; the evaluator is restarted
    // without the tier and quarantines what the item owed it (TOBS-206).
    private async Task QuarantineWithTierSwitchedOffAsync()
    {
        await Assert.ThrowsAsync<TransientStoreException>(() => Evaluator(Spool(), Tiered(new Flaky(fx.Sink, failBefore: 1))).DrainAsync());
        var stats = await Evaluator(Spool(), new MartenEventSink(_store)).DrainAsync();
        Assert.True(stats.Quarantined >= 1, stats.ToString());
        Assert.Equal(0, await AdmissionLedgerSchema.CountTelemetryOwedAsync(_conn));
    }

    private QuarantineReadmission Readmission() => new(
        _store, _conn, fx.Sink, (receipts, ct) => ClickHouseReceipts.LandedAsync(fx.ConnectionString, receipts, ct));

    // Three spans, one an error, for the project: in ClickHouse once each, under the receipt, with the rollup copy
    // counting three events and one Issue occurrence.
    private async Task AssertTierCountedOnceAsync(Guid project, string receipt)
    {
        Assert.Equal(3, await SpansAsync(project));
        Assert.Equal(3, await ClickHouseAsync(
            $"SELECT count() FROM {ClickHouseSchema.SpansTable} WHERE project_id = '{project}' AND receipt_id = '{receipt}' AND rolled_up = 1"));
        Assert.Equal(3, await ClickHouseAsync($"SELECT sum(event_count) FROM {ClickHouseRollupSchema.SignalTable} WHERE project_id = '{project}'"));
        Assert.Equal(1, await ClickHouseAsync($"SELECT sum(count) FROM {ClickHouseRollupSchema.IssueTable} WHERE project_id = '{project}'"));
    }

    // The system of record counted the item once, at its admission, and nothing since adds to it.
    private async Task AssertPostgresCountedOnceAsync(Guid project)
    {
        await using (var q = _store.QuerySession())
            Assert.Equal(1L, (await q.Query<Issue>().SingleAsync(i => i.ProjectId == project)).Count);
        Assert.Equal(3, await PostgresAsync($"SELECT coalesce(sum(event_count), 0) FROM observer.{RollupSchema.SignalTable} WHERE project_id = '{project}'"));
        Assert.Equal(1, await PostgresAsync($"SELECT coalesce(sum(count), 0) FROM observer.{RollupSchema.IssueTable} WHERE project_id = '{project}'"));
        Assert.Equal(0, await PostgresAsync($"SELECT count(*) FROM observer.{AdmissionLedgerSchema.Table} WHERE telemetry_pending"));
    }

    private async Task<(QuarantinedEvent Tier, QuarantinedEvent Content)> RecordsAsync(string receipt)
    {
        await using var q = _store.QuerySession();
        var records = (await q.Query<QuarantinedEvent>().Where(r => r.ReceiptId == receipt).ToListAsync()).OrderBy(r => r.ResourceIndex).ToList();
        Assert.Equal([0, 1], records.Select(r => r.ResourceIndex ?? -1));
        return (records[1], records[0]);
    }

    private Task<long> SpansAsync(Guid project) =>
        ClickHouseAsync($"SELECT count() FROM {ClickHouseSchema.SpansTable} WHERE project_id = '{project}'");

    private static string Key(string what) => $"tobs214-{what}-{Guid.NewGuid():N}"[..24];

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

    // A traces item with one resource per (project key, span count); the first span of each is an error.
    private static byte[] Traces(params (string ProjectKey, int Spans)[] resources)
    {
        var now = (ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
        var data = new TracesData();
        var n = 0;
        foreach (var (projectKey, count) in resources)
        {
            var resource = new Resource();
            resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, projectKey));
            resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "api"));
            resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "1.0"));
            var scope = new ScopeSpans();
            for (var i = 0; i < count; i++, n++)
            {
                var span = new Span
                {
                    TraceId = ByteString.CopyFrom(Enumerable.Repeat((byte)(n + 1), 16).ToArray()),
                    SpanId = ByteString.CopyFrom(Enumerable.Repeat((byte)(n + 1), 8).ToArray()),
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
            data.ResourceSpans.Add(new ResourceSpans { Resource = resource, ScopeSpans = { scope } });
        }
        return data.ToByteArray();
    }

    private async Task<string> EmptyDatabaseAsync()
    {
        var name = $"tobs214_empty_{Guid.NewGuid():N}";
        await using (var conn = new ClickHouseConnection(fx.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE {name}";
            await cmd.ExecuteNonQueryAsync();
        }
        return new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Database = name }.ConnectionString;
    }

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };

    private string Land(byte[] payload)
    {
        const string signal = "traces";
        var id = Guid.NewGuid().ToString("N");
        var payloadName = $"{id}.{signal}.otlp";
        File.WriteAllBytes(Path.Combine(_spoolDir, payloadName), payload);
        var env = new RawEnvelope
        {
            ReceiptId = id, ReceivedAt = DateTimeOffset.UtcNow, Source = "otlp", Signal = signal, Format = "otlp-proto",
            PayloadFile = payloadName, PayloadBytes = payload.Length,
        };
        File.WriteAllBytes(Path.Combine(_spoolDir, $"{id}.{signal}.json"), JsonSerializer.SerializeToUtf8Bytes(env));
        return id;
    }

    // ClickHouse with a fault, as the transient error an overloaded server gives: the first failBefore writes are refused
    // before they reach it, the first failAfter writes reach it and then report a failure (the answer was lost).
    private sealed class Flaky(IEventSink inner, int failBefore = 0, int failAfter = 0) : IEventSink
    {
        private int _before = failBefore;
        private int _after = failAfter;

        public bool WritesTelemetryTier => inner.WritesTelemetryTier;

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
