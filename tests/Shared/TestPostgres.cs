using DotNet.Testcontainers.Builders;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Tamp.Observer.Tests.Shared;

/// <summary>The one way the integration suites build a disposable Postgres container (TOBS-89).</summary>
/// <remarks>
/// The postgres image starts a temporary server for initialisation, stops it, then starts the real one. The module's
/// own readiness check can pass on the temporary server, and a host connection made in that window (notably over
/// <c>localhost</c>, which resolves to <c>::1</c> first) can be accepted and then never answered, so the first open
/// fails with "Timeout during reading attempt" after 15 s. The window grows with machine load, which is why the
/// failures came and went. Waiting until a real connection from the host succeeds closes it.
/// </remarks>
internal static class TestPostgres
{
    public const string Image = "postgres:16-alpine";

    public static PostgreSqlBuilder Builder() =>
        new PostgreSqlBuilder(Image)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilDatabaseIsAvailable(NpgsqlFactory.Instance));

    /// <summary>
    /// The container's connection string with test timeouts (TOBS-151) and a small connection footprint (TOBS-152).
    /// Npgsql's defaults (15 s to open, 30 s per command) are tuned for a production server, not a container sharing a
    /// loaded developer machine with other suites.
    /// <para>On the Docker Desktop development host, the published container ports carried only 26 to 34 open
    /// connections at once, shared by every container (measured: the next open, to this container or another, was
    /// accepted, never answered, and reset 30 s later). That open fails as "Exception while reading from stream", so a
    /// test sees a 500 after exactly 30 s, or a lock it could not take. Npgsql's defaults keep an idle pooled connection
    /// for 5 minutes, so a few suites running at once used the whole allowance between them. Here idle connections close
    /// after 2 s, and one pool opens at most 10.</para>
    /// </summary>
    public static string ConnectionString(PostgreSqlContainer container) =>
        new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        {
            Timeout = 60,
            CommandTimeout = 120,
            ConnectionIdleLifetime = 2,
            ConnectionPruningInterval = 1,
            MaxPoolSize = 10,
        }.ConnectionString;

    /// <summary>
    /// <paramref name="connectionString"/> with a pool that opens at most <paramref name="maxPoolSize"/> connections
    /// (TOBS-158), for a test that fans out concurrent workers. Every worker that builds a store of its own (as a
    /// separate process would) gets a pool of its own, so the test's connections add up per worker: bounded here, a
    /// worker waits for its pool rather than opening one more connection past the host's allowance described on
    /// <see cref="ConnectionString"/>, and the test keeps its contention on the database within a known footprint.
    /// </summary>
    public static string WithMaxPoolSize(string connectionString, int maxPoolSize) =>
        new NpgsqlConnectionStringBuilder(connectionString) { MaxPoolSize = maxPoolSize }.ConnectionString;
}
