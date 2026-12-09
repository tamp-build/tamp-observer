using ClickHouse.Client.ADO;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Testcontainers.ClickHouse;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>One real ClickHouse (Testcontainers) for the Storage and health report on the ClickHouse tier.</summary>
public sealed class ClickHouseFixture : IAsyncLifetime
{
    private readonly ClickHouseContainer _clickhouse =
        new ClickHouseBuilder("clickhouse/clickhouse-server:24.8-alpine").Build();

    public string ConnectionString { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _clickhouse.StartAsync();
        ConnectionString = _clickhouse.GetConnectionString();
    }

    public Task DisposeAsync() => _clickhouse.DisposeAsync().AsTask();

    /// <summary>A database of its own with the tier's schema ensured, as the evaluator leaves it.</summary>
    public async Task<string> CreateEnsuredDatabaseAsync()
    {
        var name = $"health_{Guid.NewGuid():N}";
        await using (var conn = new ClickHouseConnection(ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE {name}";
            await cmd.ExecuteNonQueryAsync();
        }
        var db = new ClickHouseConnectionStringBuilder(ConnectionString) { Database = name }.ConnectionString;
        await ClickHouseSchema.EnsureAsync(db);
        return db;
    }
}

/// <summary>
/// The retention section of the Storage and health report on the ClickHouse tier (TOBS-173), against a real Postgres
/// and ClickHouse written the way the evaluator writes them there (<see cref="CompositeTieredEventSink"/>): spans and
/// logs are described from ClickHouse, which holds them, not from the Postgres tables the evaluator leaves empty; the
/// rollup is listed in both stores, since each keeps a copy; what only Postgres holds stays Postgres's.
/// </summary>
[Trait("Category", "Integration")]
public sealed class HealthReportClickHouseIntegrationTests(PostgresFixture pg, ClickHouseFixture ch)
    : IClassFixture<PostgresFixture>, IClassFixture<ClickHouseFixture>, IAsyncLifetime
{
    private IDocumentStore _docs = null!;
    private string _conn = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _docs = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _docs.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private static long Nano(DateTimeOffset t) => t.ToUnixTimeMilliseconds() * 1_000_000L;

    [Fact]
    public async Task Spans_logs_and_the_rollup_copy_are_read_from_clickhouse_on_that_tier()
    {
        await ObserverSchema.ApplyAsync(_docs, _conn);
        var chConn = await ch.CreateEnsuredDatabaseAsync();
        // Whole milliseconds, so received times read back exactly as written.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var (project, service, version) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        var spanReceived = now.AddDays(-6);
        var logReceived = now.AddDays(-2);
        var span = new IngestedSpan
        {
            Id = Guid.NewGuid(), ProjectId = project, ServiceId = service, VersionId = version, TraceId = "t1", SpanId = "s1", Name = "op",
            StartUnixNano = Nano(now), EndUnixNano = Nano(now) + 5, DurationNano = 5, ReceiptId = "r1", ReceivedAt = spanReceived,
        };
        var log = new IngestedLog
        {
            Id = Guid.NewGuid(), ProjectId = project, ServiceId = service, VersionId = version, TimeUnixNano = Nano(now), SeverityNumber = 9,
            SeverityText = "INFO", Body = "b", ReceiptId = "r2", ReceivedAt = logReceived,
        };
        var bucket = Nano(now.AddDays(-10)) / HealthLogic.RollupBucketNano * HealthLogic.RollupBucketNano;
        var rollup = new RollupDelta(
            [new SignalRollupRow(project, service, "span", bucket, 1, 0, 10, LatencyHistogram.Empty(), LatencyHistogram.Empty())],
            [], [], []);
        var quarantinedAt = now.AddDays(-1);
        var quarantined = new QuarantinedResource(new QuarantinedEvent
        {
            Id = Guid.NewGuid(), ReceiptId = "r3", ReceivedAt = quarantinedAt, QuarantinedAt = quarantinedAt, Signal = "logs",
            Reason = "unknown project 'ghost'", ResourceIndex = 0, RecordCount = 1, PayloadBytes = 3,
        }, Payload: [1, 2, 3]);

        // The evaluator's write on this tier: entities, the rollup and quarantine to Postgres; spans, logs and a copy of
        // the rollup to ClickHouse.
        var sink = new CompositeTieredEventSink(new MartenEventSink(_docs), new ClickHouseEventSink(chConn));
        await sink.WriteAsync(new AdmittedBatch([], [], [], [span], [log], [], rollup, Quarantined: [quarantined]));
        var status = await RetentionRunner.RunOnceAsync(_conn, _docs,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1),
                QuarantinePayloads: TimeSpan.FromDays(30), QuarantinePayloadMaxBytes: 1024L * 1024 * 1024,
                Quarantine: TimeSpan.FromDays(90)), now);
        Assert.Null(status.LastError);

