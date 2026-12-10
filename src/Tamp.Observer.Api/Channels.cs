using System.Globalization;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

// Notification-channel admin surface (ADR 0016, TOBS-29, design 7.5): editable per-channel config, send-test,
// and a routing matrix. Secrets (Slack webhook, Telegram bot token, SMTP password) are never serialized back to the
// browser; a field reports only whether it is set, and a blank value on save keeps the stored secret. Each secret can
// also be cleared on purpose (SmtpUpdate.ClearPassword, SlackUpdate.ClearWebhookUrl, TelegramUpdate.ClearBotToken), since
// a relay that stops needing a login, or a webhook or bot that is retired, must be able to lose it (TOBS-219, TOBS-221).

/// <summary>The whole channels admin view: posture, each channel's config, the alert-kind catalog, and routing.</summary>
public sealed record ChannelsView(
    string Mode,
    bool ReachbackAllowed,
    IReadOnlyList<ChannelConfigView> Channels,
    IReadOnlyList<AlertKindView> AlertKinds,
    IReadOnlyList<RoutingRow> Routing);

/// <summary>One channel card: its nature, whether the current mode permits it, its fields, and last test.
/// <see cref="UseSsl"/> is the SMTP channel's TLS choice (TOBS-221), null for the other channels.</summary>
public sealed record ChannelConfigView(
    string Type,
    string Label,
    bool Reachback,
    string? OutsideHost,
    bool AllowedUnderMode,
    bool Enabled,
    bool Configured,
    IReadOnlyList<ChannelFieldView> Fields,
    ChannelTestView? LastTest,
    bool? UseSsl = null);

/// <summary>A single config input. Secret fields never carry <see cref="Value"/>; <see cref="Set"/> says whether
/// one is stored so the UI can show "configured" and accept a replacement.</summary>
public sealed record ChannelFieldView(string Key, string Label, string? Value, bool Secret, bool Set, string? Placeholder);

/// <summary>The outcome of the last send-test for a channel.</summary>
public sealed record ChannelTestView(DateTime AtUtc, bool Ok, long Ms, string? Error);

/// <summary>An alert kind for the routing matrix rows. Planned kinds are shown but do not fire yet.</summary>
public sealed record AlertKindView(string Key, string Name, bool Planned);

/// <summary>One routing-matrix row: an alert-kind key and the channel type keys it reaches.</summary>
public sealed record RoutingRow(string Kind, IReadOnlyList<string> Channels);

// ---- update payloads (admin writes) ----

/// <summary>A config save. A null section leaves that channel untouched. A null/blank secret keeps the stored one.</summary>
public sealed record ChannelConfigUpdate(SmtpUpdate? Smtp, SlackUpdate? Slack, TelegramUpdate? Telegram);

/// <summary>The SMTP section of a config save. <see cref="Username"/> is an ordinary field (blank clears it).
/// <see cref="Password"/> is a secret: blank keeps the stored one, and only <see cref="ClearPassword"/> removes it
/// (TOBS-219). Sending a new password and asking to clear in the same write is refused. <see cref="UseSsl"/> encrypts
/// the connection to the relay (STARTTLS), on unless sent as false (TOBS-221); a login is refused with it off.</summary>
public sealed record SmtpUpdate(
    bool Enabled, string? Host, string? From, string? To,
    string? Username = null, string? Password = null, bool ClearPassword = false, bool UseSsl = true);

/// <summary>The Slack section of a config save. <see cref="WebhookUrl"/> is a secret: blank keeps the stored one, and
/// only <see cref="ClearWebhookUrl"/> removes it (TOBS-221). Sending a new URL and asking to clear in the same write is
/// refused.</summary>
public sealed record SlackUpdate(bool Enabled, string? WebhookUrl, bool ClearWebhookUrl = false);

