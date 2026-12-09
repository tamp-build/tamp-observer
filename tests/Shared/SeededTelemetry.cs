using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// A deterministic mix of spans and logs for the rollup parity and backfill tests of both tiers (linked into each
/// storage test project): several services and operations, latencies from sub-microsecond to seconds, errors, Issue
/// fingerprints and sessions, spread over many 60s buckets and several batches. Each batch carries the rollup delta the evaluator's <see cref="RollupAccumulator"/> folds
/// from it, exactly as admit would. The same seed always yields the same input, so a failure is reproducible.
/// </summary>
internal static class SeededTelemetry
{
    public const long Bucket = RollupAccumulator.DefaultBucketNanos;

    /// <summary>The batches for <paramref name="project"/>. With <paramref name="attributeBytes"/> each batch's
    /// rollup also carries payload bytes, as live admit does; a backfill has no payload to measure, so tests that
    /// compare against one turn it off.</summary>
    public static List<AdmittedBatch> Batches(
        Guid project, Guid[] services, long t0, int minutes, int batches, bool attributeBytes = true, int seed = 20251208)
    {
        var rng = new Random(seed);
        var ops = new[] { "GET /a", "GET /b", "POST /c", "db.query", "cache.get", "render" };
        var sessions = new[] { "s-1", "s-2", "s-3", "s-4", "s-5" };
        var span = minutes * Bucket;
        var received = DateTimeOffset.FromUnixTimeMilliseconds(t0 / 1_000_000 + minutes * 60_000 + 1500);
        var result = new List<AdmittedBatch>(batches);

        for (var batch = 0; batch < batches; batch++)
        {
            var spans = new List<IngestedSpan>();
            var logs = new List<IngestedLog>();
            var accum = new RollupAccumulator();
            for (var i = 0; i < 90; i++)
            {
                var svc = services[rng.Next(services.Length)];
                var op = ops[rng.Next(ops.Length)];
                var start = t0 + rng.NextInt64(span);
                var duration = (long)Math.Pow(10, rng.NextDouble() * 9.8);
                var isError = rng.NextDouble() < 0.2;
                var attrs = new Dictionary<string, string>();
                if (rng.NextDouble() < 0.7) attrs["tamp.session.id"] = sessions[rng.Next(sessions.Length)];
                var s = new IngestedSpan
                {
                    ProjectId = project, ServiceId = svc, VersionId = Guid.NewGuid(), TraceId = $"tr-{batch}-{i}",
                    SpanId = $"sp-{batch}-{i}", Name = op, Kind = 2, StartUnixNano = start, EndUnixNano = start + duration,
                    DurationNano = duration, StatusCode = isError ? 2 : 0, Attributes = attrs,
                    Fingerprint = isError ? $"fp-{op}" : null, ReceiptId = $"r-{batch}", ReceivedAt = received,
                };
                spans.Add(s);
                accum.AddStoredSpan(s);
            }
            for (var i = 0; i < 40; i++)
            {
                var svc = services[rng.Next(services.Length)];
                var isError = rng.NextDouble() < 0.3;
                var fp = isError ? $"fp-log-{rng.Next(2)}" : null;
                var attrs = new Dictionary<string, string>();
                if (rng.NextDouble() < 0.5) attrs["tamp.session.id"] = sessions[rng.Next(sessions.Length)];
                var l = new IngestedLog
                {
                    ProjectId = project, ServiceId = svc, VersionId = Guid.NewGuid(), TimeUnixNano = t0 + rng.NextInt64(span),
                    SeverityNumber = isError ? 17 : 9, Body = isError ? "failed" : "ok", Attributes = attrs,
                    Fingerprint = fp, ReceiptId = $"r-{batch}", ReceivedAt = received,
                };
                logs.Add(l);
                accum.AddStoredLog(l);
            }
            var bytes = rng.Next(10_000, 200_000);
            if (attributeBytes) accum.AttributeBytes(bytes);
            result.Add(new AdmittedBatch([], [], [], spans, logs, [], accum.Build()));
        }
        return result;
    }

    /// <summary>How far each of <see cref="SkewedBatches"/>' three agents' clocks are off: honest, a year slow, and
    /// two days fast (TOBS-156).</summary>
    public static readonly long[] AgentClockOffsets = [0, -365 * 86_400_000_000_000L, 2 * 86_400_000_000_000L];