        var view = await HealthReport.BuildAsync(
            _conn, valkeyConn: null, "clickhouse", chConn, _docs, new FakeObservabilityStore(), "1h", CancellationToken.None);
        var rows = view.Retention.Types;

        Assert.Equal(
            new[]
            {
                ("spans", "clickhouse"), ("logs", "clickhouse"), ("metrics", "postgres"), ("rollup", "clickhouse"),
                ("rollup", "postgres"), ("health-events", "postgres"), ("alerts", "postgres"), ("replay", "postgres"),
                ("quarantine", "postgres"), ("quarantine-payloads", "postgres"),
            },
            rows.Select(t => (t.Type, t.Store)));

        var spans = rows.Single(t => t is { Type: "spans", Store: "clickhouse" });
        Assert.Equal((30, "ok", spanReceived), (spans.KeepDays!.Value, spans.Status, spans.Oldest!.Value));
        Assert.Equal(await PartBytesAsync(chConn, ClickHouseSchema.SpansTable), spans.SizeBytes);
        Assert.True(spans.SizeBytes > 0);
        var logs = rows.Single(t => t is { Type: "logs", Store: "clickhouse" });
        Assert.Equal((30, "ok", logReceived), (logs.KeepDays!.Value, logs.Status, logs.Oldest!.Value));

        foreach (var store in new[] { "clickhouse", "postgres" })
        {
            var copy = rows.Single(t => t.Type == "rollup" && t.Store == store);
            Assert.Equal((90, "ok", bucket), (copy.KeepDays!.Value, copy.Status, copy.Oldest!.Value.ToUnixTimeMilliseconds() * 1_000_000L));
            Assert.True(copy.SizeBytes > 0);
        }

        var kept = rows.Single(t => t.Type == RetentionInventory.QuarantinePayloads);
        Assert.Equal((30, 1024L * 1024 * 1024, "ok", quarantinedAt), (kept.KeepDays!.Value, kept.CapBytes!.Value, kept.Status, kept.Oldest!.Value));
        Assert.True(kept.SizeBytes > 0);
    }

    [Fact]
    public async Task What_postgres_still_holds_of_spans_is_listed_beside_clickhouse()
    {
        // Spans written to Postgres before the tier was dialed up are still there until retention removes them.
        await ObserverSchema.ApplyAsync(_docs, _conn);
        var chConn = await ch.CreateEnsuredDatabaseAsync();
        var received = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddDays(-4).ToUnixTimeMilliseconds());
        var before = new IngestedSpan
        {
            Id = Guid.NewGuid(), ProjectId = Guid.NewGuid(), ServiceId = Guid.NewGuid(), VersionId = Guid.NewGuid(), TraceId = "t", SpanId = "s",
            Name = "op", StartUnixNano = 1, EndUnixNano = 2, DurationNano = 1, ReceiptId = "r", ReceivedAt = received,
        };
        await new MartenEventSink(_docs).WriteAsync(new AdmittedBatch([], [], [], [before], [], []));

        var view = await HealthReport.BuildAsync(
            _conn, valkeyConn: null, "clickhouse", chConn, _docs, new FakeObservabilityStore(), "1h", CancellationToken.None);

        var spans = view.Retention.Types.Where(t => t.Type == "spans").ToList();
        Assert.Equal(new[] { "clickhouse", "postgres" }, spans.Select(t => t.Store));
        Assert.Null(spans[0].Oldest); // nothing written to ClickHouse yet
        Assert.Equal(received, spans[1].Oldest);
        // Logs: Postgres holds none, so only ClickHouse's row is listed.
        Assert.Equal(new[] { "clickhouse" }, view.Retention.Types.Where(t => t.Type == "logs").Select(t => t.Store));
    }

    private static async Task<long> PartBytesAsync(string connectionString, string table)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT toInt64(sum(bytes_on_disk)) FROM system.parts WHERE database = currentDatabase() AND active AND table = '{table}'";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }
}
