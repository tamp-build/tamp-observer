using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Alerting.Tests;

/// <summary>
/// TOBS-148: the saved relay host is <c>host[:port]</c>. The factory used to hand the whole string to
/// <see cref="SmtpChannelOptions.Host"/> and leave the port at 25, so a configured port was never dialled and a
/// value like <c>relay:587</c> was looked up as a host name.
/// </summary>
public sealed class ChannelFactorySmtpTests
{
    private static ChannelSettings With(string host, bool useSsl = true) => new()
    {
        Smtp = new SmtpConfig { Enabled = true, Host = host, From = "observer@example.test", To = "a@example.test, b@example.test", UseSsl = useSsl },
    };

    [Theory]
    [InlineData("relay.example.test", "relay.example.test", 25)]
    [InlineData("relay.example.test:587", "relay.example.test", 587)]
    [InlineData("[::1]:2525", "::1", 2525)]
    [InlineData("10.1.2.3:465", "10.1.2.3", 465)]
    public void The_port_in_the_host_field_is_passed_through(string saved, string host, int port)
    {
        var options = ChannelFactory.SmtpOptions(With(saved));

        Assert.Equal(host, options.Host);
        Assert.Equal(port, options.Port);
        Assert.Equal(["a@example.test", "b@example.test"], options.To);
        Assert.Equal("observer@example.test", options.From);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UseSsl_is_still_carried_from_the_settings(bool useSsl)
    {
        Assert.Equal(useSsl, ChannelFactory.SmtpOptions(With("relay.example.test:587", useSsl)).UseSsl);
    }

    [Fact]
    public void A_stored_value_that_does_not_parse_keeps_the_old_behaviour()
    {
        // Saved before validation existed: passed through on the default port so the send fails with the relay's
        // own error, rather than the factory throwing and taking every other channel down with it.
        var options = ChannelFactory.SmtpOptions(With(" relay internal "));

        Assert.Equal("relay internal", options.Host);
        Assert.Equal(SmtpRelayAddress.DefaultPort, options.Port);
    }

    [Fact]
    public void Build_uses_the_parsed_options()
    {
        using var http = new HttpClient();

        var built = Assert.IsType<SmtpChannel>(ChannelFactory.Build("smtp", With("relay.example.test:587"), http));
        var live = Assert.IsType<SmtpChannel>(Assert.Single(ChannelFactory.BuildEnabled(With("[::1]:2525"), http)));

        Assert.Equal(("relay.example.test", 587), (built.Options.Host, built.Options.Port));
        Assert.Equal(("::1", 2525), (live.Options.Host, live.Options.Port));
    }
}