/// <summary>The Telegram section of a config save. <see cref="BotToken"/> is a secret: blank keeps the stored one, and
/// only <see cref="ClearBotToken"/> removes it (TOBS-221). Sending a new token and asking to clear in the same write is
/// refused. <see cref="ChatId"/> is an ordinary field (blank clears it).</summary>
public sealed record TelegramUpdate(bool Enabled, string? BotToken, string? ChatId, bool ClearBotToken = false);

/// <summary>A routing-matrix save: the full set of rows replaces the stored matrix.</summary>
public sealed record RoutingUpdate(IReadOnlyList<RoutingRow> Rows);

/// <summary>Maps persisted <see cref="ChannelSettings"/> to the admin view and applies admin writes back.</summary>
public static class ChannelMapper
{
    /// <summary>The alert-kind catalog (design 7.5). Only the non-planned kinds actually dispatch today.</summary>
    public static readonly IReadOnlyList<AlertKindView> AlertKinds =
    [
        new("NewIssue", "New issue", false),
        new("RegressedIssue", "Regressed issue", false),
        new("Health", "Health warning (opened, resolved)", false),
        new("Spike", "Spike (errors/min over baseline)", true),
        new("Threshold", "Threshold", true),
        new("Heartbeat", "Heartbeat (telemetry stopped)", true),
    ];

    private static string Label(string type) => type switch
    {
        "smtp" => "Email (SMTP)",
        "slack" => "Slack",
        "telegram" => "Telegram",
        _ => type,
    };

    /// <summary>
    /// Whether a reachback channel may be used, or given somewhere to send, under <paramref name="mode"/>: the
    /// <see cref="Loosening.ComponentReachback"/> loosening, asked at the enforcement gate like every other (ADR 0002).
    /// Channels are instance-wide, so <paramref name="mode"/> is the instance's effective mode with no project.
    /// </summary>
    public static bool ReachbackAllowed(EnforcementMode mode) =>
        new EnforcementGate(mode).Allows(Loosening.ComponentReachback, advisoryOverride: true);

    public static ChannelsView Build(ChannelSettings s, EnforcementMode mode)
    {
        var reachbackAllowed = ReachbackAllowed(mode);

        var channels = ChannelFactory.Types.Select(type =>
        {
            var reachback = ChannelFactory.IsReachback(type);
            s.LastTest.TryGetValue(type, out var test);
            return new ChannelConfigView(
                type,
                Label(type),
                reachback,
                ChannelFactory.OutsideHost(type),
                AllowedUnderMode: !reachback || reachbackAllowed,
                Enabled: Enabled(type, s),
                Configured: ChannelFactory.Configured(type, s),
                Fields: Fields(type, s),
                LastTest: test is null ? null : new ChannelTestView(test.AtUtc, test.Ok, test.Ms, test.Error),
                UseSsl: type == "smtp" ? s.Smtp.UseSsl : null);
        }).ToList();

        var routing = AlertKinds.Select(k =>
            new RoutingRow(k.Key, s.Routing.TryGetValue(k.Key, out var c) ? c : [])).ToList();

        return new ChannelsView(mode.ToString(), reachbackAllowed, channels, AlertKinds, routing);
    }

    private static bool Enabled(string type, ChannelSettings s) => type switch
    {
        "smtp" => s.Smtp.Enabled,
        "slack" => s.Slack.Enabled,
        "telegram" => s.Telegram.Enabled,
        _ => false,
    };

    private static IReadOnlyList<ChannelFieldView> Fields(string type, ChannelSettings s) => type switch
    {
        "smtp" =>
        [
            new("host", "Relay host", s.Smtp.Host, false, !string.IsNullOrWhiteSpace(s.Smtp.Host), "smtp.enclave.internal:25"),
            new("from", "From", s.Smtp.From, false, !string.IsNullOrWhiteSpace(s.Smtp.From), "observer@enclave.internal"),
            new("to", "To", s.Smtp.To, false, !string.IsNullOrWhiteSpace(s.Smtp.To), "oncall@enclave.internal"),
            new("username", "Username", s.Smtp.Username, false, !string.IsNullOrWhiteSpace(s.Smtp.Username), "only if the relay needs a login"),
            new("password", "Password", null, true, !string.IsNullOrWhiteSpace(s.Smtp.Password), "only if the relay needs a login"),
        ],
        "slack" =>
        [
            new("webhookUrl", "Webhook URL", null, true, s.Slack.Configured, "https://hooks.slack.com/services/…"),
        ],
        "telegram" =>
        [
            new("botToken", "Bot token", null, true, !string.IsNullOrWhiteSpace(s.Telegram.BotToken), "123456:ABC…"),
            new("chatId", "Chat id", s.Telegram.ChatId, false, !string.IsNullOrWhiteSpace(s.Telegram.ChatId), "-100…"),
        ],
        _ => [],
    };

