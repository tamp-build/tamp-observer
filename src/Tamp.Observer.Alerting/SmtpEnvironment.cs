using Tamp.Observer.Domain;

namespace Tamp.Observer.Alerting;

/// <summary>
/// What is wrong with an SMTP login, by the rules the saved settings and the environment share (TOBS-219). Each caller
/// words the message for its own surface (a form field, an environment variable).
/// </summary>
public enum SmtpLoginProblem
{
    None,

    /// <summary>A password with no username to log in as.</summary>
    PasswordWithoutUsername,

    /// <summary>A username with no password.</summary>
    UsernameWithoutPassword,

    /// <summary>A login on a relay connection that is not encrypted, which would put the password on the wire in the
    /// clear. <see cref="SmtpChannel"/> refuses that at send time too; this catches it before anything is saved or
    /// started.</summary>
    WithoutTls,
}

public static class SmtpLogin
{
    /// <summary>The first problem with a login of <paramref name="username"/> and <paramref name="password"/> on a
    /// relay connection with TLS <paramref name="useSsl"/>; <see cref="SmtpLoginProblem.None"/> when there is no login
    /// at all, or a complete one over TLS. Blank counts as unset.</summary>
    public static SmtpLoginProblem Check(string? username, string? password, bool useSsl)
    {
        var user = !string.IsNullOrWhiteSpace(username);
        var pass = !string.IsNullOrWhiteSpace(password);
        if (!user && !pass)
            return SmtpLoginProblem.None;
        if (!user)
            return SmtpLoginProblem.PasswordWithoutUsername;
        if (!pass)
            return SmtpLoginProblem.UsernameWithoutPassword;
        return useSsl ? SmtpLoginProblem.None : SmtpLoginProblem.WithoutTls;
    }
}

/// <summary>
/// The evaluator's SMTP channel from its environment (ADR 0016), used while the saved settings enable no channel. The
/// channel is configured by <see cref="HostKey"/>, <see cref="FromKey"/> and <see cref="ToKey"/>; TLS is on unless
/// <see cref="NoTlsKey"/> is <c>1</c>; <see cref="UsernameKey"/> and <see cref="PasswordKey"/> log in (TOBS-219).
/// </summary>
public static class SmtpEnvironment
{
    public const string HostKey = "OBSERVER_ALERT_SMTP_HOST";
    public const string FromKey = "OBSERVER_ALERT_SMTP_FROM";
    public const string ToKey = "OBSERVER_ALERT_SMTP_TO";
    public const string NoTlsKey = "OBSERVER_ALERT_SMTP_NO_TLS";
    public const string UsernameKey = "OBSERVER_ALERT_SMTP_USERNAME";
    public const string PasswordKey = "OBSERVER_ALERT_SMTP_PASSWORD";

    /// <summary>
    /// The channel's options, or null when the host, sender or recipients is unset or empty (the channel is off). A
    /// configuration that cannot be sent with is refused here, so the evaluator fails at startup rather than at its
    /// first alert: a host that is not <c>host[:port]</c> (TOBS-148), a username without a password or the reverse,
    /// and a login with <see cref="NoTlsKey"/> set, since that would send the password unencrypted. Messages name the
    /// variables, never their values.
    /// </summary>
    public static SmtpChannelOptions? Options(Func<string, string?> env)
    {
        if (env(HostKey) is not { Length: > 0 } host || env(FromKey) is not { Length: > 0 } from || env(ToKey) is not { Length: > 0 } to)
            return null;

        // host[:port], parsed the same way as the admin-configured relay (TOBS-148). A value that does not parse fails
        // startup rather than quietly dialling "host:port" on port 25.
        if (!SmtpRelayAddress.TryParse(host, out var relay, out var hostError))
            throw new InvalidOperationException($"{HostKey} is not a valid host[:port]: {hostError}");

        // TLS is on unless explicitly disabled (tamp-observer#15). The opt-out exists so a plaintext-only relay on a
        // trusted path stays usable; it has to be asked for by name.
        var useSsl = !string.Equals(env(NoTlsKey), "1", StringComparison.Ordinal);
        var username = env(UsernameKey) is { } u && !string.IsNullOrWhiteSpace(u) ? u.Trim() : null;
        // A password is taken as given: leading or trailing spaces can be part of one. Blank means unset.
        var password = env(PasswordKey) is { } p && !string.IsNullOrWhiteSpace(p) ? p : null;

        var problem = SmtpLogin.Check(username, password, useSsl);
        if (problem != SmtpLoginProblem.None)
            throw new InvalidOperationException(problem switch
            {
                SmtpLoginProblem.PasswordWithoutUsername => $"{PasswordKey} is set without {UsernameKey}: set the username to log in as, or unset the password.",
                SmtpLoginProblem.UsernameWithoutPassword => $"{UsernameKey} is set without {PasswordKey}: set the password, or unset the username.",
                _ => $"{UsernameKey} is set with {NoTlsKey}=1: the SMTP login would send the password unencrypted. "
                    + $"Use a relay that offers TLS and unset {NoTlsKey}, or send without a login.",
            });

        return new SmtpChannelOptions
        {
            Host = relay.Host,
            Port = relay.Port,
            From = from,
            To = to.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            UseSsl = useSsl,
            Username = username,
            Password = password,
        };
    }
}
