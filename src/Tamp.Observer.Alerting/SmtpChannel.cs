using System.Net;
using System.Net.Mail;

namespace Tamp.Observer.Alerting;

/// <summary>SMTP settings for <see cref="SmtpChannel"/> (ADR 0016).</summary>
public sealed record SmtpChannelOptions
{
    public required string Host { get; init; }
    public int Port { get; init; } = 25;

    /// <summary>
    /// Encrypt the connection. <b>Defaults to true</b>, deliberately: the safe configuration should be
    /// what you get by saying nothing, and the unsafe one should have to be asked for. On port 25 this
    /// means STARTTLS, which is what an internal relay normally offers.
    /// </summary>
    /// <remarks>
    /// This used to default to false, which meant an operator who configured a host, port, username and
    /// password, and nothing else, sent SMTP AUTH credentials in plaintext, with nothing in the code or
    /// the config surface signalling it, and it appeared to work perfectly (csharpsquid:S5332).
    /// </remarks>
    public bool UseSsl { get; init; } = true;

    /// <summary>
    /// Permit SMTP AUTH over an unencrypted connection. Without this, <see cref="SmtpChannel.SendAsync"/>
    /// refuses to send credentials when <see cref="UseSsl"/> is off, rather than quietly putting them on
    /// the wire. Only set it for a relay you control on a path you trust: a loopback or in-enclave MTA
    /// that terminates TLS elsewhere.
    /// </summary>
    public bool AllowPlaintextCredentials { get; init; }

    public string? Username { get; init; }
    public string? Password { get; init; }
    public required string From { get; init; }
    public required IReadOnlyList<string> To { get; init; }
}

/// <summary>
/// Emails alerts via SMTP (ADR 0016). Treated as a non-reachback channel: the air-gap-appropriate case is
/// an internal relay. (An operator pointing it at an external SMTP service is choosing reachback; the
/// common internal-relay case is modelled here.)
/// </summary>
public sealed class SmtpChannel(SmtpChannelOptions options) : INotificationChannel
{
    public string Name => "smtp";
    public bool IsReachback => false;

    /// <summary>The settings this channel sends with (relay host, port, TLS), for inspection.</summary>
    public SmtpChannelOptions Options => options;

    public async Task SendAsync(AlertEvent alert, CancellationToken ct = default)
    {
        // Refuse before touching the network. Putting AUTH credentials on an unencrypted
        // connection is not something to do as a side effect of an unset option -- if an operator
        // genuinely wants it, AllowPlaintextCredentials says so out loud.
        if (!options.UseSsl && !string.IsNullOrEmpty(options.Username) && !options.AllowPlaintextCredentials)
            throw new InvalidOperationException(
                $"SMTP channel refuses to send credentials to {options.Host}:{options.Port} over an " +
                "unencrypted connection. Set UseSsl (preferred), or set AllowPlaintextCredentials " +
                "if the path to this relay is genuinely trusted.");

        using var message = new MailMessage { From = new MailAddress(options.From), Subject = Subject(alert), Body = AlertText.Format(alert) };
        foreach (var to in options.To)
            message.To.Add(to);

        using var client = new SmtpClient(options.Host, options.Port) { EnableSsl = options.UseSsl };
        if (!string.IsNullOrEmpty(options.Username))
            client.Credentials = new NetworkCredential(options.Username, options.Password);

        try
        {
            await client.SendMailAsync(message, ct);
        }
        catch (SmtpException ex) when (LoginNotAccepted(options, ex))
        {
            throw new SmtpException(ex.StatusCode, LoginNotAcceptedMessage(ex.Message));
        }
    }

    /// <summary>
    /// True when a send that offered a login over TLS was refused as not logged in (TOBS-219). SmtpClient never reports
    /// a rejected login: when the relay answers AUTH with a failure (535), it discards that reply, carries on
    /// unauthenticated, and the send then fails at MAIL FROM with the relay's "authentication required" (530). So the
    /// real login reply cannot be recorded. What can be said is that a 530 after a successful STARTTLS, with a login
    /// offered, means the login did not take. 530 is the code <see cref="SmtpStatusCode.MustIssueStartTlsFirst"/>
    /// names, but with TLS already up that reading does not apply; without TLS the same code does mean "STARTTLS
    /// first", which is why this needs <see cref="SmtpChannelOptions.UseSsl"/>.
    /// </summary>
    public static bool LoginNotAccepted(SmtpChannelOptions options, SmtpException ex) =>
        options.UseSsl && !string.IsNullOrEmpty(options.Username) && ex.StatusCode == SmtpStatusCode.MustIssueStartTlsFirst;

    /// <summary>The recorded reason for <see cref="LoginNotAccepted"/>: what most likely happened, then the relay's own
    /// words. The username is not repeated.</summary>
    public static string LoginNotAcceptedMessage(string relaySaid) =>
        "SMTP login not accepted: the relay refused the send as not logged in although a username and password were "
        + "offered over TLS. Check them, and that the relay offers LOGIN, NTLM or GSSAPI (SmtpClient has no PLAIN or "
        + $"CRAM-MD5). SmtpClient does not report the relay's reply to the login; the relay then said: {relaySaid}";

    /// <summary>
    /// The email subject: the alert's <see cref="AlertText.Headline"/> on one line (TOBS-217). The headline carries
    /// the Issue's exception type or title as the sender reported it, which can hold line breaks, and
    /// <see cref="MailMessage.Subject"/> refuses a CR or LF (a header is one line), so such an alert failed on every
    /// attempt while the chat channels delivered it. Each run of line breaks becomes one space.
    /// </summary>
    public static string Subject(AlertEvent alert) =>
        string.Join(' ', AlertText.Headline(alert).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
}
