using Marten;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-143: the session list's issue counts agree on the Postgres floor and DuckDB once history is backfilled. The
/// floor counts from its issue-session set, DuckDB from the stored spans and logs; telemetry admitted before the rollup
/// existed is only in the set's backfill twin, which the floor's per-issue session counts already read and the session
/// counts did not. The backfill rebuilds database-wide tables, so the test takes a database of its own.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SessionIssueCountParityTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        await _store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private static RollupFold NewFold()
    {
        var accum = new RollupAccumulator();
        return new RollupFold(accum.AddStoredSpan, accum.AddStoredLog, accum.Build);
    }

    [Fact]
    public async Task Session_issue_counts_include_backfilled_history()
    {
        var project = Guid.NewGuid();
        var services = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        var t0 = RollupGrid.Floor(now) - 60 * SeededTelemetry.Bucket;
        var batches = SeededTelemetry.Batches(project, services, t0, minutes: 12, batches: 4);
        var sink = new MartenEventSink(_store);
        // One batch admitted live, the rest stored before the rollup existed (telemetry, no rollup delta).
        await sink.WriteAsync(batches[0]);
        foreach (var legacy in batches.Skip(1))
            await sink.WriteAsync(SeededTelemetry.Legacy(legacy));

        string[] ids = ["s-1", "s-2", "s-3", "s-4", "s-5", "s-none"];
        var floor = new MartenObservabilityStore(_store, _conn);
        using var duck = new DuckDbObservabilityStore(_conn);
        var expected = Sorted(await duck.GetSessionIssueCountsAsync(project, ids));
        Assert.NotNull(expected);
        Assert.Contains(expected, kv => kv.Value > 1);

        // Guard against a vacuous pass: before the backfill the live set alone under-counts.
        Assert.NotEqual(expected, Sorted(await floor.GetSessionIssueCountsAsync(project, ids)));

        await PostgresRollupBackfill.RunAsync(_store, _conn, NewFold, nowUnixNano: now);
        Assert.Equal(expected, Sorted(await floor.GetSessionIssueCountsAsync(project, ids)));
        // The per-issue session counts, which already read the twin, are unchanged in meaning: still in agreement.
        var window = new TimeWindow(t0, t0 + 12 * SeededTelemetry.Bucket);
        Assert.Equal(
            (await duck.GetIssueSeriesAsync(project, window, 1)).Sum(i => i.Sessions),
            (await floor.GetIssueSeriesAsync(project, window, 1)).Sum(i => i.Sessions));
    }

    private static List<KeyValuePair<string, int>>? Sorted(IReadOnlyDictionary<string, int>? counts) =>
        counts?.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
}
