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
    /// The container's connection string with test timeouts (TOBS-151). Npgsql's defaults (15 s to open, 30 s per
    /// command) are tuned for a production server, not a container sharing a loaded developer machine with other
    /// suites: there, a fixture's first open or a burst of parallel tests timed out on different tests each run.
    /// </summary>
    public static string ConnectionString(PostgreSqlContainer container) =>
        new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        {
            Timeout = 60,
            CommandTimeout = 120,
        }.ConnectionString;
}
