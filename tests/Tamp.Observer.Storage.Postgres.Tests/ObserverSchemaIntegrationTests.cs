using System.Diagnostics;
using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-152: the startup schema apply (<see cref="ObserverSchema"/>) against a real Postgres. Several processes
/// applying at once on an empty database all succeed, one at a time; once it has run, a fresh process using any
/// document type or writing through the sink creates nothing more; and an apply on an existing schema changes nothing
/// and takes no lock a live writer would block (TOBS-157).
/// </summary>
[Trait("Category", "Integration")]
public sealed class ObserverSchemaIntegrationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;

    public async Task InitializeAsync() => _conn = await pg.CreateDatabaseAsync();

    public Task DisposeAsync() => pg.DropDatabaseAsync(_conn);

    [Fact]
    public async Task Processes_applying_at_once_on_an_empty_database_all_succeed()
    {
        var stores = Enumerable.Range(0, 4).Select(_ => ObserverStore.For(_conn)).ToList();
        try
        {
            await Task.WhenAll(stores.Select(s => Task.Run(() => ObserverSchema.ApplyAsync(s, _conn))));
        }
        finally
        {
            stores.ForEach(s => s.Dispose());
        }

        Assert.True(await TableExistsAsync("mt_doc_issue"));
        foreach (var table in new[]
                 {
                     RollupSchema.SignalTable, RollupSchema.Backfill(RollupSchema.SignalTable), HealthEventSchema.Table,
                     AlertHistorySchema.Table, AlertOutboxSchema.Table, IssueShortIds.LedgerTable,
                     QuarantinePayloadSchema.Table, AdmissionLedgerSchema.Table,
                 })
            Assert.True(await TableExistsAsync(table), table);
        Assert.Equal(0L, await AdvisoryLocksHeldAsync()); // every apply released its locks
    }

    [Fact]
    public async Task After_the_apply_a_fresh_process_creates_nothing()
    {
        using (var first = ObserverStore.For(_conn))
            await ObserverSchema.ApplyAsync(first, _conn);
        var applied = await ObserverObjectsAsync();

        // A new process: every document type read, and an admit that writes Issues, alerts, the rollup and its receipt
        // in the admission ledger (TOBS-134).
        using var store = ObserverStore.For(_conn);
        await using (var session = store.QuerySession())
        {
            foreach (var type in store.Options.AllKnownDocumentTypes().Select(m => m.DocumentType))
                await store.Storage.Database.EnsureStorageExistsAsync(type);
            Assert.Equal(0, await session.Query<Issue>().CountAsync());
            Assert.Equal(0, await session.Query<ReplaySession>().CountAsync());
        }
        var projectId = Guid.NewGuid();
        var serviceId = Guid.NewGuid();
        var issue = new Issue
        {
            Id = Guid.NewGuid(), ProjectId = projectId, ServiceId = serviceId, Fingerprint = "fp",
            Title = "boom", FirstSeenAtUtc = DateTimeOffset.UtcNow, LastSeenAtUtc = DateTimeOffset.UtcNow,
        };
        await new MartenEventSink(store).WriteAsync(new AdmittedBatch([], [], [], [], [], [issue], BatchId: "receipt-1"));

        Assert.Equal(applied, await ObserverObjectsAsync());
    }

    [Fact]
    public async Task An_apply_on_an_existing_schema_changes_nothing()
    {
        using var store = ObserverStore.For(_conn);
        await ObserverSchema.ApplyAsync(store, _conn);
        var applied = await ObserverObjectsAsync();

        using var restarted = ObserverStore.For(_conn);
        var watch = Stopwatch.StartNew();
        await ObserverSchema.ApplyAsync(restarted, _conn);
        watch.Stop();

        Assert.Equal(applied, await ObserverObjectsAsync());
        // Bounds only a failure (a catalog read, not DDL, normally well under a second); generous for a loaded machine.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"re-apply took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public async Task A_second_apply_on_an_up_to_date_database_takes_no_table_lock_and_rewrites_nothing()
    {
        // TOBS-157: the apply runs at every API and evaluator start, so on a database that already has everything it
        // must not lock a table a live writer is using (ALTER TABLE ... ADD COLUMN IF NOT EXISTS takes ACCESS
        // EXCLUSIVE even when the column exists; CREATE INDEX IF NOT EXISTS takes SHARE) nor rewrite a function.
        using (var first = ObserverStore.For(_conn))
            await ObserverSchema.ApplyAsync(first, _conn);
        var catalog = await CatalogVersionsAsync();

        // A writer mid-transaction on every observer table. ROW EXCLUSIVE (what an INSERT or UPDATE holds) and SHARE
        // UPDATE EXCLUSIVE together conflict with every lock mode stronger than ROW EXCLUSIVE: SHARE (CREATE INDEX),
        // SHARE UPDATE EXCLUSIVE (CREATE INDEX CONCURRENTLY), SHARE ROW EXCLUSIVE, EXCLUSIVE and ACCESS EXCLUSIVE
        // (ALTER TABLE, DROP).
        await using var holder = new NpgsqlConnection(_conn);
        await holder.OpenAsync();
        await using var tx = await holder.BeginTransactionAsync();
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand(@"
SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'observer' AND c.relkind IN ('r', 'p') ORDER BY c.relname", holder, tx))
        await using (var r = await list.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
                tables.Add(r.GetString(0));
        }
        Assert.Contains(AlertHistorySchema.Table, tables);
        Assert.Contains(RollupSchema.SignalTable, tables);
        Assert.Contains("mt_doc_issue", tables);
        Assert.Contains(QuarantinePayloadSchema.Table, tables);
        Assert.Contains(QuarantineRetention.Table, tables); // its QuarantinedAt index serves the record prune (TOBS-154)
        Assert.Contains(AdmissionLedgerSchema.Table, tables);
        // The metric table's (project, time) index is built concurrently outside Marten (TOBS-167): a re-apply must
        // find it rather than send its CREATE INDEX CONCURRENTLY, which takes SHARE UPDATE EXCLUSIVE even when it exists.
        Assert.Contains(TelemetryIndexes.MetricTable, tables);
        Assert.True(await TableExistsAsync(TelemetryIndexes.MetricProjectTimeIndex));
        // So are the log table's (project, received) index (TOBS-188) and the span and log tables' (project, ...)
        // indexes (TOBS-201).
        Assert.Contains(TelemetryIndexes.LogTable, tables);
        Assert.Contains(TelemetryIndexes.SpanTable, tables);
        foreach (var index in TelemetryIndexes.Names)
            Assert.True(await TableExistsAsync(index), $"{index} was not built");
        // And the fingerprint statistics (TOBS-204), whose CREATE STATISTICS takes SHARE UPDATE EXCLUSIVE even when they
        // exist.
        Assert.Contains("stat:" + TelemetryIndexes.SpanFingerprintStatistics + ":", catalog, StringComparison.Ordinal);
        Assert.Contains("stat:" + TelemetryIndexes.LogFingerprintStatistics + ":", catalog, StringComparison.Ordinal);
        foreach (var table in tables)
        {
            await using var lockCmd = new NpgsqlCommand(
                $"LOCK TABLE observer.\"{table}\" IN ROW EXCLUSIVE MODE; LOCK TABLE observer.\"{table}\" IN SHARE UPDATE EXCLUSIVE MODE",
                holder, tx);
            await lockCmd.ExecuteNonQueryAsync();
        }

        // The restarted process gives up on any lock it would have to wait for (55P03) instead of queueing behind the
        // writer for good.
        var bounded = new NpgsqlConnectionStringBuilder(_conn) { Options = "-c lock_timeout=5000" }.ConnectionString;
        Exception? failure;
        using (var restarted = ObserverStore.For(bounded))
            failure = await Record.ExceptionAsync(() => ObserverSchema.ApplyAsync(restarted, bounded));
        await tx.RollbackAsync();
        if (failure is not null)
            Assert.Fail($"The re-apply needed a lock a live writer blocks: {failure}");

        Assert.Equal(catalog, await CatalogVersionsAsync());
    }

    [Fact]
    public async Task A_later_column_index_or_function_body_that_is_missing_is_still_put_back()
    {
        // The catalog checks (TOBS-157) only skip what exists: an install from before a column or an index, or with an
        // older function body, still gets the current one.
        using (var store = ObserverStore.For(_conn))
            await ObserverSchema.ApplyAsync(store, _conn);
        await ExecuteAsync($@"
ALTER TABLE observer.{RollupSchema.SignalTable} DROP COLUMN admit_hist, DROP COLUMN admit_max, DROP COLUMN lat_max;
ALTER TABLE observer.{RollupSchema.Backfill(RollupSchema.OperationTable)} DROP COLUMN lat_max;
ALTER TABLE observer.{AlertHistorySchema.Table} DROP COLUMN sent_by;
CREATE OR REPLACE FUNCTION observer.observer_hist_add(a bigint[], b bigint[]) RETURNS bigint[] AS $$ SELECT a; $$ LANGUAGE sql IMMUTABLE;
DROP INDEX observer.{TelemetryIndexes.MetricProjectTimeIndex};
DROP INDEX observer.{TelemetryIndexes.LogProjectReceivedIndex};");

        using (var restarted = ObserverStore.For(_conn))
            await ObserverSchema.ApplyAsync(restarted, _conn);

        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using (var cols = new NpgsqlCommand(@"
SELECT count(*) FROM information_schema.columns
WHERE table_schema = 'observer' AND (table_name, column_name) IN
    (('observer_rollup_signal', 'admit_hist'), ('observer_rollup_signal', 'admit_max'), ('observer_rollup_signal', 'lat_max'),
     ('observer_rollup_operation_backfill', 'lat_max'), ('observer_alert', 'sent_by'))", conn))
            Assert.Equal(5L, (long)(await cols.ExecuteScalarAsync())!);
        await using var fn = new NpgsqlCommand(
            "SELECT (observer.observer_hist_add(array_fill(1::bigint, ARRAY[32]), array_fill(2::bigint, ARRAY[32])))[32]", conn);
        Assert.Equal(3L, (long)(await fn.ExecuteScalarAsync())!);
        // An install from before the metric index (TOBS-167) or the log index (TOBS-188) gets it on its next start.
        Assert.True(await TableExistsAsync(TelemetryIndexes.MetricProjectTimeIndex));
        Assert.True(await TableExistsAsync(TelemetryIndexes.LogProjectReceivedIndex));
    }

    [Fact]
    public async Task Rollup_ensures_that_race_all_succeed()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => RollupSchema.EnsureAsync(_conn))));
        Assert.True(await TableExistsAsync(RollupSchema.SignalTable));
        Assert.Equal(0L, await AdvisoryLocksHeldAsync());
    }

    private async Task<bool> TableExistsAsync(string table)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn);
        cmd.Parameters.AddWithValue("t", $"observer.{table}");
        return await cmd.ExecuteScalarAsync() is true;
    }

    private async Task<long> AdvisoryLocksHeldAsync()
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND database = (SELECT oid FROM pg_database WHERE datname = current_database())", conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Every observer relation, column, function and statistics object with the transaction that last wrote its
    /// catalog row: any DDL that touches one (a rewrite, an added column, a replaced function) changes it.</summary>
    private async Task<string> CatalogVersionsAsync()
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"
SELECT string_agg(k, ',' ORDER BY k) FROM (
    SELECT 'rel:' || c.relname || ':' || c.xmin::text AS k
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'observer'
    UNION ALL
    SELECT 'col:' || c.relname || '.' || a.attname || ':' || a.xmin::text
    FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'observer' AND a.attnum > 0
    UNION ALL
    SELECT 'fn:' || p.oid::regprocedure::text || ':' || p.xmin::text
    FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'observer'
    UNION ALL
    SELECT 'stat:' || s.stxname || ':' || s.xmin::text
    FROM pg_statistic_ext s JOIN pg_namespace n ON n.oid = s.stxnamespace WHERE n.nspname = 'observer') x", conn);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }

    /// <summary>Tables, indexes, sequences and functions in the observer schema.</summary>
    private async Task<long> ObserverObjectsAsync()
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"
SELECT (SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'observer')
     + (SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'observer')", conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}
