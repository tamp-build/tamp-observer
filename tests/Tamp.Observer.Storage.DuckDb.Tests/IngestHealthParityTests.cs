using Marten;
using Npgsql;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Tests.Shared.SeededTelemetry;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-135: the ingest-health history (TOBS-33) reads the same through DuckDB as from the Postgres floor. It is
/// instance-wide, so every test takes a database of its own. Beyond the populated case, the history's "no rollup to
/// read yet" answer (null) must agree too: before the rollup exists, before the raw-bucket wait columns were added,
/// and when only the backfill twin is missing (TOBS-79), each including a table or column created after DuckDB
/// first attached.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IngestHealthParityTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenObservabilityStore _pg = null!;
    private DuckDbObservabilityStore _duck = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        _pg = new MartenObservabilityStore(_store, _conn);
        _duck = new DuckDbObservabilityStore(_conn);
    }

    public async Task DisposeAsync()
    {
        _duck.Dispose();
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private static long Origin()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        return now - now % Bucket - 60 * Bucket;
    }

    private static readonly int[] Resolutions = [1, 4, 10];

    private static TimeWindow[] Windows(long t0) =>
    [
        new(t0, t0 + 10 * Bucket),                                     // aligned to the rollup buckets
        new(t0 + 17_000_000_000, t0 + 6 * Bucket + 5_000_000_000),      // unaligned edges
        new(t0 - 3 * Bucket, t0 + 14 * Bucket),                         // wider than the data
    ];

    private async Task AssertParity(TimeWindow window, int buckets)
    {
        var expected = Flatten(await _pg.GetIngestHealthSeriesAsync(window, buckets));
        Assert.Equal(expected, Flatten(await _duck.GetIngestHealthSeriesAsync(window, buckets)));
    }

    private async Task AssertParityEverywhere(long t0)
    {
        foreach (var window in Windows(t0))
        foreach (var buckets in Resolutions)
            await AssertParity(window, buckets);
    }

    [Fact]
    public async Task Ingest_health_matches_the_Postgres_floor()
    {
        await RollupSchema.EnsureAsync(_conn);
        var sink = new MartenEventSink(_store);
        var services = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var t0 = Origin();
        await sink.WriteAsync(AdmittedWithWaits(Guid.NewGuid(), services, t0, minutes: 10));
        await sink.WriteAsync(AdmittedWithWaits(Guid.NewGuid(), services, t0, minutes: 10, seed: 7));
        // Telemetry stored before the rollup existed, folded into the backfill twin: it adds counts, never waits.
        foreach (var batch in Batches(Guid.NewGuid(), services, t0, minutes: 10, batches: 2, attributeBytes: false))
            await sink.WriteAsync(Legacy(batch));
        var backfill = await PostgresRollupBackfill.RunAsync(_store, _conn, () =>
        {
            var accum = new RollupAccumulator();
            return new RollupFold(accum.AddStoredSpan, accum.AddStoredLog, accum.Build);
        });
        Assert.True(backfill.RollupRows > 0);

        await AssertParityEverywhere(t0);

        // Guard against a vacuous pass: every signal, the twin's counts and the live waits all reached the history.
        var full = (await _pg.GetIngestHealthSeriesAsync(Windows(t0)[0], 1))!.Single();
        Assert.Equal(["log", "metric", "span"], full.CountBySignal.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(120 + 2 * 130, full.CountBySignal.Values.Sum());
        Assert.Equal(120, full.AdmitHist.Sum());
        Assert.True(full.AdmitMaxNano > 0);
        Assert.True(full.Bytes > 0);
    }

    [Fact]
    public async Task Ingest_health_is_null_until_the_rollup_exists_on_both_tiers()
    {
        var window = Windows(Origin())[0];
        // A database nothing has written to: no rollup to read, which is "unknown", not an empty history.
        Assert.Null(await _pg.GetIngestHealthSeriesAsync(window, 4));
        Assert.Null(await _duck.GetIngestHealthSeriesAsync(window, 4));

        // The evaluator creates the rollup after DuckDB first attached: the next read sees it.
        await RollupSchema.EnsureAsync(_conn);
        await new MartenEventSink(_store).WriteAsync(AdmittedWithWaits(Guid.NewGuid(), [Guid.NewGuid()], window.StartUnixNano, minutes: 10));
        Assert.NotNull(await _pg.GetIngestHealthSeriesAsync(window, 4));
        await AssertParity(window, 4);
    }

    [Fact]
    public async Task Ingest_health_reads_the_live_rollup_when_the_backfill_twin_is_missing()
    {
        // TOBS-79: an API upgraded before the evaluator created the twins reads the live rollup alone.
        await RollupSchema.EnsureAsync(_conn);
        await ExecuteAsync($"DROP TABLE observer.{RollupSchema.Backfill(RollupSchema.SignalTable)}");
        var t0 = Origin();
        await new MartenEventSink(_store).WriteAsync(AdmittedWithWaits(Guid.NewGuid(), [Guid.NewGuid()], t0, minutes: 10));

        Assert.Equal(60, (await _pg.GetIngestHealthSeriesAsync(Windows(t0)[0], 1))!.Single().CountBySignal.Values.Sum());
        await AssertParityEverywhere(t0);
    }

    [Fact]
    public async Task Ingest_health_is_null_before_the_wait_columns_exist_and_reads_once_they_are_added()
    {
        // The signal rollup as it shipped before TOBS-33: no raw-bucket wait columns.
        var t0 = Origin();
        await ExecuteAsync($@"
CREATE SCHEMA IF NOT EXISTS observer;
CREATE TABLE observer.observer_rollup_signal (
    project_id uuid NOT NULL, service_id uuid NOT NULL, signal text NOT NULL, bucket_start bigint NOT NULL,
    event_count bigint NOT NULL DEFAULT 0, error_count bigint NOT NULL DEFAULT 0, bytes bigint NOT NULL DEFAULT 0,
    lat_hist bigint[] NOT NULL, fresh_hist bigint[] NOT NULL,
    PRIMARY KEY (project_id, service_id, signal, bucket_start));
INSERT INTO observer.observer_rollup_signal VALUES
    ('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002', 'log', {t0 + Bucket}, 7, 1, 30,
     array_fill(0::bigint, ARRAY[32]), array_fill(0::bigint, ARRAY[32]));");
        var window = Windows(t0)[0];
        Assert.Null(await _pg.GetIngestHealthSeriesAsync(window, 4));
        Assert.Null(await _duck.GetIngestHealthSeriesAsync(window, 4));

        // The evaluator's ensure adds the columns in place after DuckDB attached: the old row reads with no waits.
        await RollupSchema.EnsureAsync(_conn);
        // The evaluator widens the key to the environment and version dimensions before it writes (TOBS-161).
        await RollupSchema.EnsureDimensionKeysAsync(_conn);
        var upgraded = (await _pg.GetIngestHealthSeriesAsync(window, 1))!;
        Assert.Equal(7, upgraded.Single().CountBySignal["log"]);
        Assert.Equal(0, upgraded.Single().AdmitHist.Sum());
        await AssertParityEverywhere(t0);

        await new MartenEventSink(_store).WriteAsync(AdmittedWithWaits(Guid.NewGuid(), [Guid.NewGuid()], t0, minutes: 10));
        await AssertParityEverywhere(t0);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
