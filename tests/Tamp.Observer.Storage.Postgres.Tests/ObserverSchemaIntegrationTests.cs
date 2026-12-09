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
/// document type or writing through the sink creates nothing more; and an apply on an existing schema changes nothing.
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

        // A new process: every document type read, and an admit that writes Issues, alerts and the rollup.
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
        await new MartenEventSink(store).WriteAsync(new AdmittedBatch([], [], [], [], [], [issue]));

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
