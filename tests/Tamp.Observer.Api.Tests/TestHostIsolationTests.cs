using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-131: a unit-test host must never start background work that reaches a database. The API's default
/// connection string is localhost:5432, which on a developer machine running a local stack is a real database.
/// Every <see cref="WebApplicationFactory{TEntryPoint}"/> in this assembly is listed here; a new one fails
/// <see cref="Every_test_host_is_covered"/> until it is added and proven quiet.
/// </summary>
public sealed class TestHostIsolationTests
{
    // Integration fixtures run against a disposable Testcontainers Postgres, so their background work is fine.
    private static readonly HashSet<Type> IntegrationHosts =
    [
        typeof(PostgresApiFixture).GetNestedType("Factory", System.Reflection.BindingFlags.NonPublic)!,
        typeof(StartupSchemaIntegrationTests.Factory),
    ];

    private static IEnumerable<(Type Type, Func<WebApplicationFactory<Program>> Create)> UnitHosts() =>
    [
        (typeof(ApiFactory), () => new ApiFactory()),
        (typeof(JwtApiFactory), () => new JwtApiFactory(SymbolUploadClients.None, new FakeSymbolUploadTargets(), new RecordingSymbolArtifactStore())),
        (typeof(IssueTriageApiTests.TriageApiFactory), () => new IssueTriageApiTests.TriageApiFactory(Domain.Role.Admin)),
        (typeof(StartupConfigTests.BareFactory), () => new StartupConfigTests.BareFactory()),
    ];

    [Fact]
    public void Every_test_host_is_covered()
    {
        var all = typeof(TestHostIsolationTests).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(WebApplicationFactory<Program>).IsAssignableFrom(t))
            .ToHashSet();
        var covered = UnitHosts().Select(h => h.Type).Concat(IntegrationHosts).ToHashSet();

        Assert.Empty(all.Except(covered).Select(t => t.FullName));
    }

    [Fact]
    public void No_unit_test_host_runs_the_health_watcher()
    {
        foreach (var (type, create) in UnitHosts())
        {
            using var factory = create();
            var hosted = factory.Services.GetServices<IHostedService>().Select(s => s.GetType()).ToList();
            Assert.False(hosted.Contains(typeof(HealthWatcher)), $"{type.Name} starts the health watcher");
            Assert.False(hosted.Contains(typeof(ReplayRetentionService)), $"{type.Name} starts the replay retention pass");
        }
    }

    /// <summary>TOBS-152: the startup schema apply would create every table on the default connection string's
    /// database, so a unit host turns it off.</summary>
    [Fact]
    public void No_unit_test_host_applies_the_schema()
    {
        foreach (var (type, create) in UnitHosts())
        {
            using var factory = create();
            var hosted = factory.Services.GetServices<IHostedService>().Select(s => s.GetType()).ToList();
            Assert.False(hosted.Contains(typeof(ObserverSchemaStartup)), $"{type.Name} applies the schema");
        }
    }
}
