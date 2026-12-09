using Tamp.Observer.Tests.Shared;
using Marten;
using StackExchange.Redis;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The whole Storage and health report against a real Postgres and Valkey (TOBS-33): the rollup-backed KPIs and
/// history, the retention section from a real scheduler pass, the Postgres tier stats and the raw-bucket stream.
/// Proves the I/O half of <see cref="HealthReport"/> reads what the evaluator writes, and degrades to "not
/// collected" rather than failing when a source is missing.
/// </summary>
[Trait("Category", "Integration")]
public sealed class HealthReportIntegrationTests(PostgresFixture pg, ValkeyFixture valkey)
    : IClassFixture<PostgresFixture>, IClassFixture<ValkeyFixture>, IAsyncLifetime
{
    private IDocumentStore _docs = null!;
    private string _conn = null!;

    public async Task InitializeAsync()
    {
        // A database of its own per test: one test reads a fresh install with no rollup schema at all.
        _conn = await pg.CreateDatabaseAsync();
        _docs = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _docs.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private static long[] Waits(long nanos, int count)
    {
        var h = LatencyHistogram.Empty();
        for (var i = 0; i < count; i++) LatencyHistogram.Observe(h, nanos);
        return h;
    }

    [Fact]
    public async Task Report_reads_the_rollup_retention_postgres_and_valkey()
    {
        // Every table up front, as a started process has them (TOBS-152): the sink, the retention pass and the report
        // below then only read and write rows, and never create a table between them.
        await ObserverSchema.ApplyAsync(_docs, _conn);
        // Two minutes back is inside both the 15 min KPI window and the 1 h history, and is a whole minute.
        var bucket = HealthLogic.CompleteWindow(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(2)).StartUnixNano;
        var rows = new[]
        {
            new SignalRollupRow(Guid.NewGuid(), Guid.NewGuid(), "span", bucket, 90, 9, 900,
                LatencyHistogram.Empty(), LatencyHistogram.Empty(), Waits(2_000_000_000, 90), 3_000_000_000),
            new SignalRollupRow(Guid.NewGuid(), Guid.NewGuid(), "log", bucket, 45, 0, 450,
                LatencyHistogram.Empty(), LatencyHistogram.Empty()),
        };
        await new MartenEventSink(_docs).WriteAsync(new AdmittedBatch([], [], [], [], [], [], new RollupDelta(rows, [], [], [])));
        await RetentionRunner.RunOnceAsync(_conn, _docs,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1)), DateTimeOffset.UtcNow);

        // A raw stream with one delivered-but-unacked entry in the evaluator group.
        var valkeyConn = valkey.ConnectionString; // only this test touches Valkey
        await using (var mux = await ConnectionMultiplexer.ConnectAsync(valkeyConn))
        {
            var db = mux.GetDatabase();
            await db.StreamAddAsync("tamp.observer.raw", "payload", "x");
            await db.StreamCreateConsumerGroupAsync("tamp.observer.raw", "evaluator", "0-0");
            await db.StreamReadGroupAsync("tamp.observer.raw", "evaluator", "worker-1", ">", 1);
        }

        var view = await HealthReport.BuildAsync(
            _conn, valkeyConn, "postgres", clickHouseConn: null, _docs, new MartenObservabilityStore(_docs, _conn), "1h", CancellationToken.None);

        Assert.Equal("healthy", view.OverallStatus);
        Assert.Equal(0.15, view.Kpis.IngestRatePerSec); // 135 events over 900 s
        Assert.InRange(view.Kpis.FreshnessP95Sec!.Value, 1.0, 2.2);

        var history = Assert.IsType<HealthHistory>(view.History);
        Assert.Equal("1h", history.Window);
        Assert.Equal(60, history.BucketSeconds);
        Assert.Equal(60, history.FreshnessP95Sec.Count);
        Assert.Equal(1.5, history.Throughput.Single(t => t.Signal == "span").PerSecond!.Sum());
        Assert.Equal(0.75, history.Throughput.Single(t => t.Signal == "log").PerSecond!.Sum());
        Assert.Equal(3.0, history.RawBucketWaitMaxSec.Single(v => v is not null));

        Assert.Equal("ok", view.Retention.Status);
        Assert.Equal(60, view.Retention.IntervalMinutes);
        var rollup = view.Retention.Types.Single(t => t.Type == "rollup");
        Assert.Equal(90, rollup.KeepDays);
        Assert.True(rollup.SizeBytes > 0);
        Assert.NotNull(rollup.Oldest);
        Assert.Equal(30, view.Retention.Types.Single(t => t.Type == "spans").KeepDays);

        Assert.NotNull(view.Postgres);
        var stream = Assert.Single(view.Valkey!.Streams);
        Assert.Equal((1L, 1L, 1, 1), (stream.Length, stream.Pending, stream.Consumers, stream.ConsumersExpected));
        Assert.Equal(6, view.Components.Count);
    }

    [Fact]
    public async Task Report_without_a_rollup_or_valkey_says_not_collected_instead_of_failing()
    {
        // No rollup schema and no retention pass: a fresh install before the evaluator first booted. ClickHouse is
        // configured but nothing answers at its address, and the report does not wait out the client's own two-minute
        // timeout for it.
        var started = System.Diagnostics.Stopwatch.StartNew();
        var view = await HealthReport.BuildAsync(
            _conn, valkeyConn: null, "duckdb", UnreachableClickHouse, _docs, new FakeObservabilityStore(), "24h", CancellationToken.None);
        Assert.True(started.Elapsed < HealthReport.ClickHouseInventoryTimeout + TimeSpan.FromSeconds(20), $"took {started.Elapsed}");

        // Valkey is optional: not configured reads as off (never critical), so a default install is healthy.
        Assert.Equal("healthy", view.OverallStatus);
        Assert.Equal("off", view.Components.Single(c => c.Name == "Valkey").Status);
        Assert.Equal(("off", StageReasons.NotConfigured), (view.Pipeline.Single(p => p.Name == "Valkey streams").Status, view.Pipeline.Single(p => p.Name == "Valkey streams").Reason));
        Assert.Null(view.Valkey);
        Assert.Null(view.Kpis.IngestRatePerSec);
        Assert.Null(view.Kpis.FreshnessP95Sec);
        Assert.Null(view.History);
        Assert.Equal("off", view.Retention.Status);
        Assert.All(view.Retention.Types, t => Assert.Null(t.KeepDays));
        Assert.True(view.Tiers.DuckDb);
        Assert.Equal(new StorageTiers(Valkey: false, ReadStore: "duckdb", DuckDb: true, ClickHouse: true), view.Tiers);
        Assert.Equal("ok", view.Pipeline.Single(p => p.Name == "ClickHouse").Status);
        Assert.Equal((0L, 0L, 0L), (view.Kpis.Rejected24h, view.Kpis.RejectedRecords24h, view.Kpis.DeadLetters));
        // TOBS-173: the tier's rows say it could not be read, rather than "no records" or Postgres's empty tables.
        var tierRows = view.Retention.Types.Where(t => t.Store == HealthLogic.ClickHouseStore).ToList();
        Assert.Equal(new[] { "spans", "logs", "rollup" }, tierRows.Select(t => t.Type));
        Assert.All(tierRows, t => Assert.Equal(("off", HealthLogic.ClickHouseUnreadableNote), (t.Status, t.Note)));
        Assert.DoesNotContain(view.Retention.Types, t => t.Store == HealthLogic.PostgresStore && t.Type is "spans" or "logs");
    }

    // A ClickHouse address nothing listens on.
    private const string UnreachableClickHouse = "Host=127.0.0.1;Port=9;Username=default;Password=";

    /// <summary>TOBS-133: the rejected count is one per quarantined resource or whole item, with the records in them
    /// counted alongside, so a batched item that lost one resource reads as one rejected resource of its own size, not
    /// as the whole item.</summary>
    [Fact]
    public async Task Report_counts_each_rejected_resource_and_the_records_in_it()
    {
        var now = DateTimeOffset.UtcNow;
        QuarantinedResource Rejected(DateTimeOffset at, int? index, int records) => new(new QuarantinedEvent
        {
            Id = Guid.NewGuid(), ReceiptId = "r1", ReceivedAt = at, QuarantinedAt = at, Signal = "logs",
            Reason = "unknown project 'ghost'", ResourceIndex = index, RecordCount = records,
        }, Payload: null);
        await new MartenEventSink(_docs).WriteAsync(new AdmittedBatch([], [], [], [], [], [], Quarantined:
        [
            Rejected(now.AddMinutes(-5), 0, 1),
            Rejected(now.AddMinutes(-5), 2, 3),
            Rejected(now.AddDays(-2), null, 40), // older than 24 hours: a dead letter, not a recent rejection
        ]));

        var view = await HealthReport.BuildAsync(
            _conn, valkeyConn: null, "postgres", clickHouseConn: null, _docs, new FakeObservabilityStore(), "1h", CancellationToken.None);

        Assert.Equal((2L, 4L, 3L), (view.Kpis.Rejected24h, view.Kpis.RejectedRecords24h, view.Kpis.DeadLetters));
    }

    /// <summary>TOBS-154: quarantine records are pruned on their own window by the retention pass. The rejected count
    /// of the last 24 hours is untouched, the held count is what is left, and the retention section lists quarantine
    /// with its keep window, size and oldest record.</summary>
    [Fact]
    public async Task Report_after_a_quarantine_prune_keeps_the_rejected_and_held_counts_and_lists_the_row()
    {
        await ObserverSchema.ApplyAsync(_docs, _conn);
        var now = DateTimeOffset.UtcNow;
        QuarantinedResource Rejected(DateTimeOffset at, int records) => new(new QuarantinedEvent
        {
            Id = Guid.NewGuid(), ReceiptId = "r1", ReceivedAt = at, QuarantinedAt = at, Signal = "logs",
            Reason = "unknown project 'ghost'", ResourceIndex = 0, RecordCount = records,
        }, Payload: [1, 2, 3]);
        await new MartenEventSink(_docs).WriteAsync(new AdmittedBatch([], [], [], [], [], [], Quarantined:
        [
            Rejected(now.AddMinutes(-5), 2),
            Rejected(now.AddHours(-23), 3),
            Rejected(now.AddDays(-3), 10),   // held, not recent
            Rejected(now.AddDays(-20), 10),  // past the 7-day window: pruned
            Rejected(now.AddDays(-40), 10),  // pruned
        ]));

        // A window under a day would be taken as a day; seven days here.
        var status = await RetentionRunner.RunOnceAsync(_conn, _docs,
            new RetentionPolicy(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1),
                QuarantinePayloads: TimeSpan.FromDays(2), Quarantine: TimeSpan.FromDays(7)), now);
        Assert.Null(status.LastError);
        Assert.Equal(2, status.LastQuarantineRemoved);

        var view = await HealthReport.BuildAsync(
            _conn, valkeyConn: null, "postgres", clickHouseConn: null, _docs, new FakeObservabilityStore(), "1h", CancellationToken.None);

        Assert.Equal((2L, 5L, 3L), (view.Kpis.Rejected24h, view.Kpis.RejectedRecords24h, view.Kpis.DeadLetters));
        var row = view.Retention.Types.Single(t => t.Type == RetentionInventory.Quarantine);
        Assert.Equal(("Quarantine records", 7, "ok"), (row.Label, row.KeepDays!.Value, row.Status));
        Assert.True(row.SizeBytes > 0);
        Assert.InRange(row.Oldest!.Value, now.AddDays(-3).AddSeconds(-1), now.AddDays(-3).AddSeconds(1));

        // TOBS-173: the kept bytes are a row of their own, on their own 2-day window, which left only the two newest.
        var kept = view.Retention.Types.Single(t => t.Type == RetentionInventory.QuarantinePayloads);
        Assert.Equal(("Quarantine kept bytes", 2, "ok"), (kept.Label, kept.KeepDays!.Value, kept.Status));
        Assert.True(kept.SizeBytes > 0);
        Assert.InRange(kept.Oldest!.Value, now.AddHours(-23).AddSeconds(-1), now.AddHours(-23).AddSeconds(1));
        Assert.Null(kept.CapBytes); // the policy here sets no cap
    }
}
