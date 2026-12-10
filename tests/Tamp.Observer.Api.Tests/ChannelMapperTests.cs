using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// ChannelMapper is the admin API's view of notification settings (ADR 0016). It was at 0% coverage
/// (tamp-observer#19) despite holding three things that fail quietly if they break:
///
///   1. Secret masking. ChannelSettings stores the Slack webhook and Telegram bot token, and the admin
///      API must never return them to the browser -- only whether they are SET. A regression here
///      leaks credentials into an HTTP response that looks completely normal.
///   2. Secret preservation. A config write with a blank secret means "leave it alone", not "clear
///      it". Getting that backwards silently de-configures a working channel the next time an admin
///      saves the form without re-typing the token.
///   3. Routing validation. Unknown alert kinds and unknown channel types are refused by name before
///      anything is stored (TOBS-153), never stored, or the evaluator later tries to dispatch to a channel
///      that does not exist, and never silently dropped, or the admin believes a route was saved.
///
/// All pure functions over a settings object, so none of this needs a host.
/// </summary>
public sealed class ChannelMapperTests
{
    private static ChannelSettings Configured() => new()
    {
        Smtp = new SmtpConfig { Enabled = true, Host = "relay.internal:25", From = "o@x", To = "ops@x" },
        Slack = new SlackConfig { Enabled = true, WebhookUrl = "https://hooks.slack.com/services/T/B/secret" },
        Telegram = new TelegramConfig { Enabled = true, BotToken = "123456:SECRET", ChatId = "-100123" },
    };

    // ---- 1. masking ----

    [Fact]
    public void Secret_field_values_are_never_returned_only_whether_they_are_set()
    {
        var view = ChannelMapper.Build(Configured(), EnforcementMode.Advisory);

        foreach (var field in view.Channels.SelectMany(c => c.Fields).Where(f => f.Secret))
        {
            Assert.Null(field.Value);   // the value itself must not travel
            Assert.True(field.Set);     // but the UI still needs to know one exists
        }
    }

