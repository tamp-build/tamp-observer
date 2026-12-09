using ClickHouse.Client.ADO;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-171: upgrading the rollup's materialized views (to fill lat_max, TOBS-143) must not lose an insert that runs
/// beside it. The evaluator's rollup writes go into a Null input table, so a row inserted while no view is attached is
/// gone, and its raw rows are already marked rolled up, so the backfill never refolds it. The pinned server alters a
/// view's query in place, atomically; a server that refuses leaves dropping and recreating it, which only the sole
/// writer (the evaluator holding the writer lock, before it drains) may do.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ViewUpgradeTests(ClickHouseFixture fx)
{
    private const string SignalView = "observer_rollup_signal_mv";
    private const string OperationView = "observer_rollup_operation_mv";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_upgrade_from_before_the_latency_maximum_loses_no_insert_running_beside_it(bool serverAltersInPlace)
    {
        // A database laid out as before TOBS-143, an evaluator inserting into the rollup inputs as fast as it can, and an
        // ensure that is not the sole writer (a standby or the backfill one-shot) upgrading the schema meanwhile.
        var db = await LegacyDatabaseAsync();
        var project = Guid.NewGuid();
        var bucket = ClickHouseRollupTests.RecentBucket() - 30 * RollupGrid.BucketNanos;

        using var stop = new CancellationTokenSource();
        var inserted = 0L;
        var writers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            await using var conn = new ClickHouseConnection(db);
            await conn.OpenAsync();
            while (!stop.IsCancellationRequested)
            {
                await InsertOneAsync(conn, project, bucket);
                Interlocked.Increment(ref inserted);
            }
        })).ToList();

        await WaitUntilAsync(() => Interlocked.Read(ref inserted) >= 50);
        var sent = await ClickHouseSchema.ApplyAsync(db, alterInPlace: serverAltersInPlace);
        var atEnsureEnd = Interlocked.Read(ref inserted);
        await WaitUntilAsync(() => Interlocked.Read(ref inserted) >= atEnsureEnd + 50);
        await stop.CancelAsync();
        await Task.WhenAll(writers);

        // Every insert reached both aggregating tables: none fell between two views.
        var total = Interlocked.Read(ref inserted);
        Assert.Equal(total, await ScalarAsync(db, $"SELECT sum(event_count) FROM observer_rollup_signal WHERE project_id = '{project}'"));
        Assert.Equal(total, await ScalarAsync(db, $"SELECT sum(count) FROM observer_rollup_operation WHERE project_id = '{project}'"));

        // Never dropped. In place when the server allows it; otherwise the old view is left for the sole writer.
        Assert.DoesNotContain(sent, s => s.StartsWith("DROP VIEW", StringComparison.Ordinal));
        foreach (var view in new[] { SignalView, OperationView })
        {
            Assert.Equal(serverAltersInPlace ? 1 : 0, sent.Count(s => s.StartsWith($"ALTER TABLE {view} MODIFY QUERY", StringComparison.Ordinal)));
            Assert.Equal(serverAltersInPlace ? 1L : 0L, await ViewFillsLatMaxAsync(db, view));
        }
    }

    [Fact]
    public async Task The_sole_writer_replaces_a_view_the_server_will_not_alter()
    {
        var db = await LegacyDatabaseAsync();
        var sent = await ClickHouseSchema.ApplyAsync(db, soleWriter: true, alterInPlace: false);
        foreach (var view in new[] { SignalView, OperationView })
        {
            Assert.Contains($"DROP VIEW IF EXISTS {view}", sent);
            Assert.Equal(1L, await ViewFillsLatMaxAsync(db, view));
        }
        // Up to date now, so the next ensure leaves the views alone.
        Assert.Empty(await ClickHouseSchema.ApplyAsync(db, soleWriter: true, alterInPlace: false));

        // And the replaced views feed the rollup, lat_max included.
        var project = Guid.NewGuid();
        var (svc, v) = (Guid.NewGuid(), Guid.NewGuid());
        var t0 = ClickHouseRollupTests.RecentBucket() - 30 * RollupGrid.BucketNanos;
        var spans = Enumerable.Range(0, 5).Select(i => Span(project, svc, v, "tr-sw", "GET /x", t0 + i * 1_000_000_000L, 2_500_000, 0)).ToList();
        var acc = new Evaluator.RollupAccumulator();
        foreach (var s in spans) acc.AddStoredSpan(s);
        await new ClickHouseEventSink(db).WriteAsync(new AdmittedBatch([], [], [], spans, [], [], acc.Build()));
        Assert.Equal(5L, await ScalarAsync(db, $"SELECT sum(event_count) FROM observer_rollup_signal WHERE project_id = '{project}'"));
        Assert.Equal(2_500_000L, await ScalarAsync(db, $"SELECT max(lat_max) FROM observer_rollup_operation WHERE project_id = '{project}'"));
    }

    [Fact]
    public async Task An_upgrade_from_before_the_dimensions_keys_the_rollup_by_them_and_reads_its_history_unscoped()
    {
        // TOBS-161: the history an older evaluator rolled up reads as the unknown Environment and Version, and what is
        // admitted after the upgrade is kept apart by them, through the upgraded views and in every rollup table.
        var db = await LegacyDatabaseAsync();
        var project = Guid.NewGuid();
        var bucket = ClickHouseRollupTests.RecentBucket() - 30 * RollupGrid.BucketNanos;
        await using (var conn = new ClickHouseConnection(db))
        {
            await conn.OpenAsync();
            await InsertOneAsync(conn, project, bucket);
        }

        await ClickHouseSchema.ApplyAsync(db, soleWriter: true);

        foreach (var table in ClickHouseRollupSchema.RollupTables.SelectMany(t => new[] { t, ClickHouseRollupSchema.Backfill(t) }))
            Assert.EndsWith("environment_id, version_id", await ScalarTextAsync(db,
                $"SELECT sorting_key FROM system.tables WHERE database = currentDatabase() AND name = '{table}'"));
        var (svc, staging, v) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var spans = Enumerable.Range(0, 3).Select(i =>
        {
            var span = Span(project, svc, v, "tr-dims", "GET /x", bucket + i * 1_000_000_000L, 2_000_000, i == 0 ? 2 : 0, i == 0 ? "fp" : null,
                Session("s-1"));
            span.EnvironmentId = staging;
            return span;
        }).ToList();
        var acc = new Evaluator.RollupAccumulator();
        foreach (var s in spans) acc.AddStoredSpan(s);
        await new ClickHouseEventSink(db).WriteAsync(new AdmittedBatch([], [], [], spans, [], [], acc.Build()));

        var reads = new ClickHouseObservabilityStore(db, NoSystemOfRecord.Instance);
        var window = new TimeWindow(bucket, bucket + RollupGrid.BucketNanos);
        Assert.Equal(4, (await reads.GetSpanSeriesAsync(new SpanQuery(project, window), 1))[0].Count);
        Assert.Equal(3, (await reads.GetSpanSeriesAsync(new SpanQuery(project, window, null, staging), 1))[0].Count);
        Assert.Equal(3, (await reads.GetSpanSeriesAsync(new SpanQuery(project, window, null, staging, v), 1))[0].Count);
        Assert.Equal(0, (await reads.GetSpanSeriesAsync(new SpanQuery(project, window, null, Guid.NewGuid()), 1))[0].Count);
        Assert.Equal(3, (await reads.GetTopOperationsAsync(new SpanQuery(project, window, null, staging))).Sum(o => o.Count));
        Assert.Equal(1, Assert.Single(await reads.GetIssueSeriesAsync(project, window, 1, staging)).Buckets[0]);
        Assert.Equal(1, await reads.GetIssueSessionCountAsync(project, window, staging, v));

        // Up to date now: a second ensure sends nothing.
        Assert.Empty(await ClickHouseSchema.ApplyAsync(db, soleWriter: true));
    }

    private static async Task<string> ScalarTextAsync(string connectionString, string sql)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(await cmd.ExecuteScalarAsync()) ?? "";
    }

    // One rollup row per input, in the columns every evaluator version writes (lat_max came later and defaults to 0).
    private static async Task InsertOneAsync(ClickHouseConnection conn, Guid project, long bucket)
    {
        var hist = "[" + string.Join(",", Enumerable.Repeat("0", 32)) + "]";
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"INSERT INTO observer_rollup_signal_in
    (project_id, service_id, signal, bucket_start, event_count, error_count, bytes, lat_hist, fresh_hist)
VALUES ('{project}', '{project}', 'span', {bucket}, 1, 0, 0, {hist}, {hist})";
        await cmd.ExecuteNonQueryAsync();
        await using var op = conn.CreateCommand();
        op.CommandText = $@"INSERT INTO observer_rollup_operation_in
    (project_id, service_id, operation, bucket_start, count, error_count, lat_hist)
VALUES ('{project}', '{project}', 'op', {bucket}, 1, 0, {hist})";
        await op.ExecuteNonQueryAsync();
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the writers made no progress within 60 s");
            await Task.Delay(10);
        }
    }

    private static Task<long> ViewFillsLatMaxAsync(string db, string view) => ScalarAsync(db,
        $"SELECT count() FROM system.tables WHERE database = currentDatabase() AND name = '{view}' AND position(as_select, 'max(lat_max)') > 0");

    private async Task<string> LegacyDatabaseAsync()
    {
        var name = $"tobs171_{Guid.NewGuid():N}";
        await using (var conn = new ClickHouseConnection(fx.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE {name}";
            await cmd.ExecuteNonQueryAsync();
        }
        var db = new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Database = name }.ConnectionString;
        await using (var conn = new ClickHouseConnection(db))
        {
            await conn.OpenAsync();
            foreach (var ddl in TierReadParityTests.LegacyDdl)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = ddl;
                await cmd.ExecuteNonQueryAsync();
            }
        }
        return db;
    }

    private static async Task<long> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }
}
