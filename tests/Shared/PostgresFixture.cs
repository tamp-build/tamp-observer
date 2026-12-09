using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// One Postgres container for a whole test class, taken through <c>IClassFixture&lt;PostgresFixture&gt;</c> (TOBS-89).
/// </summary>
/// <remarks>
/// xUnit builds a new instance of the test class for every test, so a container held in an instance field is
/// started and stopped once per test, and with the classes running in parallel a suite starts a dozen servers at
/// once. Here the class shares one server. A test that reads or rebuilds anything database-wide takes a database of
/// its own from <see cref="CreateDatabaseAsync"/> (CREATE DATABASE on a running server is cheap) and so still starts
/// from an empty one; tests that scope every read to a fresh project id can share <see cref="ConnectionString"/>.
/// </remarks>
public class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres;

    public PostgresFixture() : this([])
    {
    }

    /// <summary>A server started with extra <c>-c name=value</c> settings, for a fixture that needs them.</summary>
    protected PostgresFixture(IReadOnlyList<string> serverSettings)
    {
        var builder = TestPostgres.Builder();
        if (serverSettings.Count > 0)
            builder = builder.WithCommand([.. serverSettings.SelectMany(s => new[] { "-c", s })]);
        _postgres = builder.Build();
    }

    /// <summary>The server's default database, shared by every test in the class.</summary>
    public string ConnectionString => TestPostgres.ConnectionString(_postgres);

    /// <summary>Everything the server has logged so far.</summary>
    public async Task<string> ServerLogAsync()
    {
        var (stdout, stderr) = await _postgres.GetLogsAsync();
        return stdout + stderr;
    }

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    /// <summary>A new, empty database on the shared server; returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var name = "t_" + Guid.NewGuid().ToString("N");
        await ExecuteAsync($"CREATE DATABASE \"{name}\"");
        return new NpgsqlConnectionStringBuilder(ConnectionString) { Database = name }.ConnectionString;
    }

    /// <summary>
    /// Drops a database made by <see cref="CreateDatabaseAsync"/>, ending any session still connected to it, so idle
    /// pooled connections from finished tests do not pile up on the shared server.
    /// </summary>
    public async Task DropDatabaseAsync(string connectionString)
    {
        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        await using (var pooled = new NpgsqlConnection(connectionString))
            NpgsqlConnection.ClearPool(pooled);
        await ExecuteAsync($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
