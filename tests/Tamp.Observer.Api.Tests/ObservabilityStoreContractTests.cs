using System.Reflection;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
using Tamp.Observer.Storage.DuckDb;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-135: the read interface carries no default bodies. A default used to let a provider that lacked a read
/// inherit an empty answer, which the UI showed as "no data" (no metrics, no issue links, every session's error count
/// "unknown") instead of failing to build. Every member must be abstract, so each provider has to answer it itself.
/// </summary>
public sealed class ObservabilityStoreContractTests
{
    [Fact]
    public void Every_read_is_abstract()
    {
        var withBodies = typeof(IObservabilityStore)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(m => !m.IsAbstract)
            .Select(m => m.Name)
            .ToList();

        Assert.Empty(withBodies);
    }

    [Theory]
    [InlineData(typeof(MartenObservabilityStore))]
    [InlineData(typeof(DuckDbObservabilityStore))]
    [InlineData(typeof(ClickHouseObservabilityStore))]
    public void Every_provider_implements_every_read(Type provider)
    {
        var map = provider.GetInterfaceMap(typeof(IObservabilityStore));
        var notOwn = map.TargetMethods.Where(m => m.DeclaringType != provider).Select(m => m.Name).ToList();

        Assert.Equal(typeof(IObservabilityStore).GetMethods().Length, map.TargetMethods.Length);
        Assert.Empty(notOwn);
    }
}
