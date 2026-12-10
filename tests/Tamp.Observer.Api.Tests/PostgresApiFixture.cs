using Tamp.Observer.Tests.Shared;
using Marten;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// Boots the real API pipeline against a throwaway Postgres (Testcontainers): the real Marten stores, the real
/// admission list and the filesystem replay blob store, with only the external IdP swapped for the header-driven
/// test scheme. One container and one host are shared by the whole collection; tests isolate themselves by
/// working in their own freshly-created projects.
/// </summary>
public sealed class PostgresApiFixture : IAsyncLifetime
{
    public const string AdminEmail = "admin@int.test";
    public const string EditorEmail = "editor@int.test";
    public const string ViewerEmail = "viewer@int.test";

    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();
    private readonly string _blobDir = Path.Combine(Path.GetTempPath(), "tobs-api-it-" + Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program> _factory = null!;

    public IDocumentStore Docs => _factory.Services.GetRequiredService<IDocumentStore>();

    /// <summary>The shared database, for the plain tables the API reads directly (the alert history).</summary>
    public string ConnectionString => TestPostgres.ConnectionString(_postgres);

    /// <summary>The shared host's services, for reading process-wide state such as the parsed source-map cache.</summary>
    public IServiceProvider Services => _factory.Services;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        _factory = Boot();

        var allow = _factory.Services.GetRequiredService<IAllowedIdentityStore>();
        await allow.AddAsync(AdminEmail, Role.Admin);
        await allow.AddAsync(EditorEmail, Role.Editor);
        await allow.AddAsync(ViewerEmail, Role.Viewer);
    }

    /// <summary>
    /// Boot a host on the shared database. The API reads its floor config from environment variables when the
    /// host boots (Program.cs), so they are set for exactly the duration of the boot and restored afterwards;
    /// the collection runs alone, so no other host can observe them.
    /// </summary>
    public WebApplicationFactory<Program> Boot(params (string Name, string? Value)[] extra)
    {
        using var env = new EnvScope(
            [("OBSERVER_DB", ConnectionString), ("OBSERVER_REPLAY_BLOB", _blobDir), .. extra]);
        var factory = new Factory();
        try
        {
            _ = factory.Services;
        }
        catch
        {
            // A host that refuses to start (TOBS-129) is still disposed.
            factory.Dispose();
            throw;
        }
        return factory;
    }

    /// <summary>A client the test IdP asserts as <paramref name="email"/>, against <paramref name="factory"/>.</summary>
    public static HttpClient As(WebApplicationFactory<Program> factory, string email)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, email);
        client.DefaultRequestHeaders.Add(TestAuthHandler.EmailHeader, email);
        return client;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
        if (Directory.Exists(_blobDir))
            Directory.Delete(_blobDir, recursive: true);
    }

    /// <summary>An unauthenticated client (for the anonymous front doors and 401 checks).</summary>
    public HttpClient Anonymous() => _factory.CreateClient();

    /// <summary>A client the test IdP asserts as <paramref name="email"/>.</summary>
    public HttpClient As(string email) => As(_factory, email);

    /// <summary>Store documents directly, the way the evaluator would have written them.</summary>
    public async Task StoreAsync(params object[] documents)
    {
        await using var session = Docs.LightweightSession();
        foreach (var doc in documents)
            session.Store(doc);
        await session.SaveChangesAsync();
    }

    /// <summary>The consent verdict a recorder states on every chunk once the host approved (ADR 0011 section 4).</summary>
    public static KeyValuePair<string, string> ReplayConsent => new("tamp.replay.consent", "granted");

    /// <summary>Flag a session for recording, the way the server-side capture trigger would (ADR 0011 section 2): open
    /// for an hour unless <paramref name="expiresAtUtc"/> says otherwise (TOBS-230).</summary>
    public Task TriggerReplayAsync(Guid projectId, string sessionId, DateTimeOffset? expiresAtUtc = null)
    {
        var now = DateTimeOffset.UtcNow;
        return StoreAsync(new ReplayCaptureTrigger
        {
            Id = ReplayCaptureTrigger.IdFor(projectId, sessionId),
            ProjectId = projectId,
            SessionId = sessionId,
            TriggeredAtUtc = now,
            ExpiresAtUtc = expiresAtUtc ?? now.AddHours(1),
            Reason = "test",
        });
    }

    /// <summary>A fresh project with a unique key, so each test reads only what it wrote.</summary>
    public async Task<Project> NewProjectAsync(string? name = null)
    {
        var project = new Project
        {
            Id = Guid.NewGuid(),
            Key = "key-" + Guid.NewGuid().ToString("N"),
            Name = name ?? "proj-" + Guid.NewGuid().ToString("N")[..8],
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        await StoreAsync(project);
        return project;
    }

    private sealed class Factory : WebApplicationFactory<Program>
    {
        // A host that refuses to start (TOBS-129) reports its own error, not a disposal it raced (TOBS-194).
        protected override IHost CreateHost(IHostBuilder builder) => HostStartupFailure.CreateHost(builder, base.CreateHost);

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) =>
            builder.ConfigureTestServices(services =>
                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { }));
    }
}

/// <summary>Shares one Postgres and host across the integration tests. Runs alone because a host boot reads
/// process environment variables.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PostgresApiCollection : ICollectionFixture<PostgresApiFixture>
{
    public const string Name = "postgres-api";
}
