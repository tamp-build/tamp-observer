using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// Pure unit tests for the two-tier write split (ADR 0005, TOBS-19): entities/issues go to the system of
/// record, spans/logs go to the analytical tier, and neither sink sees the other's slice. Fast lane.
/// </summary>
public sealed class CompositeTieredEventSinkTests
{
    private sealed class CapturingSink : IEventSink
    {
        public bool WritesTelemetryTier => false;
        public AdmittedBatch? Written { get; private set; }
        public int Calls { get; private set; }

        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            Written = batch;
            Calls++;
            return Task.CompletedTask;
        }
    }

    private static IngestedSpan Span() => new()
    {
        ProjectId = Guid.NewGuid(), TraceId = "t", SpanId = "s", Name = "GET /", ReceiptId = "r",
    };

    private static IngestedLog Log() => new() { ProjectId = Guid.NewGuid(), ReceiptId = "r" };

    private static AdmittedBatch FullBatch() => new(
        NewServices: [new Service { ProjectId = Guid.NewGuid(), ServiceName = "svc" }],
        NewEnvironments: [new DeploymentEnvironment { ProjectId = Guid.NewGuid(), Name = "prod" }],
        NewVersions: [new ServiceVersion { ServiceId = Guid.NewGuid(), VersionString = "1.0.0" }],
        Spans: [Span()],
        Logs: [Log()],
        Issues: [new Issue { ProjectId = Guid.NewGuid(), ServiceId = Guid.NewGuid(), Fingerprint = "fp", Title = "boom" }]);

    [Fact]
    public async Task Splits_entities_to_record_and_telemetry_to_analytical()
    {
        var record = new CapturingSink();
        var analytical = new CapturingSink();
        var sut = new CompositeTieredEventSink(record, analytical);

        await sut.WriteAsync(FullBatch());

        // System of record: entities and issues, no telemetry.
        Assert.NotNull(record.Written);
        Assert.Single(record.Written!.NewServices);
        Assert.Single(record.Written.NewEnvironments);
        Assert.Single(record.Written.NewVersions);
        Assert.Single(record.Written.Issues);
        Assert.Empty(record.Written.Spans);
        Assert.Empty(record.Written.Logs);

        // Analytical tier: telemetry only, no entity provisioning.
        Assert.NotNull(analytical.Written);
        Assert.Single(analytical.Written!.Spans);
        Assert.Single(analytical.Written.Logs);
        Assert.Empty(analytical.Written.NewServices);
        Assert.Empty(analytical.Written.NewEnvironments);
        Assert.Empty(analytical.Written.NewVersions);
        Assert.Empty(analytical.Written.Issues);
    }

    [Fact]
    public async Task Rollup_lands_in_both_tiers_and_metrics_only_in_the_record()
    {
        var record = new CapturingSink();
        var analytical = new CapturingSink();
        var sut = new CompositeTieredEventSink(record, analytical);
        var rollups = new RollupDelta([], [], [new IssueRollupRow(Guid.NewGuid(), Guid.NewGuid(), "fp", 0, 1)], []);
        IReadOnlyList<IngestedMetric> metrics =
            [new IngestedMetric { ProjectId = Guid.NewGuid(), Name = "up", ReceiptId = "r" }];

        await sut.WriteAsync(FullBatch() with { Rollups = rollups, Metrics = metrics });

        // Postgres keeps the canonical rollup; the analytical tier gets its own copy to serve its series reads.
        Assert.Same(rollups, record.Written!.Rollups);
        Assert.Same(rollups, analytical.Written!.Rollups);
        Assert.Same(metrics, record.Written.Metrics);
        Assert.Null(analytical.Written.Metrics);
    }

    [Fact]
    public async Task Skips_a_tier_with_nothing_for_it()
    {
        var record = new CapturingSink();
        var analytical = new CapturingSink();
        var sut = new CompositeTieredEventSink(record, analytical);

        // Telemetry-only batch: the record sink should not be called at all.
        await sut.WriteAsync(new AdmittedBatch([], [], [], [Span()], [], []));

        Assert.Equal(0, record.Calls);
        Assert.Equal(1, analytical.Calls);
    }

    private sealed class ConflictingSink : IEventSink
    {
        public bool WritesTelemetryTier => false;
        public AdmittedBatch? Seen { get; private set; }

        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            Seen = batch;
            throw new IssueWriteConflictException();
        }
    }

    [Fact]
    public async Task An_issue_conflict_in_the_record_writes_nothing_to_the_analytical_tier()
    {
        // TOBS-73: the evaluator re-projects the whole event after a conflict, so the telemetry must not have landed
        // on the refused attempt or the retry would write it twice. The Issue versions travel with the issues.
        var record = new ConflictingSink();
        var analytical = new CapturingSink();
        var sut = new CompositeTieredEventSink(record, analytical);
        var batch = FullBatch();
        var versions = new Dictionary<Guid, Guid> { [batch.Issues[0].Id] = Guid.NewGuid() };

        await Assert.ThrowsAsync<IssueWriteConflictException>(() => sut.WriteAsync(batch with { IssueVersions = versions }));

        Assert.Same(versions, record.Seen!.IssueVersions);
        Assert.Equal(0, analytical.Calls);
    }

    [Fact]
    public void Only_the_tiered_sink_says_it_writes_a_telemetry_tier()
    {
        // TOBS-206: the evaluator finishes a receipt's owed telemetry write only through a sink that has the tier.
        IEventSink tiered = new CompositeTieredEventSink(new CapturingSink(), new CapturingSink());
        IEventSink plain = new CapturingSink();
        Assert.True(tiered.WritesTelemetryTier);
        Assert.False(plain.WritesTelemetryTier);
    }

    [Fact]
    public async Task Empty_batch_touches_neither_tier()
    {
        var record = new CapturingSink();
        var analytical = new CapturingSink();
        var sut = new CompositeTieredEventSink(record, analytical);

        await sut.WriteAsync(new AdmittedBatch([], [], [], [], [], []));

        Assert.Equal(0, record.Calls);
        Assert.Equal(0, analytical.Calls);
    }
    private sealed class RecordingLedger : IAdmissionLedger
    {
        public List<string> TelemetryWritten { get; } = [];

        public Task<IReadOnlyDictionary<string, AdmissionState>> FindAsync(IReadOnlyCollection<string> receiptIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, AdmissionState>>(new Dictionary<string, AdmissionState>());

        public Task TelemetryWrittenAsync(string receiptId, CancellationToken ct = default)
        {
            TelemetryWritten.Add(receiptId);
            return Task.CompletedTask;
        }

        public Task TelemetryAbandonedAsync(string receiptId, CancellationToken ct = default) =>
            throw new InvalidOperationException("the tiered sink never abandons a write");
    }

    private sealed class FailingSink : IEventSink
    {
        public bool WritesTelemetryTier => false;
        public int Calls { get; private set; }

        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            Calls++;
            throw new TransientStoreException("telemetry tier unavailable", new TimeoutException());
        }
    }

    [Fact]
    public async Task The_record_part_says_telemetry_follows_and_the_ledger_hears_once_it_lands()
    {
        // TOBS-134: the system-of-record transaction records the receipt as owing the telemetry write, and the ledger
        // is told only after that write returned.
        var record = new CapturingSink();
        var analytical = new CapturingSink();
        var ledger = new RecordingLedger();
        var sut = new CompositeTieredEventSink(record, analytical, ledger);

        await sut.WriteAsync(FullBatch() with { BatchId = "r1" });

        Assert.True(record.Written!.TelemetryFollows);
        Assert.Equal("r1", record.Written.BatchId);
        Assert.False(analytical.Written!.TelemetryFollows);
        Assert.False(analytical.Written.TelemetryOnly);
        Assert.Equal("r1", analytical.Written.BatchId);
        Assert.Equal(["r1"], ledger.TelemetryWritten);
    }

    [Fact]
    public async Task A_failed_telemetry_write_leaves_the_receipt_owing_it()
    {
        var record = new CapturingSink();
        var ledger = new RecordingLedger();
        var sut = new CompositeTieredEventSink(record, new FailingSink(), ledger);

        await Assert.ThrowsAsync<TransientStoreException>(() => sut.WriteAsync(FullBatch() with { BatchId = "r1" }));

        Assert.True(record.Written!.TelemetryFollows);
        Assert.Empty(ledger.TelemetryWritten);
    }

    [Fact]
    public async Task A_telemetry_only_redelivery_writes_only_the_telemetry_tier_and_confirms_it()
    {
        // TOBS-134: the redelivery of a receipt still owing its telemetry never reaches the system of record, so the
        // Issues and the Postgres rollup are not projected a second time.
        var record = new CapturingSink();
        var analytical = new CapturingSink();
        var ledger = new RecordingLedger();
        var sut = new CompositeTieredEventSink(record, analytical, ledger);
        var rollups = new RollupDelta([], [], [new IssueRollupRow(Guid.NewGuid(), Guid.NewGuid(), "fp", 0, 1)], []);

        await sut.WriteAsync(new AdmittedBatch([], [], [], [Span()], [Log()], [], rollups, BatchId: "r1", TelemetryOnly: true));

        Assert.Equal(0, record.Calls);
        Assert.Single(analytical.Written!.Spans);
        Assert.Single(analytical.Written.Logs);
        Assert.Same(rollups, analytical.Written.Rollups);
        Assert.False(analytical.Written.TelemetryOnly);
        Assert.Equal(["r1"], ledger.TelemetryWritten);
    }

    [Fact]
    public async Task A_batch_of_telemetry_alone_still_records_its_receipt_in_the_record()
    {
        var record = new CapturingSink();
        var analytical = new CapturingSink();
        var sut = new CompositeTieredEventSink(record, analytical, new RecordingLedger());

        await sut.WriteAsync(new AdmittedBatch([], [], [], [Span()], [], [], BatchId: "r1"));

        Assert.Equal(1, record.Calls);
        Assert.True(record.Written!.TelemetryFollows);
        Assert.Empty(record.Written.Spans);
        Assert.Equal(1, analytical.Calls);
    }
}
