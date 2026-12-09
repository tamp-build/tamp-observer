using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-152: the API applies its whole Postgres schema as it starts, before its workers start and before it serves a
/// request. The API boots against an empty database while the evaluator applies the same schema, with the health
/// watcher and the alert delivery worker on, then takes a burst of concurrent first requests while the watcher makes
/// its first tick. Nothing may fail on DDL, no first request may wait behind it, and nothing after startup may create a
/// table or a function.
/// <para>"Waited behind it" is read from the server rather than from a stopwatch: the server logs every lock wait that
/// lasts a second or more (<see cref="LockWaitLoggingPostgresFixture"/>), and a request held up by DDL is one of those.
/// A wall-clock bound would also catch a connection the test machine's port forwarding was slow to carry, which says
/// nothing about the schema.</para>
/// </summary>
[Trait("Category", "Integration")]
[Collection(EnvironmentCollection.Name)]
public sealed class StartupSchemaIntegrationTests(StartupSchemaIntegrationTests.LockWaitLoggingPostgresFixture pg)
    : IClassFixture<StartupSchemaIntegrationTests.LockWaitLoggingPostgresFixture>, IAsyncLifetime
{
    private const string AdminEmail = "admin@startup.test";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    /// <summary>A server that logs each lock wait of a second or more ("process N still waiting for ...").</summary>
    public sealed class LockWaitLoggingPostgresFixture() : PostgresFixture(["log_lock_waits=on", "deadlock_timeout=1s"]);

    private readonly string _blobDir = Path.Combine(Path.GetTempPath(), "tobs-startup-it-" + Guid.NewGuid().ToString("N"));
    private string _conn = null!;

    public async Task InitializeAsync() => _conn = await pg.CreateDatabaseAsync();

    public async Task DisposeAsync()
    {
        await pg.DropDatabaseAsync(_conn);
        if (Directory.Exists(_blobDir))
            Directory.Delete(_blobDir, recursive: true);
    }

    [Fact]
    public async Task An_api_on_an_empty_database_serves_concurrent_first_requests_without_ddl()
    {
        Assert.Equal(0, await ObserverObjectsAsync()); // an empty database: nothing created yet

        var logs = new CapturingLoggerProvider();
        await using var api = new Factory(logs);
        using (new EnvScope(("OBSERVER_DB", _conn), ("OBSERVER_REPLAY_BLOB", _blobDir),
                   (HealthWatchSettings.EnabledKey, "1"), ("OBSERVER_SCHEMA_APPLY", null)))
        {
            // The evaluator applies the same schema while the API starts: the advisory lock serializes them.
            using var evaluatorDocs = ObserverStore.For(_conn);
            var evaluator = Task.Run(() => ObserverSchema.ApplyAsync(evaluatorDocs, _conn));
            _ = api.Services;
            await evaluator;
        }

        var created = await ObserverObjectsAsync();
        Assert.True(created > 0, "the startup apply created the schema");
        var waitsAtStartup = LockWaits(await pg.ServerLogAsync()).ToHashSet();
        var watcher = api.Services.GetServices<IHostedService>().OfType<HealthWatcher>().Single();

        await api.Services.GetRequiredService<IAllowedIdentityStore>().AddAsync(AdminEmail, Role.Admin);
        var project = new Project
        {
            Id = Guid.NewGuid(), Key = "key-" + Guid.NewGuid().ToString("N"), Name = "startup", CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        await using (var session = api.Services.GetRequiredService<Marten.IDocumentStore>().LightweightSession())
        {
            session.Store(project);
            await session.SaveChangesAsync();
        }

        // The first request of each kind, all at once, while the watcher makes its first tick.
        string[] paths =
        [
            $"/api/projects/{project.Id}/issues", $"/api/projects/{project.Id}/issues/counts",
            $"/api/projects/{project.Id}/issues/triage", $"/api/projects/{project.Id}/sessions",
            $"/api/projects/{project.Id}/releases", $"/api/projects/{project.Id}/environments",
            $"/api/projects/{project.Id}/areas", $"/api/projects/{project.Id}/alerts",
            $"/api/projects/{project.Id}/latency?start=0&end=1000", $"/api/projects/{project.Id}/series?start=0&end=1000",
            "/api/projects", "/api/health/storage", "/api/health/overview", "/api/health/events",
        ];
        var results = await Task.WhenAll(paths.Select(async path =>
        {
            using var client = PostgresApiFixture.As(api, AdminEmail);
            using var response = await client.GetAsync(path);
            return (Path: path, Status: response.StatusCode);
        }));

        var errors = string.Join("\n", logs.Entries.Where(e => e.Level >= LogLevel.Error));
        Assert.All(results, r => Assert.True(
            (int)r.Status is >= 200 and < 300, $"{r.Path} answered {(int)r.Status}\n{errors}"));

        // Let the watcher finish its first tick, then nothing may have failed on the way.
        var deadline = DateTime.UtcNow + Deadline;
        while (watcher.TicksRun == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        Assert.True(watcher.TicksRun >= 1, "the health watcher ticked");

        // No error the server raised (a duplicate catalog key, a table that already exists, one that does not yet).
        Assert.Empty(logs.Entries.Where(e => e.Exception is not null && IsServerError(e.Exception)).Select(e => e.ToString()));
        // Startup made every table and function; the requests and the workers made none.
        Assert.Equal(created, await ObserverObjectsAsync());
        // And nothing they ran waited a second on a lock.
        var newWaits = LockWaits(await pg.ServerLogAsync()).Where(w => !waitsAtStartup.Contains(w)).ToList();
        Assert.Empty(newWaits);
    }

    [Fact]
    public async Task A_restart_on_an_existing_schema_applies_nothing_new()
    {
        var logs = new CapturingLoggerProvider();
        using (new EnvScope(("OBSERVER_DB", _conn), ("OBSERVER_REPLAY_BLOB", _blobDir),
                   (HealthWatchSettings.EnabledKey, "0"), ("OBSERVER_SCHEMA_APPLY", null)))
        {
            await using (var first = new Factory(logs))
                _ = first.Services;
            var created = await ObserverObjectsAsync();

            await using var restarted = new Factory(logs);
            _ = restarted.Services;
            Assert.Equal(created, await ObserverObjectsAsync());
        }
        Assert.Equal(2, logs.Entries.Count(e => e.Message.StartsWith("Database schema applied", StringComparison.Ordinal)));
    }

    private static IEnumerable<string> LockWaits(string serverLog) =>
        serverLog.Split('\n').Where(l => l.Contains("still waiting for", StringComparison.Ordinal)).Select(l => l.Trim());

    private static bool IsServerError(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
            if (e is PostgresException)
                return true;
        return ex is AggregateException agg && agg.InnerExceptions.Any(IsServerError);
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

    /// <summary>The real host on the database the environment names, with only the IdP swapped for the test scheme
    /// and every log entry captured.</summary>
    internal sealed class Factory(CapturingLoggerProvider logs) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) =>
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                services.AddSingleton<ILoggerProvider>(logs);
            });
    }

    internal sealed record LogEntry(string Category, LogLevel Level, string Message, Exception? Exception)
    {
        public override string ToString() => $"{Level} {Category}: {Message} {Exception}";
    }

    /// <summary>Records every log entry of every host it is added to.</summary>
    internal sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();

        public IReadOnlyCollection<LogEntry> Entries => _entries;

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _entries);

        public void Dispose() { }

        private sealed class Logger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                    entries.Enqueue(new LogEntry(category, logLevel, formatter(state, exception), exception));
            }
        }
    }
}
