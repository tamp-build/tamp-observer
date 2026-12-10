using System.Text.Json;
using ClickHouse.Client.ADO;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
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
/// TOBS-133 on the ClickHouse telemetry tier, through the real evaluator, file spool and composite sink (entities and
/// quarantine in Postgres, telemetry in ClickHouse): a batched item admits its valid resource, with its U+0000
/// sanitized exactly as on Postgres, and quarantines only the bad resource; a write ClickHouse refuses every time is
/// quarantined after the limit while ingest carries on; and ClickHouse being unreachable is retried for as long as it
/// lasts and quarantines nothing.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class PoisonAndPerResourceTierTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private string _spoolDir = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _spoolDir = Path.Combine(Path.GetTempPath(), "tobs-ch-poison-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_spoolDir);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
        try { Directory.Delete(_spoolDir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public async Task A_batched_item_lands_its_valid_resource_sanitized_in_ClickHouse_and_quarantines_the_other()
    {
        var project = await SeedProjectAsync("tobs133-ch-mixed");
        var dirty = LogRecordOf("card\0declined");
        dirty.Attributes.Add(Attr("note", "\0"));
        var item = new LogsData
        {
            ResourceLogs =
            {
                new ResourceLogs { Resource = Resource("tobs133-ghost", "x"), ScopeLogs = { new ScopeLogs { LogRecords = { LogRecordOf("lost") } } } },
                new ResourceLogs { Resource = Resource("tobs133-ch-mixed", "api"), ScopeLogs = { new ScopeLogs { LogRecords = { dirty } } } },
            },
        };
        Land(item.ToByteArray());

        var stats = await Evaluator(Spool(), Tiered(fx.Sink)).DrainAsync();

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 1), stats);
        var (body, attributes) = Assert.Single(await LogsAsync(fx.ConnectionString, project));
        Assert.Equal("card�declined", body);
        var attrs = JsonSerializer.Deserialize<Dictionary<string, string>>(attributes)!;
        Assert.Equal("�", attrs["note"]);
        Assert.Equal("2", attrs[ResourceKeys.SanitizedChars]);

        await using var q = _store.QuerySession();
        var quarantined = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Equal((0, "tobs133-ghost"), (quarantined.ResourceIndex, quarantined.ClaimedProjectKey));
        Assert.NotNull(await QuarantinePayloads.ReadAsync(_conn, quarantined.Id));
    }

    [Fact]
    public async Task A_write_ClickHouse_refuses_every_time_is_quarantined_after_the_limit_and_ingest_continues()
    {
        var project = await SeedProjectAsync("tobs133-ch-poison");
        // A database with no telemetry tables: ClickHouse answers UNKNOWN_TABLE, the same on every attempt.
        var broken = await EmptyDatabaseAsync();
        var poison = Land(Logs("tobs133-ch-poison", LogRecordOf("poison")));
        Land(Logs("tobs133-ch-poison", LogRecordOf("fine")));
        var sink = new RoutingSink(poison, Tiered(new ClickHouseEventSink(broken)), Tiered(fx.Sink));
        var evaluator = Evaluator(Spool(maxAttempts: 2), sink);

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var thrown = await Assert.ThrowsAnyAsync<Exception>(() => evaluator.DrainAsync());
            Assert.False(IngestFailures.IsTransient(thrown), thrown.ToString());
        }
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 1), await evaluator.DrainAsync());

        Assert.Empty(Directory.GetFiles(_spoolDir));
        Assert.Equal(["fine"], (await LogsAsync(fx.ConnectionString, project)).Select(l => l.Body));
        await using var q = _store.QuerySession();
        var quarantined = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Equal(poison, quarantined.ReceiptId);
        Assert.Contains("failed 2 times", quarantined.Reason);
        Assert.Contains("ClickHouseServerException", quarantined.Reason);
    }

    [Fact]
    public async Task ClickHouse_being_unreachable_is_retried_without_counting_and_lands_once_it_is_back()
    {
        var project = await SeedProjectAsync("tobs133-ch-outage");
        Land(Logs("tobs133-ch-outage", LogRecordOf("after the outage")));
        // Nothing listens on port 1: every insert is refused at the socket.
        var down = new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Port = 1 }.ConnectionString;
        var sink = new SwitchableSink(Tiered(new ClickHouseEventSink(down)));
        var evaluator = Evaluator(Spool(maxAttempts: 2), sink);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var thrown = await Assert.ThrowsAnyAsync<Exception>(() => evaluator.DrainAsync());
            Assert.True(IngestFailures.IsTransient(thrown), thrown.ToString());
        }
        Assert.Equal(2, Directory.GetFiles(_spoolDir).Length);

        sink.Inner = Tiered(fx.Sink);
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());
        Assert.Equal(["after the outage"], (await LogsAsync(fx.ConnectionString, project)).Select(l => l.Body));
        await using var q = _store.QuerySession();
        Assert.Equal(0, await q.Query<QuarantinedEvent>().CountAsync());
    }

    private IEventSink Tiered(IEventSink clickHouse) => new CompositeTieredEventSink(new MartenEventSink(_store), clickHouse);

    private IngestEvaluator Evaluator(IRawBucketReader bucket, IEventSink sink) =>
        new(_store, bucket, sink, NullLogger<IngestEvaluator>.Instance);

    private FileSpoolRawBucketReader Spool(int maxAttempts = FileSpoolRawBucketReader.DefaultMaxAttempts) =>
        new(_spoolDir) { MaxAttempts = maxAttempts, RetryBackoff = TimeSpan.Zero };

    private async Task<Guid> SeedProjectAsync(string key)
    {
        var project = new Project { Key = key, Name = key, CreatedAtUtc = DateTimeOffset.UtcNow };
        await using var s = _store.LightweightSession();
        s.Store(project);
        await s.SaveChangesAsync();
        return project.Id;
    }

    private async Task<string> EmptyDatabaseAsync()
    {
        var name = $"tobs133_empty_{Guid.NewGuid():N}";
        await using (var conn = new ClickHouseConnection(fx.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE {name}";
            await cmd.ExecuteNonQueryAsync();
        }
        return new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Database = name }.ConnectionString;
    }

    private static async Task<List<(string Body, string Attributes)>> LogsAsync(string connectionString, Guid project)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT body, attributes FROM {ClickHouseSchema.LogsTable} WHERE project_id = '{project}' ORDER BY body";
        await using var r = await cmd.ExecuteReaderAsync();
        var rows = new List<(string, string)>();
        while (await r.ReadAsync())
            rows.Add((r.GetString(0), r.GetString(1)));
        return rows;
    }

    private static Resource Resource(string projectKey, string service)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, projectKey));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, service));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "1.0"));
        return resource;
    }

    private static LogRecord LogRecordOf(string body) => new()
    {
        TimeUnixNano = (ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L),
        SeverityNumber = 9,
        SeverityText = "INFO",
        Body = new AnyValue { StringValue = body },
    };

    private static byte[] Logs(string projectKey, LogRecord record) => new LogsData
    {
        ResourceLogs = { new ResourceLogs { Resource = Resource(projectKey, "api"), ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
    }.ToByteArray();

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };

    private string Land(byte[] payload)
    {
        Thread.Sleep(5); // arrival order is landing order
        var id = Guid.NewGuid().ToString("N");
        var payloadName = $"{id}.logs.otlp";
        File.WriteAllBytes(Path.Combine(_spoolDir, payloadName), payload);
        var env = new RawEnvelope
        {
            ReceiptId = id, ReceivedAt = DateTimeOffset.UtcNow, Source = "otlp", Signal = "logs", Format = "otlp-proto",
            PayloadFile = payloadName, PayloadBytes = payload.Length,
        };
        File.WriteAllBytes(Path.Combine(_spoolDir, $"{id}.logs.json"), JsonSerializer.SerializeToUtf8Bytes(env));
        return id;
    }

    // Sends the one poison item to a sink that refuses it, and everything else to the working tier.
    private sealed class RoutingSink(string poisonReceipt, IEventSink refusing, IEventSink working) : IEventSink
    {
        public bool WritesTelemetryTier => working.WritesTelemetryTier;
        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default) =>
            (batch.BatchId == poisonReceipt ? refusing : working).WriteAsync(batch, ct);
    }

    private sealed class SwitchableSink(IEventSink inner) : IEventSink
    {
        public IEventSink Inner { get; set; } = inner;
        public bool WritesTelemetryTier => Inner.WritesTelemetryTier;
        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default) => Inner.WriteAsync(batch, ct);
    }
}