    [Fact]
    public void No_stored_secret_appears_anywhere_in_the_serialized_view()
    {
        // The blunt check that survives refactoring: whatever shape the view takes, these strings
        // must not be in it. A new non-secret field carrying a token would slip past the per-field
        // assertion above but not past this.
        var json = System.Text.Json.JsonSerializer.Serialize(
            ChannelMapper.Build(Configured(), EnforcementMode.Advisory));

        // Matched on the DISTINCTIVE part of each stored value, not the host. The Slack field's
        // placeholder is legitimately "https://hooks.slack.com/services/..." -- asserting on the host
        // flagged that UI hint as a leak, which is a false positive in the test, not a bug.
        Assert.DoesNotContain("/T/B/secret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("123456:SECRET", json, StringComparison.Ordinal);

        // And prove the assertion can actually fail, so it is not passing vacuously on a typo.
        Assert.Contains("/T/B/secret", Configured().Slack.WebhookUrl!, StringComparison.Ordinal);
    }

    [Fact]
    public void Non_secret_fields_do_carry_their_values_so_the_form_can_round_trip()
    {
        var view = ChannelMapper.Build(Configured(), EnforcementMode.Advisory);
        var smtp = view.Channels.Single(c => c.Type == "smtp");

        Assert.Equal("relay.internal:25", smtp.Fields.Single(f => f.Key == "host").Value);
        Assert.All(smtp.Fields, f => Assert.False(f.Secret));
    }

    // ---- 2. preservation ----

    [Fact]
    public void A_blank_secret_on_write_preserves_the_stored_one()
    {
        // This is what the admin form posts when the user edits the enabled flag and does not
        // re-type the token. Clearing it here would silently break a working channel.
        var s = Configured();

        ChannelMapper.Apply(s, new ChannelConfigUpdate(
            Smtp: null,
            Slack: new SlackUpdate(Enabled: false, WebhookUrl: null),
            Telegram: new TelegramUpdate(Enabled: false, BotToken: "   ", ChatId: "-100123")));

        Assert.Equal("https://hooks.slack.com/services/T/B/secret", s.Slack.WebhookUrl);
        Assert.Equal("123456:SECRET", s.Telegram.BotToken);
        Assert.False(s.Slack.Enabled);     // the non-secret change still applied
        Assert.False(s.Telegram.Enabled);
    }

    [Fact]
    public void A_non_blank_secret_on_write_replaces_the_stored_one_and_is_trimmed()
    {
        var s = Configured();

        ChannelMapper.Apply(s, new ChannelConfigUpdate(
            Smtp: null,
            Slack: new SlackUpdate(true, "  https://hooks.slack.com/services/NEW  "),
            Telegram: new TelegramUpdate(true, " 999:NEW ", " -200 ")));

        Assert.Equal("https://hooks.slack.com/services/NEW", s.Slack.WebhookUrl);
        Assert.Equal("999:NEW", s.Telegram.BotToken);
        Assert.Equal("-200", s.Telegram.ChatId);
    }

    [Fact]
    public void Blank_non_secret_fields_are_cleared_to_null_rather_than_kept_as_whitespace()
    {
        // Non-secrets are genuinely clearable -- the asymmetry with secrets is the point.
        var s = Configured();

        ChannelMapper.Apply(s, new ChannelConfigUpdate(
            Smtp: new SmtpUpdate(Enabled: true, Host: "   ", From: "", To: null),
            Slack: null, Telegram: null));

        Assert.Null(s.Smtp.Host);
        Assert.Null(s.Smtp.From);
        Assert.Null(s.Smtp.To);
        Assert.False(s.Smtp.Configured);
    }

    [Fact]
    public void An_omitted_channel_block_is_left_entirely_alone()
    {
        var s = Configured();

        ChannelMapper.Apply(s, new ChannelConfigUpdate(Smtp: null, Slack: null, Telegram: null));

        Assert.Equal("relay.internal:25", s.Smtp.Host);
        Assert.True(s.Smtp.Enabled);
        Assert.Equal("https://hooks.slack.com/services/T/B/secret", s.Slack.WebhookUrl);
    }

    // ---- 3. routing validation ----

    [Fact]
    public void Routing_names_unknown_alert_kinds_and_unknown_channel_types()
    {
        var errors = ChannelMapper.ValidateRouting(new RoutingUpdate(
        [
            new RoutingRow("NewIssue", ["smtp", "slack"]),
            new RoutingRow("NotAKind", ["smtp"]),
            new RoutingRow("RegressedIssue", ["smtp", "carrier-pigeon", "fax"]),
        ]));

        Assert.Equal(["rows[1].kind", "rows[2].channels"], errors.Keys.Order());
        Assert.Contains("'NotAKind'", Assert.Single(errors["rows[1].kind"]));
        var channels = Assert.Single(errors["rows[2].channels"]);
        Assert.Contains("'carrier-pigeon'", channels);
        Assert.Contains("'fax'", channels);
        Assert.Contains("smtp, slack, telegram", channels);
    }

    [Fact]
    public void Routing_refuses_a_kind_given_twice_and_a_missing_row_list()
    {
        var twice = ChannelMapper.ValidateRouting(new RoutingUpdate(
            [new RoutingRow("NewIssue", ["smtp"]), new RoutingRow("newissue", ["slack"])]));
        var none = ChannelMapper.ValidateRouting(new RoutingUpdate(null!));

        Assert.Equal(["rows[1].kind"], twice.Keys);
        Assert.Equal(["rows"], none.Keys);
    }

    [Fact]
    public void A_valid_routing_write_has_no_errors_and_is_stored_in_canonical_spelling()
    {
        var s = Configured();
        var update = new RoutingUpdate([new RoutingRow(" newissue ", ["SMTP", "slack"]), new RoutingRow("Health", [])]);

        Assert.Empty(ChannelMapper.ValidateRouting(update));
        ChannelMapper.ApplyRouting(s, update);

        // Dispatch and the view look kinds and types up by their exact keys.
        Assert.Equal(["smtp", "slack"], s.Routing["NewIssue"]);
        Assert.Empty(s.Routing["Health"]);
        Assert.Equal(["smtp", "slack"], ChannelMapper.Build(s, EnforcementMode.Advisory).Routing.Single(r => r.Kind == "NewIssue").Channels);
    }

    [Fact]
    public void Routing_de_duplicates_repeated_channels()
    {
        var s = Configured();

        ChannelMapper.ApplyRouting(s, new RoutingUpdate(
            [new RoutingRow("NewIssue", ["smtp", "smtp", "slack"])]));

        Assert.Equal(["smtp", "slack"], s.Routing["NewIssue"]);
    }

    [Fact]
    public void Routing_replaces_the_matrix_rather_than_merging_into_it()
    {
        // A row the admin removed must actually disappear, not linger from the previous save.
        var s = Configured();
        s.Routing = new Dictionary<string, List<string>> { ["NewIssue"] = ["smtp"], ["RegressedIssue"] = ["slack"] };

        ChannelMapper.ApplyRouting(s, new RoutingUpdate([new RoutingRow("NewIssue", ["slack"])]));

        Assert.Single(s.Routing);
        Assert.Equal(["slack"], s.Routing["NewIssue"]);
    }

    // ---- the enforcement-mode gate ----

    [Fact]
    public void Reachback_channels_are_disallowed_outside_advisory_mode()
    {
        // Slack and Telegram post to the public internet; under a hardened posture the UI must show
        // them as not allowed rather than offering a control that would breach the enclave.
        var enforced = ChannelMapper.Build(Configured(), EnforcementMode.Enforcing);

        Assert.False(enforced.ReachbackAllowed);
        foreach (var c in enforced.Channels.Where(c => c.Reachback))
            Assert.False(c.AllowedUnderMode);
        // SMTP is the non-reachback case and stays available.
        Assert.True(enforced.Channels.Single(c => c.Type == "smtp").AllowedUnderMode);
    }

    [Fact]
    public void The_last_send_test_is_reported_per_channel_and_absent_when_never_run()
    {
        var s = Configured();
        var at = new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc);
        s.LastTest["slack"] = new ChannelTestResult { AtUtc = at, Ok = false, Ms = 812, Error = "HTTP 404" };

        var view = ChannelMapper.Build(s, EnforcementMode.Advisory);

        Assert.Equal(new ChannelTestView(at, false, 812, "HTTP 404"), view.Channels.Single(c => c.Type == "slack").LastTest);
        Assert.Null(view.Channels.Single(c => c.Type == "smtp").LastTest);
    }

