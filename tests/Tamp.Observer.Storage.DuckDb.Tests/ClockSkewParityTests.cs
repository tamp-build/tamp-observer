using Tamp.Observer.Tests.Shared;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Tests.Shared.SeededTelemetry;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-156: DuckDB answers the span and issue series from raw events, so it has to chart them at the same time the
/// rollup buckets them (the operation reads are the floor's rollup itself, TOBS-172). Agents a year slow and two days fast are charted when their data arrived on DuckDB exactly
/// as on the Postgres floor's rollup, while document reads keep each event's own time.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ClockSkewParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private const int Minutes = 12;

    private static long Origin()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        return now - now % Bucket - 60 * Bucket;
    }

    [Fact]
    public async Task Skewed_agent_clocks_chart_the_same_as_the_rollup()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var t0 = Origin();
        var batches = SkewedBatches(project, services, t0, Minutes);
        var sink = new MartenEventSink(db.Store);
        foreach (var batch in batches)
            await sink.WriteAsync(batch);
        var floor = new MartenObservabilityStore(db.Store, db.ConnectionString);
        var duck = db.Reads;

        // Windows on the rollup grid, at resolutions whose buckets are whole rollup buckets, so the raw reads and the
        // rollup reads count the same events in the same buckets.
        var windows = new (TimeWindow Window, int[] Buckets)[]
        {
            (new TimeWindow(t0, t0 + Minutes * Bucket), [1, 3, 12]),
            (new TimeWindow(t0 - 3 * Bucket, t0 + 15 * Bucket), [1, 6]),
        };
        foreach (var (window, resolutions) in windows)
        foreach (var buckets in resolutions)
        foreach (var service in new Guid?[] { null, services[0], services[1], services[2] })
        {
            var q = new SpanQuery(project, window, service);
            Assert.Equal(Counts(await floor.GetSpanSeriesAsync(q, buckets)), Counts(await duck.GetSpanSeriesAsync(q, buckets)));
            Assert.Equal(
                Flatten(await floor.GetOperationSeriesAsync(q, buckets, limit: 5)),
                Flatten(await duck.GetOperationSeriesAsync(q, buckets, limit: 5)));
            Assert.Equal(await floor.GetTopOperationsAsync(q), await duck.GetTopOperationsAsync(q));
        }
        foreach (var (window, resolutions) in windows)
        {
            foreach (var buckets in resolutions)
                Assert.Equal(Flatten(await floor.GetIssueSeriesAsync(project, window, buckets)),
                    Flatten(await duck.GetIssueSeriesAsync(project, window, buckets)));
            Assert.Equal(await floor.GetIssueSessionCountAsync(project, window), await duck.GetIssueSessionCountAsync(project, window));
        }

        // Not vacuous: every event charts inside the window on DuckDB, none at the skewed agents' own times ...
        var all = new TimeWindow(t0, t0 + Minutes * Bucket);
        var spans = batches.SelectMany(b => b.Spans).ToList();
        Assert.Equal(spans.Count, (await duck.GetSpanSeriesAsync(new SpanQuery(project, all), 1))[0].Count);
        Assert.Equal(spans.Count(s => s.ServiceId == services[1]),
            (await duck.GetSpanSeriesAsync(new SpanQuery(project, all, services[1]), 1))[0].Count);
        Assert.True(await duck.GetIssueSessionCountAsync(project, all) > 0);
        // The Overview's requests and error-rate tiles total the chart, skewed agents included, the same on both tiers
        // (TOBS-166). Read on the production grid, as the API reads.
        using (var production = new DuckDbObservabilityStore(db.ConnectionString))
        {
            Assert.Equal(
                await OverviewTiles.AssertTheyMatchTheChartAsync(floor, project, t0, Minutes, batches, services[0]),
                await OverviewTiles.AssertTheyMatchTheChartAsync(production, project, t0, Minutes, batches, services[0]));
            // TOBS-199: Postgres selects the rows that can chart in a window, by event time or received time, widened by
            // the grid width; the production grid is held to the floor as the exact one is above.
            foreach (var (window, resolutions) in windows)
            {
                foreach (var buckets in resolutions)
                {
                    var q = new SpanQuery(project, window);
                    Assert.Equal(Counts(await floor.GetSpanSeriesAsync(q, buckets)), Counts(await production.GetSpanSeriesAsync(q, buckets)));
                    Assert.Equal(Flatten(await floor.GetIssueSeriesAsync(project, window, buckets)),
                        Flatten(await production.GetIssueSeriesAsync(project, window, buckets)));
                }
                Assert.Equal(await floor.GetIssueSessionCountAsync(project, window), await production.GetIssueSessionCountAsync(project, window));
            }
        }
        foreach (var offset in AgentClockOffsets.Where(o => o != 0))
        {
            var own = new TimeWindow(t0 + offset - Bucket, t0 + offset + (Minutes + 1) * Bucket);
            Assert.Equal(0, (await duck.GetSpanSeriesAsync(new SpanQuery(project, own), 1))[0].Count);
            Assert.Empty(await duck.GetIssueSeriesAsync(project, own, 1));

            // ... while a document read still finds them where their own clock put them.
            Assert.Equal(spans.Count(s => s.StartUnixNano >= own.StartUnixNano && s.StartUnixNano < own.EndUnixNano),
                (await duck.GetLatencyPercentilesAsync(new SpanQuery(project, own))).Count);
        }
    }

    private static List<string> Counts(IEnumerable<SeriesBucket> series) =>
        series.Select(b => $"{b.StartUnixNano}:{b.Count}:{b.ErrorCount}").ToList();

    private static List<string> Flatten(IEnumerable<OperationSeries> series) =>
        series.OrderBy(o => o.Operation, StringComparer.Ordinal)
            .Select(o => $"{o.Operation}|{o.Count}|{o.ErrorCount}|{string.Join(",", o.Buckets.Select(b => $"{b.Count}/{b.ErrorCount}"))}")
            .ToList();

    private static List<string> Flatten(IEnumerable<IssueSeries> series) =>
        series.OrderBy(i => i.Fingerprint, StringComparer.Ordinal)
            .Select(i => $"{i.Fingerprint}|{i.Sessions}|{string.Join(",", i.Buckets)}").ToList();
}
