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

    [Fact]
    public void Each_environment_and_version_folds_into_its_own_rows()
    {
        // TOBS-161: the rollup is keyed by the event's Environment and Version; no Environment is the unknown one.
        var (project, service) = (Guid.NewGuid(), Guid.NewGuid());
        var (staging, prod) = (Guid.NewGuid(), Guid.NewGuid());
        var (v1, v2) = (Guid.NewGuid(), Guid.NewGuid());
        var received = DateTimeOffset.FromUnixTimeMilliseconds(Bucket * 10 / 1_000_000 + 2_000);
        var accum = new RollupAccumulator();
        void Span(Guid? env, Guid ver, string session) => accum.AddStoredSpan(new IngestedSpan
        {
            ProjectId = project, ServiceId = service, EnvironmentId = env, VersionId = ver, Name = "GET /a", TraceId = "t",
            SpanId = "s", StartUnixNano = Bucket * 10 + 5, DurationNano = 1_000, StatusCode = 2, Fingerprint = "fp",
            Attributes = new() { [ResourceKeys.SessionId] = session }, ReceiptId = "r", ReceivedAt = received,
        });
        Span(staging, v1, "a");
        Span(staging, v1, "a");
        Span(staging, v2, "a");
        Span(prod, v1, "b");
        Span(null, v1, "c");

        var delta = accum.Build();

        string Key(Guid env, Guid ver) => $"{env}/{ver}";
        Assert.Equal(
            new[] { (Key(staging, v1), 2L), (Key(staging, v2), 1L), (Key(prod, v1), 1L), (Key(Guid.Empty, v1), 1L) }.Order(),
            delta.Signals.Select(r => (Key(r.EnvironmentId, r.VersionId), r.EventCount)).Order());
        Assert.Equal(4, delta.Operations.Count);
        Assert.Equal(5, delta.Issues.Sum(i => i.Count));
        Assert.Equal(2, delta.Issues.Single(i => i.EnvironmentId == staging && i.VersionId == v1).Count);
        // One session sighting per Environment and Version it was seen in.
        Assert.Equal(4, delta.Sessions.Count);
        Assert.Equal(2, delta.Sessions.Count(s => s.SessionId == "a"));
    }
}
