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

    /// <summary>TOBS-219: the saved login reaches the channel. It used to be dropped here, so no installation could log
    /// in to its relay.</summary>
    [Fact]
    public void The_saved_login_is_carried_to_the_channel()
    {
        var s = With("relay.example.test:587");
        s.Smtp.Username = " alerts ";
        s.Smtp.Password = " pass word ";

        var options = ChannelFactory.SmtpOptions(s);

        Assert.Equal("alerts", options.Username);
        Assert.Equal(" pass word ", options.Password);
        Assert.True(options.UseSsl);
        Assert.False(options.AllowPlaintextCredentials);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("  ", "orphaned")]
    public void No_username_means_no_login_and_no_password_handed_over(string? username, string? password)
    {
        var s = With("relay.example.test:587");
        s.Smtp.Username = username;
        s.Smtp.Password = password;

        var options = ChannelFactory.SmtpOptions(s);

        Assert.Null(options.Username);
        Assert.Null(options.Password);
    }

    [Fact]
    public async Task A_stored_login_with_tls_off_is_refused_by_the_channel_not_sent_in_plaintext()
    {
        // The admin API refuses to save this; a document that holds it anyway still never sends the password unencrypted.
        var s = With("relay.invalid:25", useSsl: false);
        s.Smtp.Username = "alerts";
        s.Smtp.Password = "pw";
        using var http = new HttpClient();
        var channel = ChannelFactory.Build("smtp", s, http)!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => channel.SendAsync(
            new AlertEvent(AlertKind.NewIssue, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fp", "t", "E", 1, 1)));
    }
}
