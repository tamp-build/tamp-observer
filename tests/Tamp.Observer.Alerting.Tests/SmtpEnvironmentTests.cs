using Tamp.Observer.Alerting;
using Xunit;

namespace Tamp.Observer.Alerting.Tests;

/// <summary>
/// The evaluator's SMTP channel from its environment. TOBS-219 added the login (<c>OBSERVER_ALERT_SMTP_USERNAME</c> and
/// <c>_PASSWORD</c>): before, the environment had no way to set one. Half a login, or a login without TLS, fails
/// startup with a message naming the variables and never their values.
/// </summary>
public sealed class SmtpEnvironmentTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] extra)
    {
        var map = new Dictionary<string, string>
        {
            [SmtpEnvironment.HostKey] = "relay.example.test:587",
            [SmtpEnvironment.FromKey] = "observer@example.test",
            [SmtpEnvironment.ToKey] = "a@example.test, b@example.test",
        };
        foreach (var (key, value) in extra)
            map[key] = value;
        return key => map.TryGetValue(key, out var v) ? v : null;
    }

    [Fact]
    public void The_variable_names_match_the_existing_smtp_family()
    {
        Assert.Equal("OBSERVER_ALERT_SMTP_USERNAME", SmtpEnvironment.UsernameKey);
        Assert.Equal("OBSERVER_ALERT_SMTP_PASSWORD", SmtpEnvironment.PasswordKey);
    }

    [Theory]
    [InlineData(SmtpEnvironment.HostKey)]
    [InlineData(SmtpEnvironment.FromKey)]
    [InlineData(SmtpEnvironment.ToKey)]
    public void The_channel_is_off_without_host_from_and_to(string missing)
    {
        var env = Env((missing, ""));

        Assert.Null(SmtpEnvironment.Options(env));
    }

    [Fact]
    public void Without_a_login_the_channel_sends_over_tls_without_credentials()
    {
        var options = SmtpEnvironment.Options(Env())!;

        Assert.Equal(("relay.example.test", 587), (options.Host, options.Port));
        Assert.Equal("observer@example.test", options.From);
        Assert.Equal(["a@example.test", "b@example.test"], options.To);
        Assert.True(options.UseSsl);
        Assert.Null(options.Username);
        Assert.Null(options.Password);
    }

    [Fact]
    public void A_login_is_carried_with_the_username_trimmed_and_the_password_as_given()
    {
        var options = SmtpEnvironment.Options(Env((SmtpEnvironment.UsernameKey, " alerts "), (SmtpEnvironment.PasswordKey, " pass word ")))!;

        Assert.Equal("alerts", options.Username);
        Assert.Equal(" pass word ", options.Password);
        Assert.True(options.UseSsl);
        Assert.False(options.AllowPlaintextCredentials);
    }

    [Fact]
    public void A_plaintext_relay_without_a_login_is_still_allowed()
    {
        var options = SmtpEnvironment.Options(Env((SmtpEnvironment.NoTlsKey, "1")))!;

        Assert.False(options.UseSsl);
    }

    [Fact]
    public void A_password_without_a_username_fails_startup()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SmtpEnvironment.Options(Env((SmtpEnvironment.PasswordKey, "SECRET-pw"))));

        Assert.Contains(SmtpEnvironment.PasswordKey, ex.Message, StringComparison.Ordinal);
        Assert.Contains(SmtpEnvironment.UsernameKey, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_username_without_a_password_fails_startup()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SmtpEnvironment.Options(Env((SmtpEnvironment.UsernameKey, "alerts"), (SmtpEnvironment.PasswordKey, "  "))));

        Assert.StartsWith($"{SmtpEnvironment.UsernameKey} is set without {SmtpEnvironment.PasswordKey}", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_login_without_tls_fails_startup_rather_than_sending_the_password_in_the_clear()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SmtpEnvironment.Options(Env(
            (SmtpEnvironment.UsernameKey, "alerts"), (SmtpEnvironment.PasswordKey, "SECRET-pw"), (SmtpEnvironment.NoTlsKey, "1"))));

        Assert.Contains($"{SmtpEnvironment.NoTlsKey}=1", ex.Message, StringComparison.Ordinal);
        Assert.Contains("unencrypted", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_relay_that_does_not_parse_still_fails_startup()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => SmtpEnvironment.Options(Env((SmtpEnvironment.HostKey, "relay.example.test:0"))));

        Assert.StartsWith($"{SmtpEnvironment.HostKey} is not a valid host[:port]", ex.Message, StringComparison.Ordinal);
    }
}
