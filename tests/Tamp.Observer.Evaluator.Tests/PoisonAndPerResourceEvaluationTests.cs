using System.Text.Json;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator.Otlp;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.RawBucket.FileSpool;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-133 on the floor (file spool, Postgres): a log carrying U+0000 is stored sanitized instead of failing the
/// jsonb write; a write the store refuses every time is quarantined, with its bytes and error, after a bounded number
/// of attempts and ingest carries on; a lost connection is retried for as long as it lasts and quarantines nothing;
/// and an item the collector batched from several senders admits the valid resources and quarantines only the bad
/// ones, each with its own reason and its own bytes.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PoisonAndPerResourceEvaluationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private string _spoolDir = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _spoolDir = Path.Combine(Path.GetTempPath(), "tobs-poison-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_spoolDir);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
        try { Directory.Delete(_spoolDir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public async Task A_log_carrying_nul_is_stored_sanitized_and_marked()
    {
        await SeedProjectAsync("acme");
        var record = LogRecordOf("payment failed for user\0 42", severity: 17);
        record.Attributes.Add(Attr("db.statement", "SELECT '\0'"));
        Land("logs", Logs(Resource("acme", "api"), record));

        var stats = await Evaluator(Spool()).DrainAsync();

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), stats);
        Assert.Empty(Directory.GetFiles(_spoolDir));
        await using var q = _store.QuerySession();
        var log = await q.Query<IngestedLog>().SingleAsync();
        Assert.Equal("payment failed for user� 42", log.Body);
        Assert.Equal("SELECT '�'", log.Attributes["db.statement"]);
        Assert.Equal("2", log.Attributes[ResourceKeys.SanitizedChars]);
        // The error log formed an Issue from the sanitized text, which Postgres can hold too.
        var issue = await q.Query<Issue>().SingleAsync();
        Assert.Equal(log.Fingerprint, issue.Fingerprint);
        Assert.Equal(0, await q.Query<QuarantinedEvent>().CountAsync());
    }

    [Fact]
    public async Task A_write_the_store_refuses_every_time_is_quarantined_after_the_limit_and_ingest_continues()
    {
        await SeedProjectAsync("acme");
        // The store refuses one particular log every time, with a data error, as it refused U+0000 before TOBS-133.
        await ExecuteAsync("""
            CREATE FUNCTION observer.refuse_poison() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
              IF NEW.data->>'Body' = 'poison' THEN
                RAISE EXCEPTION 'refusing this log' USING ERRCODE = '22023';
              END IF;
              RETURN NEW;
            END $$;
            """);
        await using (var s = _store.LightweightSession())
        {
            // Let Marten create its log table before the trigger goes on it.
            s.Store(new IngestedLog { InstanceId = "x", ReceiptId = "x" });
            await s.SaveChangesAsync();
        }
        await ExecuteAsync("""
            DELETE FROM observer.mt_doc_ingestedlog;
            CREATE TRIGGER refuse_poison BEFORE INSERT OR UPDATE ON observer.mt_doc_ingestedlog
              FOR EACH ROW EXECUTE FUNCTION observer.refuse_poison();
            """);

        var poison = Land("logs", Logs(Resource("acme", "api"), LogRecordOf("poison")));
        Land("logs", Logs(Resource("acme", "api"), LogRecordOf("fine")));
        var evaluator = Evaluator(Spool(maxAttempts: 3));

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var thrown = await Assert.ThrowsAnyAsync<Exception>(() => evaluator.DrainAsync());
            Assert.False(IngestFailures.IsTransient(thrown));
        }

        // The fourth drain quarantines the poison item and admits the one behind it.
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 1), await evaluator.DrainAsync());
        Assert.Empty(Directory.GetFiles(_spoolDir));

        await using var q = _store.QuerySession();
        Assert.Equal("fine", (await q.Query<IngestedLog>().SingleAsync()).Body);
        var quarantined = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Equal(poison.ReceiptId, quarantined.ReceiptId);
        Assert.Contains("failed 3 times without being consumed (limit 3)", quarantined.Reason);
        Assert.Contains("refusing this log", quarantined.Reason);
        Assert.Null(quarantined.ResourceIndex);
        Assert.Equal(1, quarantined.RecordCount);
        var kept = await QuarantinePayloads.ReadAsync(_conn, quarantined.Id);
        Assert.NotNull(kept);
        Assert.Equal(poison.Payload, kept.Payload); // the whole item, as it landed, for replay
    }

    [Fact]
    public async Task A_lost_connection_is_retried_without_counting_and_the_item_lands_once_the_store_is_back()
    {
        await SeedProjectAsync("acme");
        Land("logs", Logs(Resource("acme", "api"), LogRecordOf("written after the outage")));
        // Nothing listens on port 1: every write is refused at the socket, as when Postgres is down.
        var down = new NpgsqlConnectionStringBuilder(_conn) { Port = 1, Timeout = 2 }.ConnectionString;
        using var unreachable = ObserverStore.For(down);
        var sink = new SwitchableSink(new MartenEventSink(unreachable));
        var evaluator = Evaluator(Spool(maxAttempts: 2), sink);

        // Far more failed drains than the limit.
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var thrown = await Assert.ThrowsAnyAsync<Exception>(() => evaluator.DrainAsync());
            Assert.True(IngestFailures.IsTransient(thrown), thrown.ToString());
        }
        Assert.Equal(2, Directory.GetFiles(_spoolDir).Length); // still waiting, not quarantined

        sink.Inner = new MartenEventSink(_store);
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());
        await using var q = _store.QuerySession();
        Assert.Equal("written after the outage", (await q.Query<IngestedLog>().SingleAsync()).Body);
        Assert.Equal(0, await q.Query<QuarantinedEvent>().CountAsync());
    }

    [Fact]
    public async Task A_batched_item_admits_the_valid_resources_and_quarantines_only_the_bad_ones()
    {
        await SeedProjectAsync("acme");
        // One landed item, as the collector's batch processor merges three senders' requests: a project that does
        // not exist, a valid one with three logs, and a valid project with no service.name.
        var ghost = new ResourceLogs
        {
            Resource = Resource("ghost", "intruder"),
            ScopeLogs = { new ScopeLogs { LogRecords = { LogRecordOf("from nowhere") } } },
        };
        var valid = new ResourceLogs
        {
            Resource = Resource("acme", "api"),
            ScopeLogs = { new ScopeLogs { LogRecords = { LogRecordOf("one"), LogRecordOf("two"), LogRecordOf("three") } } },
        };
        var nameless = new ResourceLogs
        {
            Resource = Resource("acme", service: null),
            ScopeLogs = { new ScopeLogs { LogRecords = { LogRecordOf("unnamed a"), LogRecordOf("unnamed b") } } },
        };
        var landed = Land("logs", new LogsData { ResourceLogs = { ghost, valid, nameless } }.ToByteArray());

        var stats = await Evaluator(Spool()).DrainAsync();

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 2), stats);
        Assert.Empty(Directory.GetFiles(_spoolDir));
        await using var q = _store.QuerySession();
        Assert.Equal(["one", "three", "two"], (await q.Query<IngestedLog>().ToListAsync()).Select(l => l.Body!).Order());
        Assert.Equal("api", (await q.Query<Service>().SingleAsync()).ServiceName);

        var quarantined = (await q.Query<QuarantinedEvent>().ToListAsync()).OrderBy(e => e.ResourceIndex).ToList();
        Assert.Equal(2, quarantined.Count);
        Assert.All(quarantined, e => Assert.Equal(landed.ReceiptId, e.ReceiptId));
        Assert.Equal(
            (0, "unknown project 'ghost'", "ghost", "intruder", 1),
            (quarantined[0].ResourceIndex!.Value, quarantined[0].Reason, quarantined[0].ClaimedProjectKey, quarantined[0].ClaimedServiceName, quarantined[0].RecordCount));
        Assert.Equal(
            (2, "missing service.name", "acme", (string?)null, 2),
            (quarantined[1].ResourceIndex!.Value, quarantined[1].Reason, quarantined[1].ClaimedProjectKey, quarantined[1].ClaimedServiceName, quarantined[1].RecordCount));

        // Each keeps exactly its own resource, as a payload that replays as an ordinary logs item.
        var ghostBytes = await QuarantinePayloads.ReadAsync(_conn, quarantined[0].Id);
        Assert.NotNull(ghostBytes);
        Assert.Equal("logs", ghostBytes.Signal);
        Assert.Equal(new LogsData { ResourceLogs = { ghost } }, LogsData.Parser.ParseFrom(ghostBytes.Payload));
        Assert.Equal(ghostBytes.Payload.Length, quarantined[0].PayloadBytes);
        var namelessBytes = await QuarantinePayloads.ReadAsync(_conn, quarantined[1].Id);
        Assert.Equal(new LogsData { ResourceLogs = { nameless } }, LogsData.Parser.ParseFrom(namelessBytes!.Payload));
    }

    [Fact]
    public async Task An_item_written_again_after_a_lost_acknowledgement_keeps_one_quarantine_record_per_resource()
    {
        await SeedProjectAsync("acme");
        var item = new LogsData
        {
            ResourceLogs =
            {
                new ResourceLogs { Resource = Resource("ghost", "x"), ScopeLogs = { new ScopeLogs { LogRecords = { LogRecordOf("a") } } } },
                new ResourceLogs { Resource = Resource("acme", "api"), ScopeLogs = { new ScopeLogs { LogRecords = { LogRecordOf("b") } } } },
            },
        }.ToByteArray();
        var envelope = new RawEnvelope { ReceiptId = "same-receipt", ReceivedAt = DateTimeOffset.UtcNow, Signal = "logs" };

        // The same item delivered twice: its acknowledgement was lost after the commit.
        var bucket = new ListBucket(new RawBucketItem(envelope, item, "h1"), new RawBucketItem(envelope, item, "h2"));
        await Evaluator(bucket).DrainAsync();

        await using var q = _store.QuerySession();
        var record = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Equal(QuarantineIds.For("same-receipt", 0), record.Id);
    }

    [Fact]
    public async Task A_whole_item_that_does_not_parse_is_quarantined_with_its_bytes()
    {
        var garbage = Land("traces", [0xFF, 0xFF, 0xFF, 0x01]);

        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), await Evaluator(Spool()).DrainAsync());

        await using var q = _store.QuerySession();
        var record = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.StartsWith("unparseable OTLP payload", record.Reason);
        Assert.Null(record.ResourceIndex);
        Assert.Equal(garbage.Payload, (await QuarantinePayloads.ReadAsync(_conn, record.Id))!.Payload);
    }

    /// <summary>
    /// TOBS-181: a quarantined payload is kept with its credential-bearing attributes gated, as admitted telemetry's
    /// are: a rejected resource and a whole item the bucket gave up on alike. The keys stay, the values never reach
    /// the stored bytes, and everything else is kept for replay.
    /// </summary>
    [Fact]
    public async Task A_quarantined_payload_is_stored_with_its_sensitive_attributes_gated()
    {
        const string secret = "Bearer quarantined-secret-value";
        LogsData ItemWithSecret(string projectKey)
        {
            var record = LogRecordOf("rejected with a secret");
            record.Attributes.Add(Attr("http.request.header.authorization", secret));
            record.Attributes.Add(Attr("http.route", "/login"));
            return new LogsData
            {
                ResourceLogs = { new ResourceLogs { Resource = Resource(projectKey, "api"), ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
            };
        }

        // One resource rejected for its unknown project, and one whole item the bucket gave up on.
        var rejected = new RawBucketItem(
            new RawEnvelope { ReceiptId = "rejected-resource", ReceivedAt = DateTimeOffset.UtcNow, Signal = "logs" },
            ItemWithSecret("ghost").ToByteArray(), "h1");
        var givenUp = new RawBucketItem(
            new RawEnvelope { ReceiptId = "given-up", ReceivedAt = DateTimeOffset.UtcNow, Signal = "logs" },
            ItemWithSecret("acme").ToByteArray(), "h2", QuarantineReason: "failed 3 times without being consumed");

        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 2), await Evaluator(new ListBucket(rejected, givenUp)).DrainAsync());

        await using var q = _store.QuerySession();
        foreach (var id in new[] { QuarantineIds.For("rejected-resource", 0), QuarantineIds.For("given-up", null) })
        {
            var record = await q.LoadAsync<QuarantinedEvent>(id);
            Assert.NotNull(record);
            var kept = await QuarantinePayloads.ReadAsync(_conn, id);
            Assert.NotNull(kept);
            Assert.Equal(kept.Payload.Length, record.PayloadBytes);
            Assert.DoesNotContain(secret, System.Text.Encoding.UTF8.GetString(kept.Payload));
            var log = LogsData.Parser.ParseFrom(kept.Payload).ResourceLogs.Single().ScopeLogs.Single().LogRecords.Single();
            Assert.Equal(AttributeRedaction.NotCaptured, log.Attributes.Single(a => a.Key == "http.request.header.authorization").Value.StringValue);
            Assert.Equal("/login", log.Attributes.Single(a => a.Key == "http.route").Value.StringValue);
            Assert.Equal("rejected with a secret", log.Body.StringValue);
        }
    }

    private IngestEvaluator Evaluator(IRawBucketReader bucket, IEventSink? sink = null) =>
        new(_store, bucket, sink ?? new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);

    private FileSpoolRawBucketReader Spool(int maxAttempts = FileSpoolRawBucketReader.DefaultMaxAttempts) =>
        new(_spoolDir) { MaxAttempts = maxAttempts, RetryBackoff = TimeSpan.Zero };

    private async Task SeedProjectAsync(string key)
    {
        await using var s = _store.LightweightSession();
        s.Store(new Project { Key = key, Name = key, CreatedAtUtc = DateTimeOffset.UtcNow });
        await s.SaveChangesAsync();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static Resource Resource(string projectKey, string? service)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, projectKey));
        if (service is not null)
            resource.Attributes.Add(Attr(ResourceKeys.ServiceName, service));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "1.0"));
        return resource;
    }

    private static LogRecord LogRecordOf(string body, int severity = 9) => new()
    {
        TimeUnixNano = 2000,
        SeverityNumber = severity,
        SeverityText = severity >= 17 ? "ERROR" : "INFO",
        Body = new AnyValue { StringValue = body },
    };

    private static byte[] Logs(Resource resource, LogRecord record) => new LogsData
    {
        ResourceLogs = { new ResourceLogs { Resource = resource, ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
    }.ToByteArray();

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };

    private sealed record Landed(string ReceiptId, byte[] Payload);

    private Landed Land(string signal, byte[] payload)
    {
        // Received-at a moment apart, so arrival order is the landing order.
        Thread.Sleep(5);
        var id = Guid.NewGuid().ToString("N");
        var payloadName = $"{id}.{signal}.otlp";
        File.WriteAllBytes(Path.Combine(_spoolDir, payloadName), payload);
        var env = new RawEnvelope
        {
            ReceiptId = id,
            ReceivedAt = DateTimeOffset.UtcNow,
            Source = "otlp",
            Signal = signal,
            Format = "otlp-proto",
            PayloadFile = payloadName,
            PayloadBytes = payload.Length,
        };
        File.WriteAllBytes(Path.Combine(_spoolDir, $"{id}.{signal}.json"), JsonSerializer.SerializeToUtf8Bytes(env));
        return new Landed(id, payload);
    }

    // Delegates to whichever sink is current: the store down, then the store back.
    private sealed class SwitchableSink(IEventSink inner) : IEventSink
    {
        public IEventSink Inner { get; set; } = inner;
        public bool WritesTelemetryTier => Inner.WritesTelemetryTier;
        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default) => Inner.WriteAsync(batch, ct);
    }

    private sealed class ListBucket(params RawBucketItem[] items) : IRawBucketReader
    {
        private bool _read;

        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default)
        {
            IReadOnlyList<RawBucketItem> result = _read ? [] : items;
            _read = true;
            return Task.FromResult(result);
        }

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default) => Task.CompletedTask;
    }
}
