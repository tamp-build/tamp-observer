using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// The SMTP relay field is <c>host[:port]</c> (TOBS-148). The admin form's placeholder has always shown
/// <c>smtp.example:25</c>, but the port was never split off, so any value with a port could not connect.
/// </summary>
public sealed class SmtpRelayAddressTests
{
    [Theory]
    [InlineData("relay.internal", "relay.internal", 25)]
    [InlineData("relay.internal:25", "relay.internal", 25)]
    [InlineData("relay.internal:587", "relay.internal", 587)]
    [InlineData("  relay.internal:587  ", "relay.internal", 587)]
    [InlineData("relay.internal.:2525", "relay.internal", 2525)]
    [InlineData("localhost", "localhost", 25)]
    [InlineData("mail-1.corp-x.example", "mail-1.corp-x.example", 25)]
    [InlineData("10.0.0.5", "10.0.0.5", 25)]
    [InlineData("10.0.0.5:465", "10.0.0.5", 465)]
    [InlineData("[::1]", "::1", 25)]
    [InlineData("[::1]:2525", "::1", 2525)]
    [InlineData("[fd00::12:5]:65535", "fd00::12:5", 65535)]
    [InlineData("relay.internal:1", "relay.internal", 1)]
    public void Parses_a_host_and_optional_port(string text, string host, int port)
    {
        Assert.True(SmtpRelayAddress.TryParse(text, out var address, out var error), error);
        Assert.Equal(new SmtpRelayAddress(host, port), address);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relay.internal:")]
    [InlineData("relay.internal:0")]
    [InlineData("relay.internal:65536")]
    [InlineData("relay.internal:99999999999")]
    [InlineData("relay.internal:-1")]
    [InlineData("relay.internal:+25")]
    [InlineData("relay.internal:2 5")]
    [InlineData("relay.internal:abc")]
    [InlineData(":25")]
    [InlineData("relay internal")]
    [InlineData("relay_internal")]
    [InlineData("-relay.internal")]
    [InlineData("relay-.internal")]
    [InlineData("relay..internal")]
    [InlineData("http://relay.internal")]
    [InlineData("user@relay.internal")]
    [InlineData("relay.internal/25")]
    [InlineData("256.0.0.1")]
    [InlineData("10.0.0")]
    [InlineData("::1")]
    [InlineData("fd00::1:25")]
    [InlineData("[::1")]
    [InlineData("[::1]25")]
    [InlineData("[10.0.0.5]:25")]
    [InlineData("[relay.internal]:25")]
    [InlineData("[fe80::1%eth0]:25")]
    public void Refuses_anything_else_with_a_reason(string? text)
    {
        Assert.False(SmtpRelayAddress.TryParse(text, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void A_label_longer_than_63_characters_is_refused()
    {
        Assert.True(SmtpRelayAddress.TryParse(new string('a', 63) + ".internal", out _, out _));
        Assert.False(SmtpRelayAddress.TryParse(new string('a', 64) + ".internal", out _, out _));
    }

    [Fact]
    public void The_reason_does_not_echo_the_value()
    {
        Assert.False(SmtpRelayAddress.TryParse("not a url", out _, out var error));
        Assert.DoesNotContain("not a url", error, StringComparison.Ordinal);
    }
}