    /// <summary>
    /// Validate a config write against the stored settings before anything is applied (TOBS-148). Every non-blank
    /// value supplied must be well formed, and a channel may only be enabled when it would be configured after the
    /// save (a blank secret counts as the stored one). Returns field errors keyed <c>type.field</c>, matching the
    /// view's field keys (<c>smtp.host</c>, <c>slack.webhookUrl</c>, ...) plus <c>type.enabled</c> and
    /// <c>smtp.useSsl</c>; empty when the write is valid. Messages never echo the submitted value, since some fields
    /// are secrets. A secret's clear flag counts as removing the stored secret, and asking for one beside a new value
    /// is refused on the secret's key.
    /// </summary>
    public static Dictionary<string, string[]> Validate(ChannelSettings current, ChannelConfigUpdate u)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        void Fail(string key, string message) => errors[key] = [message];

        if (u.Smtp is { } smtp)
        {
            if (!string.IsNullOrWhiteSpace(smtp.Host) && !SmtpRelayAddress.TryParse(smtp.Host, out _, out var hostError))
                Fail("smtp.host", hostError!);
            if (!string.IsNullOrWhiteSpace(smtp.From) && !ChannelValues.IsMailbox(smtp.From.Trim()))
                Fail("smtp.from", "Enter one email address, e.g. observer@example.internal.");
            if (!string.IsNullOrWhiteSpace(smtp.To) && ChannelValues.RecipientError(smtp.To) is { } toError)
                Fail("smtp.to", toError);
            var configured = !string.IsNullOrWhiteSpace(smtp.Host) && !string.IsNullOrWhiteSpace(smtp.From) && !string.IsNullOrWhiteSpace(smtp.To);
            if (smtp.Enabled && !configured)
                Fail("smtp.enabled", "Fill in the relay host, From and To before enabling email.");
            SmtpLoginErrors(current, smtp, Fail);
        }
        if (u.Slack is { } slack)
        {
            var typed = !string.IsNullOrWhiteSpace(slack.WebhookUrl);
            if (slack.ClearWebhookUrl && typed)
                Fail("slack.webhookUrl", "Enter a new webhook URL or clear the stored one, not both.");
            else if (typed && !ChannelValues.IsWebhookUrl(slack.WebhookUrl!.Trim()))
                Fail("slack.webhookUrl", "Enter an absolute http or https URL.");
            var configured = typed || (!slack.ClearWebhookUrl && current.Slack.Configured);
            if (slack.Enabled && !configured)
                Fail("slack.enabled", slack.ClearWebhookUrl
                    ? "Turn Slack off to clear its webhook URL, or enter a new one."
                    : "Enter a webhook URL before enabling Slack.");
        }
        if (u.Telegram is { } tg)
        {
            var typed = !string.IsNullOrWhiteSpace(tg.BotToken);
            if (tg.ClearBotToken && typed)
                Fail("telegram.botToken", "Enter a new bot token or clear the stored one, not both.");
            else if (typed && !ChannelValues.IsBotToken(tg.BotToken!.Trim()))
                Fail("telegram.botToken", "A bot token looks like 123456:ABC-def_ghi.");
            if (!string.IsNullOrWhiteSpace(tg.ChatId) && !ChannelValues.IsChatId(tg.ChatId.Trim()))
                Fail("telegram.chatId", "Enter a numeric chat id (may be negative) or @channelusername.");
            var token = typed || (!tg.ClearBotToken && !string.IsNullOrWhiteSpace(current.Telegram.BotToken));
            if (tg.Enabled && !(token && !string.IsNullOrWhiteSpace(tg.ChatId)))
                Fail("telegram.enabled", tg.ClearBotToken && !typed
                    ? "Turn Telegram off to clear its bot token, or enter a new one."
                    : "Enter a bot token and chat id before enabling Telegram.");
        }
        return errors;
    }

    /// <summary>
    /// The SMTP login rules (TOBS-219), checked against the login as it would be after the save: a blank password is
    /// the stored one, <see cref="SmtpUpdate.ClearPassword"/> removes it. A username needs a password and the reverse,
    /// and a login needs TLS to the relay, since without it the password would cross the network in the clear
    /// (<see cref="SmtpChannel"/> refuses to send it then, so the save is refused rather than leave a channel that
    /// cannot send). The TLS choice is the submitted <see cref="SmtpUpdate.UseSsl"/> (TOBS-221): turning TLS off while a
    /// login is kept is refused on <c>smtp.useSsl</c>, and a login saved while TLS stays off on <c>smtp.username</c>.
    /// </summary>
    private static void SmtpLoginErrors(ChannelSettings current, SmtpUpdate smtp, Action<string, string> fail)
    {
        if (smtp.ClearPassword && !string.IsNullOrWhiteSpace(smtp.Password))
        {
            fail("smtp.password", "Enter a new password or clear the stored one, not both.");
            return;
        }
        if (!string.IsNullOrWhiteSpace(smtp.Username) && smtp.Username.Trim().Any(char.IsControl))
        {
            fail("smtp.username", "A username cannot contain line breaks or other control characters.");
            return;
        }
        var password = smtp.ClearPassword ? null : string.IsNullOrWhiteSpace(smtp.Password) ? current.Smtp.Password : smtp.Password;
        switch (SmtpLogin.Check(smtp.Username, password, smtp.UseSsl))
        {
            case SmtpLoginProblem.PasswordWithoutUsername:
                fail("smtp.username", "Enter the username for this password, or clear the password.");
                break;
            case SmtpLoginProblem.UsernameWithoutPassword:
                fail("smtp.password", "Enter the password for this username, or leave the username blank to send without a login.");
                break;
            case SmtpLoginProblem.WithoutTls when current.Smtp.UseSsl:
                fail("smtp.useSsl",
                    "TLS cannot be turned off while a login is set: the password would cross the network unencrypted. " +
                    "Clear the username and password first, or keep TLS on.");
                break;
            case SmtpLoginProblem.WithoutTls:
                fail("smtp.username",
                    "A login is refused while TLS to this relay is off: the password would cross the network unencrypted. " +
                    "Turn TLS on to use a login.");
                break;
        }
    }

    /// <summary>
    /// <see cref="Validate(ChannelSettings, ChannelConfigUpdate)"/>, plus the enforcement refusal (ADR 0002, TOBS-215):
    /// when <paramref name="mode"/> refuses <see cref="Loosening.ComponentReachback"/>, a write may not enable a
    /// reachback channel that is disabled, nor give one a webhook URL, bot token or chat id other than the stored one.
    /// Leaving a reachback channel as stored, disabling it, clearing its webhook URL or bot token (TOBS-221), or blanking
    /// its chat id are not loosenings and pass, so the admin form (which posts every channel back) still saves an SMTP
    /// change. SMTP is not reachback, so every SMTP change, TLS off included, is left to the format checks. A refused
    /// field replaces any format error on the same key; messages never echo the submitted value.
    /// </summary>
    public static Dictionary<string, string[]> Validate(ChannelSettings current, ChannelConfigUpdate u, EnforcementMode mode)
    {
        var errors = Validate(current, u);
        if (ReachbackAllowed(mode))
            return errors;
        var refused = $"Refused under {mode} mode: reachback channel.";
        void Refuse(string key) => errors[key] = [refused];
        static bool Changes(string? submitted, string? stored) =>
            !string.IsNullOrWhiteSpace(submitted) && !string.Equals(submitted.Trim(), stored?.Trim(), StringComparison.Ordinal);

        if (u.Slack is { } slack)
        {
            if (slack.Enabled && !current.Slack.Enabled)
                Refuse("slack.enabled");
            if (Changes(slack.WebhookUrl, current.Slack.WebhookUrl))
                Refuse("slack.webhookUrl");
        }
        if (u.Telegram is { } tg)
        {
            if (tg.Enabled && !current.Telegram.Enabled)
                Refuse("telegram.enabled");
            if (Changes(tg.BotToken, current.Telegram.BotToken))
                Refuse("telegram.botToken");
            if (Changes(tg.ChatId, current.Telegram.ChatId))
                Refuse("telegram.chatId");
        }
        return errors;
    }

    /// <summary>Apply a config write in place. Secrets are preserved when the incoming value is blank and removed only by
    /// their clear flag: <see cref="SmtpUpdate.ClearPassword"/>, <see cref="SlackUpdate.ClearWebhookUrl"/>,
    /// <see cref="TelegramUpdate.ClearBotToken"/>.</summary>
    public static void Apply(ChannelSettings s, ChannelConfigUpdate u)
    {
        if (u.Smtp is { } smtp)
        {
            s.Smtp.Enabled = smtp.Enabled;
            s.Smtp.Host = Trim(smtp.Host);
            s.Smtp.From = Trim(smtp.From);
            s.Smtp.To = Trim(smtp.To);
            s.Smtp.Username = Trim(smtp.Username);
            s.Smtp.UseSsl = smtp.UseSsl;
            // A secret: blank keeps the stored password, ClearPassword removes it. Stored as typed, not trimmed, since
            // spaces at either end can be part of a password.
            if (smtp.ClearPassword)
                s.Smtp.Password = null;
            else if (!string.IsNullOrWhiteSpace(smtp.Password))
                s.Smtp.Password = smtp.Password;
        }
        if (u.Slack is { } slack)
        {
            s.Slack.Enabled = slack.Enabled;
            if (slack.ClearWebhookUrl)
                s.Slack.WebhookUrl = null;
            else if (!string.IsNullOrWhiteSpace(slack.WebhookUrl))
                s.Slack.WebhookUrl = slack.WebhookUrl.Trim();
        }
        if (u.Telegram is { } tg)
        {
            s.Telegram.Enabled = tg.Enabled;
            if (tg.ClearBotToken)
                s.Telegram.BotToken = null;
            else if (!string.IsNullOrWhiteSpace(tg.BotToken))
                s.Telegram.BotToken = tg.BotToken.Trim();
            s.Telegram.ChatId = Trim(tg.ChatId);
        }
    }

    /// <summary>
    /// Validate a routing write before anything is applied (TOBS-153). Every row must name an alert kind of
    /// <see cref="AlertKinds"/>, once, and every channel in it a channel type of <see cref="ChannelFactory.Types"/>;
    /// names match case-insensitively. Returns errors keyed <c>rows[i].kind</c> and <c>rows[i].channels</c> naming the
    /// unknown values (or <c>rows</c> when there are none), empty when the write is valid. Without this, an unknown
    /// name was dropped from the saved matrix and the save still reported success.
    /// </summary>
    public static Dictionary<string, string[]> ValidateRouting(RoutingUpdate u)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (u.Rows is null)
        {
            errors["rows"] = ["rows is required"];
            return errors;
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < u.Rows.Count; i++)
        {
            var row = u.Rows[i];
            if (row is null)
            {
                errors[$"rows[{i}]"] = ["a row must name an alert kind and its channels"];
                continue;
            }
            if (CanonicalKind(row.Kind) is not { } kind)
                errors[$"rows[{i}].kind"] =
                    [$"unknown alert kind '{row.Kind}' (known: {string.Join(", ", AlertKinds.Select(k => k.Key))})"];
            else if (!seen.Add(kind))
                errors[$"rows[{i}].kind"] = [$"alert kind '{kind}' appears in more than one row"];
            var unknown = (row.Channels ?? []).Where(c => CanonicalType(c) is null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (unknown.Count > 0)
                errors[$"rows[{i}].channels"] =
                    [$"unknown channel type {string.Join(", ", unknown.Select(c => $"'{c}'"))} (known: {string.Join(", ", ChannelFactory.Types)})"];
        }
        return errors;
    }

    /// <summary>Replace the stored routing matrix with the given rows, validated first by <see cref="ValidateRouting"/>.
    /// Kind and channel names are stored in their canonical spelling, the one dispatch and the view look up.</summary>
    public static void ApplyRouting(ChannelSettings s, RoutingUpdate u)
    {
        var map = new Dictionary<string, List<string>>();
        foreach (var row in u.Rows)
        {
            if (CanonicalKind(row.Kind) is not { } kind)
                continue;
            map[kind] = (row.Channels ?? []).Select(CanonicalType).OfType<string>().Distinct().ToList();
        }
        s.Routing = map;
    }

    private static string? CanonicalKind(string? kind) =>
        AlertKinds.Select(k => k.Key).FirstOrDefault(k => string.Equals(k, kind?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string? CanonicalType(string? type) =>
        ChannelFactory.Types.FirstOrDefault(t => string.Equals(t, type?.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string? Trim(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

/// <summary>Shape checks for channel config values (TOBS-148). Each takes a trimmed, non-blank value.</summary>
public static partial class ChannelValues
{
    // A bare address: no display name, angle brackets, quoting, comments, whitespace or second address. Anything
    // MailAddress would accept beyond this (a display name, a quoted local part, a domain literal) is refused
    // because it lets one field smuggle a different recipient or header text past a reader of the form.
    [GeneratedRegex(@"^[^\s<>""(),;:\\\[\]@]+@[^\s<>""(),;:\\\[\]@]+$")]
    private static partial Regex BareAddress();

    [GeneratedRegex(@"^[0-9]+:[A-Za-z0-9_-]+$")]
    private static partial Regex BotToken();

    [GeneratedRegex(@"^-?[0-9]{1,19}$")]
    private static partial Regex NumericChatId();

    // A public channel or group username: 5 to 32 characters, a letter first, then letters, digits or underscores.
    [GeneratedRegex(@"^@[A-Za-z][A-Za-z0-9_]{3,31}$")]
    private static partial Regex ChannelUsername();

    /// <summary>True when <paramref name="value"/> is exactly one plain email address.</summary>
    public static bool IsMailbox(string value)
    {
        if (!BareAddress().IsMatch(value))
            return false;
        return MailAddress.TryCreate(value, out var address)
            && address.DisplayName.Length == 0
            && string.Equals(address.Address, value, StringComparison.Ordinal);
    }

    /// <summary>Null when <paramref name="value"/> is a comma-separated list of one or more plain addresses
    /// (empty entries from a stray comma are ignored); otherwise why not.</summary>
    public static string? RecipientError(string value)
    {
        var entries = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length == 0)
            return "Enter at least one email address.";
        return entries.All(IsMailbox)
            ? null
            : "Enter email addresses separated by commas, e.g. oncall@example.internal, ops@example.internal.";
    }

    /// <summary>True for an absolute http or https URL with a host.</summary>
    public static bool IsWebhookUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && !string.IsNullOrEmpty(uri.Host);

    /// <summary>True for a Telegram bot token, <c>digits:token</c>.</summary>
    public static bool IsBotToken(string value) => BotToken().IsMatch(value);

    /// <summary>True for a numeric chat id (a 64-bit integer, may be negative) or <c>@channelusername</c>.</summary>
    public static bool IsChatId(string value) =>
        ChannelUsername().IsMatch(value)
        || (NumericChatId().IsMatch(value) && long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _));
}