    [Fact]
    public void Every_alert_kind_gets_a_routing_row_even_when_nothing_is_routed()
    {
        // The UI renders one row per kind; a missing key would drop a row silently.
        var view = ChannelMapper.Build(new ChannelSettings(), EnforcementMode.Advisory);

        Assert.Equal(ChannelMapper.AlertKinds.Count, view.Routing.Count);
        Assert.All(view.Routing, r => Assert.Empty(r.Channels));
    }

    // ---- 4. validation on save (TOBS-148) ----

    private static ChannelConfigUpdate SmtpOnly(string? host = "relay.internal:587", string? from = "o@x.internal", string? to = "ops@x.internal", bool enabled = true) =>
        new(new SmtpUpdate(enabled, host, from, to), null, null);

    [Fact]
    public void A_well_formed_write_has_no_errors()
    {
        var errors = ChannelMapper.Validate(new ChannelSettings(), new ChannelConfigUpdate(
            new SmtpUpdate(true, "[::1]:2525", "observer@example.internal", "a@example.internal, b@example.internal,"),
            new SlackUpdate(true, "https://hooks.example.test/services/T/B/x"),
            new TelegramUpdate(true, "123456:ABC-def_ghi", "-1001234567890")));

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("relay.internal:0")]
    [InlineData("relay.internal:70000")]
    [InlineData("::1")]
    public void A_bad_relay_host_is_keyed_smtp_host(string host) =>
        Assert.Equal(["smtp.host"], ChannelMapper.Validate(new ChannelSettings(), SmtpOnly(host: host)).Keys);

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("Ops <ops@x.internal>")]
    [InlineData("\"ops\"@x.internal")]
    [InlineData("a@x.internal, b@x.internal")]
    [InlineData("a@x.internal; b@x.internal")]
    [InlineData("a@[10.0.0.1]")]
    [InlineData("a@x.internal\r\nBcc: c@x.internal")]
    public void From_must_be_exactly_one_plain_address(string from) =>
        Assert.Equal(["smtp.from"], ChannelMapper.Validate(new ChannelSettings(), SmtpOnly(from: from)).Keys);

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("ops@x.internal; dev@x.internal")]
    [InlineData("ops@x.internal, Dev <dev@x.internal>")]
    [InlineData("ops@x.internal, nobody")]
    [InlineData(" , ")]
    public void To_must_be_a_comma_separated_list_of_plain_addresses(string to) =>
        Assert.Equal(["smtp.to"], ChannelMapper.Validate(new ChannelSettings(), SmtpOnly(to: to)).Keys);

    [Theory]
    [InlineData("not a url")]
    [InlineData("hooks.example.test/services/x")]
    [InlineData("ftp://hooks.example.test/x")]
    [InlineData("file:///etc/passwd")]
    [InlineData("/services/x")]
    public void A_bad_webhook_is_keyed_slack_webhookUrl(string url) =>
        Assert.Equal(["slack.webhookUrl"], ChannelMapper.Validate(new ChannelSettings(),
            new ChannelConfigUpdate(null, new SlackUpdate(true, url), null)).Keys);

    [Theory]
    [InlineData("ABC:123")]
    [InlineData("123456")]
    [InlineData("123456:")]
    [InlineData("123456:abc def")]
    [InlineData("123456:abc/def")]
    public void A_bad_bot_token_is_keyed_telegram_botToken(string token) =>
        Assert.Equal(["telegram.botToken"], ChannelMapper.Validate(new ChannelSettings(),
            new ChannelConfigUpdate(null, null, new TelegramUpdate(true, token, "-100123"))).Keys);

    [Theory]
    [InlineData("12ab")]
    [InlineData("--100")]
    [InlineData("1.5")]
    [InlineData("@abc")]
    [InlineData("@1channel")]
    [InlineData("channel")]
    [InlineData("99999999999999999999")]
    public void A_bad_chat_id_is_keyed_telegram_chatId(string chat) =>
        Assert.Equal(["telegram.chatId"], ChannelMapper.Validate(new ChannelSettings(),
            new ChannelConfigUpdate(null, null, new TelegramUpdate(true, "123:abc", chat))).Keys);

    [Theory]
    [InlineData("123456789")]
    [InlineData("-1001234567890")]
    [InlineData("@my_channel")]
    public void Numeric_and_username_chat_ids_are_accepted(string chat) =>
        Assert.Empty(ChannelMapper.Validate(new ChannelSettings(),
            new ChannelConfigUpdate(null, null, new TelegramUpdate(true, "123:abc", chat))));

    [Fact]
    public void Several_bad_fields_are_all_reported()
    {
        var errors = ChannelMapper.Validate(new ChannelSettings(), new ChannelConfigUpdate(
            new SmtpUpdate(true, "relay.internal:", "not-an-email", "not-an-email"),
            new SlackUpdate(true, "not a url"),
            null));

        Assert.Equal(["slack.webhookUrl", "smtp.from", "smtp.host", "smtp.to"], errors.Keys.Order(StringComparer.Ordinal));
        Assert.All(errors.Values, v => Assert.False(string.IsNullOrWhiteSpace(Assert.Single(v))));
    }

    [Fact]
    public void Error_messages_never_echo_a_submitted_secret()
    {
        var errors = ChannelMapper.Validate(new ChannelSettings(), new ChannelConfigUpdate(
            null, new SlackUpdate(true, "SECRET-not-a-url"), new TelegramUpdate(true, "SECRET:bad token", "-1")));

        Assert.DoesNotContain(errors.Values.SelectMany(v => v), m => m.Contains("SECRET", StringComparison.Ordinal));
    }

    [Fact]
    public void Blank_values_are_allowed_when_the_channel_stays_disabled()
    {
        var errors = ChannelMapper.Validate(new ChannelSettings(), new ChannelConfigUpdate(
            new SmtpUpdate(false, "", null, "  "),
            new SlackUpdate(false, null),
            new TelegramUpdate(false, "", "")));

        Assert.Empty(errors);
    }

    [Fact]
    public void Enabling_a_channel_that_would_not_be_configured_is_refused()
    {
        var errors = ChannelMapper.Validate(new ChannelSettings(), new ChannelConfigUpdate(
            new SmtpUpdate(true, "relay.internal", "o@x.internal", ""),
            new SlackUpdate(true, null),
            new TelegramUpdate(true, "123:abc", "")));

        Assert.Equal(["slack.enabled", "smtp.enabled", "telegram.enabled"], errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_blank_secret_counts_as_the_stored_one_when_enabling()
    {
        // The form never receives a stored secret, so it posts blank; the channel is still configured.
        var errors = ChannelMapper.Validate(Configured(), new ChannelConfigUpdate(
            null, new SlackUpdate(true, ""), new TelegramUpdate(true, null, "-100123")));

        Assert.Empty(errors);
    }

    // ---- 5. enforcement on save (ADR 0002, TOBS-215) ----

    private static ChannelSettings StoredReachback(bool enabled) => new()
    {
        Slack = new SlackConfig { Enabled = enabled, WebhookUrl = "https://hooks.example.test/services/T/B/old" },
        Telegram = new TelegramConfig { Enabled = enabled, BotToken = "111:old", ChatId = "-100111" },
    };

    [Fact]
    public void ReachbackAllowed_is_the_gates_answer_for_every_mode()
    {
        foreach (var mode in Enum.GetValues<EnforcementMode>())
            Assert.Equal(new EnforcementGate(mode).Allows(Loosening.ComponentReachback, advisoryOverride: true), ChannelMapper.ReachbackAllowed(mode));
        Assert.True(ChannelMapper.ReachbackAllowed(EnforcementMode.Advisory));
        Assert.False(ChannelMapper.ReachbackAllowed(EnforcementMode.Enforcing));
    }

    [Fact]
    public void Enforcing_refuses_enabling_a_disabled_reachback_channel()
    {
        var errors = ChannelMapper.Validate(StoredReachback(enabled: false), new ChannelConfigUpdate(
            null, new SlackUpdate(true, null), new TelegramUpdate(true, null, "-100111")), EnforcementMode.Enforcing);

        Assert.Equal(["slack.enabled", "telegram.enabled"], errors.Keys.Order(StringComparer.Ordinal));
        Assert.All(errors.Values, v => Assert.Equal("Refused under Enforcing mode: reachback channel.", Assert.Single(v)));
    }

    [Fact]
    public void Enforcing_refuses_a_new_reachback_destination_even_on_a_disabled_channel_without_echoing_it()
    {
        var errors = ChannelMapper.Validate(StoredReachback(enabled: false), new ChannelConfigUpdate(
            null, new SlackUpdate(false, "https://hooks.example.test/SECRET"), new TelegramUpdate(false, "222:SECRET", "-100222")),
            EnforcementMode.Enforcing);

        Assert.Equal(["slack.webhookUrl", "telegram.botToken", "telegram.chatId"], errors.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(errors.Values.SelectMany(v => v), m => m.Contains("SECRET", StringComparison.Ordinal));
    }

    [Fact]
    public void Enforcing_refuses_configuring_a_reachback_channel_on_a_fresh_install()
    {
        var errors = ChannelMapper.Validate(new ChannelSettings(), new ChannelConfigUpdate(
            null, new SlackUpdate(true, "https://hooks.example.test/services/T/B/x"), null), EnforcementMode.Enforcing);

        Assert.Equal(["slack.enabled", "slack.webhookUrl"], errors.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Enforcing_passes_the_forms_round_trip_of_the_stored_state(bool enabled)
    {
        // The form posts every channel back with blank secrets and the stored chat id; that loosens nothing, so an
        // SMTP change made beside a reachback channel enabled back when the instance was advisory still saves.
        var errors = ChannelMapper.Validate(StoredReachback(enabled), new ChannelConfigUpdate(
            new SmtpUpdate(true, "relay.internal:25", "o@x.internal", "ops@x.internal"),
            new SlackUpdate(enabled, ""),
            new TelegramUpdate(enabled, null, " -100111 ")), EnforcementMode.Enforcing);

        Assert.Empty(errors);
    }

    [Fact]
    public void Enforcing_lets_a_reachback_channel_be_disabled_or_its_chat_id_cleared()
    {
        var errors = ChannelMapper.Validate(StoredReachback(enabled: true), new ChannelConfigUpdate(
            null, new SlackUpdate(false, null), new TelegramUpdate(false, null, "")), EnforcementMode.Enforcing);

        Assert.Empty(errors);
    }

    [Fact]
    public void Advisory_adds_no_refusal_to_the_format_checks()
    {
        var update = new ChannelConfigUpdate(
            null, new SlackUpdate(true, "https://hooks.example.test/services/T/B/new"), new TelegramUpdate(true, "222:new", "-100222"));

        Assert.Empty(ChannelMapper.Validate(StoredReachback(enabled: false), update, EnforcementMode.Advisory));
    }

    [Fact]
    public void A_refusal_replaces_a_format_error_on_the_same_field()
    {
        var errors = ChannelMapper.Validate(new ChannelSettings(), new ChannelConfigUpdate(
            null, new SlackUpdate(false, "not a url"), null), EnforcementMode.Enforcing);

        Assert.Equal("Refused under Enforcing mode: reachback channel.", Assert.Single(Assert.Single(errors, e => e.Key == "slack.webhookUrl").Value));
    }
}
