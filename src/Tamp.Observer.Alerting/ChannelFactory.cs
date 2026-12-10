using Tamp.Observer.Domain;

namespace Tamp.Observer.Alerting;

/// <summary>
/// Builds <see cref="INotificationChannel"/> instances from persisted <see cref="ChannelSettings"/> (ADR 0016,
/// TOBS-29). Shared by the admin API (send-test, which builds a single channel) and the evaluator host (which
/// builds every enabled channel for live dispatch), so the two never drift on what "configured" means.
/// </summary>
public static class ChannelFactory
{
    /// <summary>The channel type keys this installation supports, in display order.</summary>
    public static readonly IReadOnlyList<string> Types = ["smtp", "slack", "telegram"];

    /// <summary>True for channels that leave the installation's network (gated under enforcing/locked).</summary>
    public static bool IsReachback(string type) => type is "slack" or "telegram";

    /// <summary>The outside host a reachback channel reaches, for the "unavailable" explanation; null otherwise.</summary>
    public static string? OutsideHost(string type) => type switch
    {
        "slack" => "hooks.slack.com",
        "telegram" => "api.telegram.org",
        _ => null,
    };

    /// <summary>True when the channel has enough configuration to send, ignoring its enabled flag.</summary>
    public static bool Configured(string type, ChannelSettings s) => type switch
    {
        "smtp" => s.Smtp.Configured,
        "slack" => s.Slack.Configured,
        "telegram" => s.Telegram.Configured,
        _ => false,
    };

    /// <summary>Build one channel from settings, or null if that type is not configured.</summary>
    public static INotificationChannel? Build(string type, ChannelSettings s, HttpClient http) => type switch
    {
        "smtp" when s.Smtp.Configured => new SmtpChannel(SmtpOptions(s)),
        "slack" when s.Slack.Configured => new SlackChannel(http, s.Slack.WebhookUrl!),
        "telegram" when s.Telegram.Configured => new TelegramChannel(http, s.Telegram.BotToken!, s.Telegram.ChatId!),
        _ => null,
    };

    /// <summary>
    /// The SMTP options for saved settings. The relay host is <c>host[:port]</c> (TOBS-148), parsed by the same
    /// <see cref="SmtpRelayAddress"/> the admin API validates with, so a saved port is the port that is dialled.
    /// A stored value that does not parse (saved before validation existed) is passed through as the host on the
    /// default port, which is how it behaved before, so the send fails with the relay's own error. The TLS choice
    /// and the login (TOBS-219) are carried through as saved.
    /// </summary>
    public static SmtpChannelOptions SmtpOptions(ChannelSettings s)
    {
        var (host, port) = SmtpRelayAddress.TryParse(s.Smtp.Host, out var relay, out _)
            ? (relay.Host, relay.Port)
            : (s.Smtp.Host!.Trim(), SmtpRelayAddress.DefaultPort);
        return new SmtpChannelOptions
        {
            Host = host,
            Port = port,
            From = s.Smtp.From!,
            To = s.Smtp.To!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            // Carried through rather than left to the option default, so the admin-configured
            // choice is the one that takes effect (tamp-observer#15).
            UseSsl = s.Smtp.UseSsl,
            // The saved login (TOBS-219). A blank username means no login, and then no password is handed over
            // either. Plaintext credentials are never allowed from saved settings: a login with TLS off is refused at
            // save, and if a stored document has one anyway the channel refuses to send it (AllowPlaintextCredentials
            // stays false).
            Username = string.IsNullOrWhiteSpace(s.Smtp.Username) ? null : s.Smtp.Username.Trim(),
            Password = string.IsNullOrWhiteSpace(s.Smtp.Username) || string.IsNullOrWhiteSpace(s.Smtp.Password) ? null : s.Smtp.Password,
        };
    }

    /// <summary>Build every enabled and configured channel for live dispatch.</summary>
    public static List<INotificationChannel> BuildEnabled(ChannelSettings s, HttpClient http)
    {
        var list = new List<INotificationChannel>();
        if (s.Smtp.Enabled && Build("smtp", s, http) is { } smtp) list.Add(smtp);
        if (s.Slack.Enabled && Build("slack", s, http) is { } slack) list.Add(slack);
        if (s.Telegram.Enabled && Build("telegram", s, http) is { } tg) list.Add(tg);
        return list;
    }

    /// <summary>
    /// The live dispatcher for saved settings (ADR 0016, TOBS-29): every enabled channel with the routing matrix,
    /// or <paramref name="fallback"/> with no routing when the saved settings enable no channel. A saved matrix
    /// with no row at all delivers every kind to every enabled channel; once rows exist, a kind with no row (or an
    /// empty one) reaches nobody. Shared by the evaluator (issue alerts) and the API (health alerts) so both route
    /// the same way. With a <paramref name="recorder"/>, every alert and its per-channel outcomes go to the alert
    /// history after the fan-out (TOBS-99); a recording failure goes to <paramref name="onRecordError"/>.
    /// </summary>
    public static AlertDispatcher Dispatcher(
        ChannelSettings? settings, HttpClient http, IReadOnlyList<INotificationChannel> fallback,
        Action<string, Exception>? onError = null, IAlertRecorder? recorder = null, Action<Exception>? onRecordError = null)
    {
        var (channels, routing) = Live(settings, http, fallback);
        return new AlertDispatcher(channels, onError, routing, recorder, onRecordError);
    }

    /// <summary>The live channels and routing for saved settings, as <see cref="Dispatcher"/> uses them: every enabled
    /// channel with the saved routing matrix (null when no row is saved), or <paramref name="fallback"/> with no
    /// routing when the saved settings enable no channel. The outbox delivery worker resolves its channels the same
    /// way on every attempt (TOBS-128).</summary>
    public static (IReadOnlyList<INotificationChannel> Channels, IReadOnlyDictionary<AlertKind, IReadOnlySet<string>>? Routing) Live(
        ChannelSettings? settings, HttpClient http, IReadOnlyList<INotificationChannel> fallback)
    {
        if (settings is not null && (settings.Smtp.Enabled || settings.Slack.Enabled || settings.Telegram.Enabled))
        {
            var map = Routing(settings);
            return (BuildEnabled(settings, http), map.Count > 0 ? map : null);
        }
        return (fallback, null);
    }

    /// <summary>Translate the stored routing matrix to a dispatcher map. Planned alert kinds that are not real
    /// <see cref="AlertKind"/> values are dropped (they cannot fire yet), and so is a key that is not a kind's name:
    /// a number such as "0" names no kind, however Enum.TryParse would read it (TOBS-130).</summary>
    public static Dictionary<AlertKind, IReadOnlySet<string>> Routing(ChannelSettings s)
    {
        var map = new Dictionary<AlertKind, IReadOnlySet<string>>();
        foreach (var (kind, channels) in s.Routing)
            if (EnumNames.TryParse<AlertKind>(kind, out var k))
                map[k] = channels.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return map;
    }
}