    /// <summary>
    /// Batches from three agents whose clocks disagree (TOBS-156): <paramref name="services"/>[0] is honest,
    /// [1] runs a year slow and [2] two days fast (<see cref="AgentClockOffsets"/>). One batch arrives per minute of
    /// <paramref name="minutes"/>, received at a millisecond inside that minute; each event really happened up to 20s
    /// before its batch was received, and carries that time plus its agent's clock error. So the honest agent's
    /// events chart when they happened and the skewed agents' when they were received, all inside
    /// [<paramref name="t0"/>, t0 + minutes), while the skewed agents' own timestamps are a year before and two days
    /// after it. Each batch carries the rollup delta the evaluator's accumulator folds from it.
    /// </summary>
    public static List<AdmittedBatch> SkewedBatches(
        Guid project, Guid[] services, long t0, int minutes, bool attributeBytes = true, int seed = 20261209)
    {
        if (services.Length != AgentClockOffsets.Length)
            throw new ArgumentException("one service per agent clock", nameof(services));
        var rng = new Random(seed);
        var ops = new[] { "GET /a", "POST /b", "db.query" };
        var sessions = new[] { "s-1", "s-2", "s-3" };
        var result = new List<AdmittedBatch>(minutes);
        for (var minute = 0; minute < minutes; minute++)
        {
            // Received inside the minute but after its first 20s, so even the honest agent's events stay inside it.
            var receivedMs = (t0 + minute * Bucket) / 1_000_000 + 20_000 + rng.Next(0, 39_000);
            var received = DateTimeOffset.FromUnixTimeMilliseconds(receivedMs).AddTicks(rng.Next(0, 10_000));
            var receivedNano = receivedMs * 1_000_000L;
            var spans = new List<IngestedSpan>();
            var logs = new List<IngestedLog>();
            var accum = new RollupAccumulator();
            for (var i = 0; i < 24; i++)
            {
                var agent = i % services.Length;
                var op = ops[rng.Next(ops.Length)];
                var start = receivedNano - rng.NextInt64(20_000_000_000) + AgentClockOffsets[agent];
                var duration = (long)Math.Pow(10, 3 + rng.NextDouble() * 6);
                var isError = rng.NextDouble() < 0.3;
                var attrs = new Dictionary<string, string>();
                if (rng.NextDouble() < 0.7) attrs["tamp.session.id"] = sessions[rng.Next(sessions.Length)];
                var s = new IngestedSpan
                {
                    ProjectId = project, ServiceId = services[agent], VersionId = Guid.NewGuid(), TraceId = $"sk-{minute}-{i}",
                    SpanId = $"sks-{minute}-{i}", Name = op, Kind = 2, StartUnixNano = start, EndUnixNano = start + duration,
                    DurationNano = duration, StatusCode = isError ? 2 : 0, Attributes = attrs,
                    Fingerprint = isError ? $"fp-{op}" : null, ReceiptId = $"rk-{minute}", ReceivedAt = received,
                };
                spans.Add(s);
                accum.AddStoredSpan(s);
            }
            for (var i = 0; i < 9; i++)
            {
                var agent = i % services.Length;
                var isError = rng.NextDouble() < 0.4;
                var attrs = new Dictionary<string, string>();
                if (rng.NextDouble() < 0.5) attrs["tamp.session.id"] = sessions[rng.Next(sessions.Length)];
                var l = new IngestedLog
                {
                    ProjectId = project, ServiceId = services[agent], VersionId = Guid.NewGuid(),
                    TimeUnixNano = receivedNano - rng.NextInt64(20_000_000_000) + AgentClockOffsets[agent],
                    SeverityNumber = isError ? 17 : 9, Body = isError ? "failed" : "ok", Attributes = attrs,
                    Fingerprint = isError ? "fp-log" : null, ReceiptId = $"rk-{minute}", ReceivedAt = received,
                };
                logs.Add(l);
                accum.AddStoredLog(l);
            }
            if (attributeBytes) accum.AttributeBytes(rng.Next(10_000, 200_000));
            result.Add(new AdmittedBatch([], [], [], spans, logs, [], accum.Build()));
        }
        return result;
    }

    /// <summary>The same batches as stored before the rollup existed: telemetry only, no rollup deltas.</summary>
    public static AdmittedBatch Legacy(AdmittedBatch batch) => batch with { Rollups = null };

    /// <summary>The batch as an evaluator released before TOBS-156 admitted it: its rollup holds every event at the
    /// event's own time, however far its agent's clock was off (TOBS-170). Bytes are off, as for a backfill.</summary>
    public static AdmittedBatch PreChartTime(AdmittedBatch batch)
    {
        var ownTime = new RollupAccumulator(clockSkew: new ClockSkewTolerance(ClockSkewTolerance.MaxBound, ClockSkewTolerance.MaxBound));
        foreach (var s in batch.Spans) ownTime.AddStoredSpan(s);
        foreach (var l in batch.Logs) ownTime.AddStoredLog(l);
        return batch with { Rollups = ownTime.Build() };
    }

    /// <summary>A batch whose rollup carries raw-bucket waits (received to admitted), as live admit records them, for
    /// the ingest-health reads (TOBS-33): spans, logs and metric points across several services and 60s buckets, each
    /// admitted a different, seeded, delay after it was received.</summary>
    public static AdmittedBatch AdmittedWithWaits(Guid project, Guid[] services, long t0, int minutes, int seed = 20261209)
    {
        var rng = new Random(seed);
        var accum = new RollupAccumulator();
        var span = minutes * Bucket;
        for (var i = 0; i < 60; i++)
        {
            var svc = services[rng.Next(services.Length)];
            var at = t0 + rng.NextInt64(span);
            var received = at + rng.NextInt64(5_000_000_000);
            var admitted = received + (long)Math.Pow(10, 3 + rng.NextDouble() * 7);
            switch (i % 3)
            {
                case 0:
                    accum.AddSpan(project, svc, "op", at, (long)Math.Pow(10, rng.NextDouble() * 9), rng.NextDouble() < 0.2,
                        null, null, received, admitted);
                    break;
                case 1:
                    accum.AddLog(project, svc, at, rng.NextDouble() < 0.3, null, null, received, admitted);
                    break;
                default:
                    accum.AddMetric(project, svc, at, received, admitted);
                    break;
            }
        }
        accum.AttributeBytes(rng.Next(10_000, 200_000));
        return new AdmittedBatch([], [], [], [], [], [], accum.Build());
    }

