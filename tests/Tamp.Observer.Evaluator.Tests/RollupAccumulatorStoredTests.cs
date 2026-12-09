using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>The backfill fold of already-stored telemetry (TOBS-66) maps rows exactly as admit does: span status 2
/// and log severity 17+ are errors, the session attribute dedups per Issue, and the stored receive time drives
/// freshness.</summary>
public sealed class RollupAccumulatorStoredTests
{
    private const long Bucket = RollupAccumulator.DefaultBucketNanos;

    [Fact]
    public void Stored_rows_fold_like_admitted_ones()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var received = DateTimeOffset.FromUnixTimeMilliseconds(Bucket * 10 / 1_000_000 + 2_000);
        var accum = new RollupAccumulator();
        accum.AddStoredSpan(new IngestedSpan
        {
            ProjectId = project, ServiceId = service, Name = "GET /a", TraceId = "t", SpanId = "s",
            StartUnixNano = Bucket * 10 + 5, DurationNano = 2_000_000, StatusCode = 2, Fingerprint = "fp",
            Attributes = new() { [ResourceKeys.SessionId] = "sess" }, ReceiptId = "r", ReceivedAt = received,
        });
        accum.AddStoredLog(new IngestedLog
        {
            ProjectId = project, ServiceId = service, TimeUnixNano = Bucket * 10 + 9, SeverityNumber = 17,
            Fingerprint = "fp", ReceiptId = "r", ReceivedAt = received,
        });
        accum.AddStoredLog(new IngestedLog
        {
            ProjectId = project, ServiceId = service, TimeUnixNano = Bucket * 11, SeverityNumber = 9,
            ReceiptId = "r", ReceivedAt = received,
        });

        var delta = accum.Build();

        var span = Assert.Single(delta.Signals, s => s.Signal == "span");
        Assert.Equal((Bucket * 10, 1L, 1L), (span.BucketStart, span.EventCount, span.ErrorCount));
        Assert.Equal(1, span.LatHist[LatencyHistogram.Bucketize(2_000_000)]);
        Assert.Equal(1, span.FreshHist[LatencyHistogram.Bucketize(2_000_000_000 - 5)]); // ~2s after the span start
        var logs = delta.Signals.Where(s => s.Signal == "log").OrderBy(s => s.BucketStart).ToList();
        Assert.Equal([1L, 0L], logs.Select(l => l.ErrorCount));
        var op = Assert.Single(delta.Operations);
        Assert.Equal(("GET /a", 1L, 1L), (op.Operation, op.Count, op.ErrorCount));
        Assert.Equal(2, Assert.Single(delta.Issues).Count);
        var session = Assert.Single(delta.Sessions);
        Assert.Equal(("fp", "sess", Bucket * 10 + 5), (session.Fingerprint, session.SessionId, session.LastSeenNano));
    }
}
