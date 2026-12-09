using Testcontainers.Redis;
using Xunit;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// One Valkey container for a whole test class, taken through <c>IClassFixture&lt;ValkeyFixture&gt;</c> (TOBS-89), so
/// the server is started once per class rather than once per test.
/// </summary>
public sealed class ValkeyFixture : IAsyncLifetime
{
    public const string Image = "valkey/valkey:8-alpine";

    private readonly RedisContainer _valkey = new RedisBuilder(Image).Build();

    public string ConnectionString => _valkey.GetConnectionString();

    public Task InitializeAsync() => _valkey.StartAsync();

    public Task DisposeAsync() => _valkey.DisposeAsync().AsTask();
}