    /// <summary>An ingest-health series as one comparable string per bucket (TOBS-33). Null stays distinguishable from
    /// an empty series, since null means "no rollup to read" rather than "nothing ingested".</summary>
    public static List<string>? Flatten(IReadOnlyList<IngestHealthBucket>? series) =>
        series?.Select(b =>
            $"{b.StartUnixNano}|{string.Join(",", b.CountBySignal.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"))}"
            + $"|{b.ErrorCount}|{b.Bytes}|{string.Join(",", b.AdmitHist)}|{b.AdmitMaxNano}").ToList();

    /// <summary>Every rollup-served series read for <paramref name="project"/> over <paramref name="window"/>, as one
    /// comparable string (bucket offsets relative to the window, so two projects over the same window compare).</summary>
    public static async Task<string> Snapshot(IObservabilityStore reads, Guid project, TimeWindow window)
    {
        var spans = await reads.GetSpanSeriesAsync(new SpanQuery(project, window), 10);
        var ops = await reads.GetOperationSeriesAsync(new SpanQuery(project, window), 10);
        var top = await reads.GetTopOperationsAsync(new SpanQuery(project, window));
        var issues = await reads.GetIssueSeriesAsync(project, window, 10);
        return string.Join("\n",
            string.Join(";", spans.Select(b => $"{b.StartUnixNano - window.StartUnixNano}:{b.Count}:{b.ErrorCount}:{b.P95Nano}:{b.Bytes}")),
            string.Join(";", ops.Select(o => $"{o.Operation}:{o.Count}:{o.ErrorCount}:{o.P95Nano}:{string.Join(",", o.Buckets.Select(b => b.Count))}")),
            string.Join(";", top.OrderByDescending(o => o.Count).ThenBy(o => o.Operation, StringComparer.Ordinal)
                .Select(o => $"{o.Operation}:{o.Count}:{o.ErrorCount}")),
            string.Join(";", issues.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
                .Select(i => $"{i.Fingerprint}:{i.Sessions}:{string.Join(",", i.Buckets)}")));
    }
}

/// <summary>
/// The Overview's requests and error-rate tiles as the page reads them unscoped (TOBS-166, <c>overviewTotals</c> in
/// <c>frontend/src/lib/overview.ts</c>): the span series the Overview's sparklines and error-rate chart draw, at the
/// chart's resolution, summed over its buckets.
/// </summary>
internal static class OverviewTiles
{
    /// <summary>The buckets the Overview requests its span series in.</summary>
    public const int ChartBuckets = 48;

    /// <summary>The tiles' requests and failures over <paramref name="window"/>.</summary>
    public static async Task<(long Requests, long Errors)> ReadAsync(IObservabilityStore store, Guid project, TimeWindow window)
    {
        var chart = await store.GetSpanSeriesAsync(new SpanQuery(project, window), ChartBuckets);
        return (chart.Sum(b => b.Count), chart.Sum(b => b.ErrorCount));
    }

    /// <summary>
    /// TOBS-166: over an Overview-shaped window (both ends inside a minute) holding every batch of
    /// <see cref="SeededTelemetry.SkewedBatches"/>, the tiles count every span of the three agents, the honest one and
    /// the two whose clocks are off, exactly as the chart does, while the raw latency read the tiles used to show finds
    /// only the honest agent's. Returns the tiles, for the caller to compare across tiers.
    /// </summary>
    public static async Task<(long Requests, long Errors)> AssertTheyMatchTheChartAsync(
        IObservabilityStore store, Guid project, long t0, int minutes, IReadOnlyList<AdmittedBatch> batches, Guid honest)
    {
        var window = new TimeWindow(t0 - 23_000_000_000, t0 + minutes * SeededTelemetry.Bucket + 41_000_000_000);
        var spans = batches.SelectMany(b => b.Spans).ToList();
        var tiles = await ReadAsync(store, project, window);

        Assert.Equal((spans.Count, spans.Count(s => s.StatusCode == 2)), (tiles.Requests, tiles.Errors));
        var whole = Assert.Single(await store.GetSpanSeriesAsync(new SpanQuery(project, window), 1));
        Assert.Equal((whole.Count, whole.ErrorCount), tiles);

        // Not vacuous: the skewed agents' spans are where their clocks put them for a raw read, outside the window.
        var raw = await store.GetLatencyPercentilesAsync(new SpanQuery(project, window));
        Assert.Equal(spans.Count(s => s.ServiceId == honest), raw.Count);
        Assert.True(raw.Count < tiles.Requests);
        return tiles;
    }
}
