using ClickHouse.Client.ADO;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// TOBS-159: the ClickHouse schema ensure is catalog-first, like the Postgres floor's apply. On a database already up to
/// date it reads the catalog and sends no CREATE, ALTER or DROP at all, as the server's own query log confirms; it sends
/// DDL only for what is missing or different, such as a changed retention window.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class SchemaCatalogTests(ClickHouseFixture fx)
{
    [Fact]
    public async Task An_ensure_on_an_up_to_date_database_sends_no_ddl()
    {
        var db = await CreateDatabaseAsync();
        var first = await ClickHouseSchema.ApplyAsync(db);
        Assert.Contains(first, sql => sql.Contains("CREATE TABLE IF NOT EXISTS observer_spans", StringComparison.Ordinal));
        Assert.Contains(first, sql => sql.Contains("CREATE MATERIALIZED VIEW", StringComparison.Ordinal));
        // A fresh table is created with its TTL, settings and indexes: nothing is altered after it.
        Assert.DoesNotContain(first, sql => sql.StartsWith("ALTER", StringComparison.Ordinal));

        var before = await DdlLoggedAsync(db);
        Assert.True(before > 0, "the query log records this database's DDL");
        Assert.Empty(await ClickHouseSchema.ApplyAsync(db));
        await ClickHouseSchema.EnsureAsync(db);
        Assert.Equal(before, await DdlLoggedAsync(db));
    }

    [Fact]
    public async Task A_changed_retention_window_alters_only_the_ttls()
    {
        var db = await CreateDatabaseAsync();
        await ClickHouseSchema.EnsureAsync(db, retentionDays: 30, rollupRetentionDays: 90);

        var sent = await ClickHouseSchema.ApplyAsync(db, retentionDays: 14, rollupRetentionDays: 90);
        Assert.Equal(
            [
                "ALTER TABLE observer_spans MODIFY TTL toDateTime(received_at) + INTERVAL 14 DAY",
                "ALTER TABLE observer_logs MODIFY TTL toDateTime(received_at) + INTERVAL 14 DAY",
            ],
            sent);
        Assert.Equal(8, (await ClickHouseSchema.ApplyAsync(db, retentionDays: 14, rollupRetentionDays: 60))
            .Count(sql => sql.Contains("MODIFY TTL", StringComparison.Ordinal)));
        Assert.Empty(await ClickHouseSchema.ApplyAsync(db, retentionDays: 14, rollupRetentionDays: 60));
    }

    // CREATE, ALTER and DROP statements the server logged as run in the database.
    private static async Task<long> DdlLoggedAsync(string db)
    {
        await using var conn = new ClickHouseConnection(db);
        await conn.OpenAsync();
        await using (var flush = conn.CreateCommand())
        {
            flush.CommandText = "SYSTEM FLUSH LOGS";
            await flush.ExecuteNonQueryAsync();
        }
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
SELECT count() FROM system.query_log
WHERE current_database = currentDatabase() AND type = 'QueryStart' AND query_kind IN ('Create', 'Alter', 'Drop')";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private async Task<string> CreateDatabaseAsync()
    {
        var name = $"tobs159_{Guid.NewGuid():N}";
        await using (var conn = new ClickHouseConnection(fx.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE {name}";
            await cmd.ExecuteNonQueryAsync();
        }
        return new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Database = name }.ConnectionString;
    }
}
