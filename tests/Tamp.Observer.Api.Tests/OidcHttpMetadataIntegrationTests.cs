using System.Net;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-129, against a real database: with <c>OBSERVER_OIDC_ALLOW_HTTP=1</c> the API reads the stored enforcement
/// posture as it starts and refuses to run on an enforcing or locked instance. The posture is the same document the
/// enforcement badge reads, written the way an operator's change would land.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class OidcHttpMetadataIntegrationTests(PostgresApiFixture fx)
{
    [Theory]
    [InlineData(EnforcementMode.Enforcing, false)]
    [InlineData(EnforcementMode.Enforcing, true)]
    [InlineData(EnforcementMode.Advisory, true)]
    public async Task An_enforcing_or_locked_instance_will_not_start_with_http_idp_metadata(EnforcementMode mode, bool locked)
    {
        try
        {
            await fx.StoreAsync(new InstanceSettings { EnforcementMode = mode, Locked = locked });

            var ex = Assert.ThrowsAny<Exception>(() => fx.Boot(("OBSERVER_OIDC_ALLOW_HTTP", "1")));

            Assert.Contains("OBSERVER_OIDC_ALLOW_HTTP=1 is refused", Messages(ex));
        }
        finally
        {
            await fx.StoreAsync(new InstanceSettings());
        }
    }

    [Fact]
    public async Task An_advisory_instance_starts_with_http_idp_metadata()
    {
        await fx.StoreAsync(new InstanceSettings());

        await using var app = fx.Boot(("OBSERVER_OIDC_ALLOW_HTTP", "1"));
        using var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task An_enforcing_instance_starts_normally_with_https_idp_metadata()
    {
        try
        {
            await fx.StoreAsync(new InstanceSettings { EnforcementMode = EnforcementMode.Enforcing, Locked = true });

            await using var app = fx.Boot(("OBSERVER_OIDC_ALLOW_HTTP", null));
            using var client = app.CreateClient();

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        }
        finally
        {
            await fx.StoreAsync(new InstanceSettings());
        }
    }

    private static string Messages(Exception ex)
    {
        var messages = new List<string>();
        for (Exception? e = ex; e is not null; e = e.InnerException)
            messages.Add(e.Message);
        return string.Join(" | ", messages);
    }
}
