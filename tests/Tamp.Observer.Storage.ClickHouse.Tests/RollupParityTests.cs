using ClickHouse.Client.ADO;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-25 stage 5 acceptance: on the same input, the ClickHouse rollup reads agree with the Postgres floor.
/// A seeded mix of spans and logs (several services, operations, latency bands, errors, Issue fingerprints and
/// sessions, spread over many 60s buckets and several batches) is folded by the evaluator's own
/// <see cref="RollupAccumulator"/> and written through BOTH sinks; every series read is then compared for exact
/// equality over aligned and unaligned windows, with and without a service filter, at several resolutions, and
/// again after ClickHouse has been forced to merge.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class RollupParityTests(ClickHouseFixture fx) : IAsyncLifetime
{
    private const long Bucket = RollupAccumulator.DefaultBucketNanos;
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private IDocumentStore _store = null!;
    private MartenEventSink _pgSink = null!;
    private MartenObservabilityStore _pg = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var conn = _postgres.GetConnectionString();
        await RollupSchema.EnsureAsync(conn);
        _store = ObserverStore.For(conn);
        _pgSink = new MartenEventSink(_store);
        _pg = new MartenObservabilityStore(_store, conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task ClickHouse_rollup_reads_match_the_Postgres_floor_on_the_same_input()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        // A whole-bucket origin inside the retention window (rollup rows are TTL'd on their bucket time).
        var t0 = ClickHouseRollupTests.RecentBucket() - 60 * Bucket;
        await WriteSameInputToBothTiers(project, services, t0, minutes: 12, batches: 4);

        var ch = fx.Reads;
        var windows = new[]
        {
            new TimeWindow(t0, t0 + 12 * Bucket),                               // aligned to the rollup buckets
            new TimeWindow(t0 + 37_000_000_000, t0 + 7 * Bucket + 11_000_000_000), // unaligned edges
            new TimeWindow(t0 - 5 * Bucket, t0 + 20 * Bucket),                  // wider than the data
        };
        var scopes = new Guid?[] { null, services[1] };

        await AssertParity();
        // A forced merge folds the appended rows; every read must still agree.
        await OptimizeAsync(fx.ConnectionString);
        await AssertParity();

        async Task AssertParity()
        {
            var compared = 0;
            foreach (var window in windows)
            foreach (var buckets in new[] { 1, 5, 12, 60 })
            {
                foreach (var svc in scopes)
                {
                    var q = new SpanQuery(project, window, svc);
                    Assert.Equal(await _pg.GetSpanSeriesAsync(q, buckets), await ch.GetSpanSeriesAsync(q, buckets));
                    Assert.Equal(
                        Flatten(await _pg.GetOperationSeriesAsync(q, buckets, limit: 4)),
                        Flatten(await ch.GetOperationSeriesAsync(q, buckets, limit: 4)));
                    compared++;
                }

                Assert.Equal(
                    Flatten(await _pg.GetIssueSeriesAsync(project, window, buckets)),
                    Flatten(await ch.GetIssueSeriesAsync(project, window, buckets)));
            }

            // Top operations: the floor serves them from the rollup, ClickHouse from an exact raw GROUP BY. Over a
            // bucket-aligned window the two must agree.
            // Ties are ordered by each engine's own string collation, so compare in one canonical order.
            var aligned = new SpanQuery(project, windows[0]);
            Assert.Equal(Canonical(await _pg.GetTopOperationsAsync(aligned)), Canonical(await ch.GetTopOperationsAsync(aligned)));
            Assert.Equal(windows.Length * 4 * scopes.Length, compared);
        }

        // Guard against a vacuous pass: the input really did produce non-trivial series on both tiers.
        var full = await ch.GetSpanSeriesAsync(new SpanQuery(project, windows[0]), 12);
        Assert.True(full.Sum(b => b.Count) > 100);
        Assert.True(full.Sum(b => b.ErrorCount) > 0);
        Assert.True(full.Sum(b => b.Bytes) > 0);
        Assert.Contains(full, b => b.P95Nano > 0);
        var issues = await ch.GetIssueSeriesAsync(project, windows[0], 12);
        Assert.True(issues.Count >= 3);
        Assert.Contains(issues, i => i.Sessions > 1);
    }

    // The input: deterministic, so a parity failure is reproducible.
    private async Task WriteSameInputToBothTiers(Guid project, Guid[] services, long t0, int minutes, int batches)
    {
        var rng = new Random(20251208);
        var ops = new[] { "GET /a", "GET /b", "POST /c", "db.query", "cache.get", "render" };
        var sessions = new[] { "s-1", "s-2", "s-3", "s-4", "s-5" };
        var span = minutes * Bucket;
        var received = DateTimeOffset.FromUnixTimeMilliseconds(t0 / 1_000_000 + minutes * 60_000 + 1500);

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
                // Durations across many latency bands: sub-microsecond up to several seconds.
                var duration = (long)Math.Pow(10, rng.NextDouble() * 9.8);
                var isError = rng.NextDouble() < 0.2;
                var fp = isError ? $"fp-{op}" : null;
                var attrs = new Dictionary<string, string>();
                if (rng.NextDouble() < 0.7) attrs["tamp.session.id"] = sessions[rng.Next(sessions.Length)];
                spans.Add(new IngestedSpan
                {
                    ProjectId = project, ServiceId = svc, VersionId = Guid.NewGuid(), TraceId = $"tr-{batch}-{i}",
                    SpanId = $"sp-{batch}-{i}", Name = op, Kind = 2, StartUnixNano = start, EndUnixNano = start + duration,
                    DurationNano = duration, StatusCode = isError ? 2 : 0, Attributes = attrs, Fingerprint = fp,
                    ReceiptId = $"r-{batch}", ReceivedAt = received,
                });
                accum.AddSpan(project, svc, op, start, duration, isError, fp,
                    attrs.GetValueOrDefault("tamp.session.id"), received.ToUnixTimeMilliseconds() * 1_000_000L);
            }
            for (var i = 0; i < 40; i++)
            {
                var svc = services[rng.Next(services.Length)];
                var time = t0 + rng.NextInt64(span);
                var isError = rng.NextDouble() < 0.3;
                var fp = isError ? $"fp-log-{rng.Next(2)}" : null;
                var attrs = new Dictionary<string, string>();
                if (rng.NextDouble() < 0.5) attrs["tamp.session.id"] = sessions[rng.Next(sessions.Length)];
                logs.Add(new IngestedLog
                {
                    ProjectId = project, ServiceId = svc, VersionId = Guid.NewGuid(), TimeUnixNano = time,
                    SeverityNumber = isError ? 17 : 9, Body = isError ? "failed" : "ok", Attributes = attrs,
                    Fingerprint = fp, ReceiptId = $"r-{batch}", ReceivedAt = received,
                });
                accum.AddLog(project, svc, time, isError, fp, attrs.GetValueOrDefault("tamp.session.id"),
                    received.ToUnixTimeMilliseconds() * 1_000_000L);
            }
            accum.AttributeBytes(rng.Next(10_000, 200_000));

            var admitted = new AdmittedBatch([], [], [], spans, logs, [], accum.Build());
            await _pgSink.WriteAsync(admitted);
            await fx.Sink.WriteAsync(admitted);
        }
    }

    private static List<OperationStat> Canonical(IEnumerable<OperationStat> ops) =>
        ops.OrderByDescending(o => o.Count).ThenBy(o => o.Operation, StringComparer.Ordinal).ToList();

    private static List<string> Flatten(IEnumerable<OperationSeries> series) =>
        series.Select(o => $"{o.Operation}|{o.Count}|{o.ErrorCount}|{o.P95Nano}|{string.Join(",", o.Buckets)}").ToList();

    private static List<string> Flatten(IEnumerable<IssueSeries> series) =>
        series.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
            .Select(i => $"{i.Fingerprint}|{i.Sessions}|{string.Join(",", i.Buckets)}").ToList();

    private static async Task OptimizeAsync(string connectionString)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        foreach (var table in new[]
        {
            ClickHouseRollupSchema.SignalTable, ClickHouseRollupSchema.OperationTable,
            ClickHouseRollupSchema.IssueTable, ClickHouseRollupSchema.SessionTable,
        })
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"OPTIMIZE TABLE {table} FINAL";
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
