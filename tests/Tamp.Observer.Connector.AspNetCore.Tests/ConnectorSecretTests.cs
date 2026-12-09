using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>An exporter credential never renders as its value.</summary>
public sealed class ConnectorSecretTests
{
    [Fact]
    public void ToString_and_interpolation_are_redacted()
    {
        var secret = new ConnectorSecret("Bearer top-secret");

        Assert.Equal("[redacted]", secret.ToString());
        Assert.DoesNotContain("top-secret", $"header={secret}");
        Assert.Equal("Bearer top-secret", secret.Reveal());
    }

    [Fact]
    public void Empty_values_are_rejected()
    {
        Assert.ThrowsAny<ArgumentException>(() => new ConnectorSecret(""));
        Assert.ThrowsAny<ArgumentException>(() => new ConnectorSecret(null!));
    }
}
