using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The health-event log's manual send against a real Postgres (TOBS-102): every outcome of sending an event to one
/// channel (sent, failed with its reason, refused under the mode, not configured) is recorded in the alert history as
/// a manual alert linked to the event and comes back on the event log beside it with the sender's email; an unknown
/// event and a non-admin caller record nothing. Channel settings are a shared singleton, so each test resets them.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class ManualHealthSendEndpointTests(PostgresApiFixture fx)
{
    /// <summary>A closed warning of a component of its own: the log is instance-wide and the host's watcher writes
    /// to it too.</summary>
    private async Task<long> EventAsync()
    {
        var component = "it-" + Guid.NewGuid().ToString("N")[..8];
        var started = DateTimeOffset.UtcNow.AddMinutes(-10);
        await HealthEventSchema.EnsureAsync(fx.ConnectionString);
        var (opened, _) = await HealthEventLog.OpenAsync(fx.ConnectionString, component, "status", "crit", "down", started);
        await HealthEventLog.CloseAsync(fx.ConnectionString, opened.Id, started.AddMinutes(5));
        return opened.Id;
    }

    /// <summary>Send as the admin, check the result against <paramref name="ok"/> and <paramref name="error"/> (null to
    /// skip the text), and return the manual alert the event log now lists for the event, with its result.</summary>
    private async Task<(HealthEventAlertView Alert, ChannelTestView Result)> SendAndReadBackAsync(
        long eventId, string type, bool ok, string? error)
    {
        using var admin = fx.As(PostgresApiFixture.AdminEmail);
        var before = DateTimeOffset.UtcNow;

        var response = await admin.PostAsync($"/api/health/events/{eventId}/send/{type}", null);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ChannelTestView>();
        var view = await admin.GetFromJsonAsync<HealthEventsView>("/api/health/events");

        Assert.Equal(ok, result!.Ok);
        if (error is not null)
            Assert.Equal(error, result.Error);
        var alert = Assert.Single(Assert.Single(view!.Events, e => e.Id == eventId).Alerts, a => a.Manual);
        Assert.Equal(PostgresApiFixture.AdminEmail, alert.SentBy);
        Assert.True(alert.AtUtc >= before.AddSeconds(-1), "a manual send fires when it is sent");
        Assert.True(alert.Resolved); // the event it sent was already closed
        Assert.Equal("crit", alert.Severity);
        return (alert, result);
    }

    private async Task<long> ManualRowsAsync()
    {
        await AlertHistorySchema.EnsureAsync(fx.ConnectionString);
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM observer.observer_alert WHERE manual", conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Theory]
    [InlineData(200)]
    [InlineData(500)]
    public async Task A_send_is_recorded_with_its_outcome(int status)
    {
        await using var hook = await StubHttpEndpoint.StartAsync(status);
        await fx.StoreAsync(new ChannelSettings { Slack = { Enabled = true, WebhookUrl = hook.Url } });
        var eventId = await EventAsync();
        var sent = status == 200;

        var (alert, result) = await SendAndReadBackAsync(eventId, "slack", sent, error: null);

        var delivery = Assert.Single(alert.Deliveries);
        Assert.Equal(("slack", sent ? "sent" : "failed"), (delivery.Channel, delivery.Outcome));
        Assert.Equal(result.Error, delivery.Reason); // the reason recorded is the one the admin was shown
        if (sent)
            Assert.Null(delivery.Reason);
        else
            Assert.Contains("500", delivery.Reason);
        Assert.Equal(1, hook.Requests);
    }

    [Fact]
    public async Task A_reachback_channel_refused_under_the_mode_is_recorded_as_skipped()
    {
        await using var hook = await StubHttpEndpoint.StartAsync(200);
        await fx.StoreAsync(new ChannelSettings { Slack = { Enabled = true, WebhookUrl = hook.Url } });
        var eventId = await EventAsync();
        const string Reason = "Refused under Enforcing mode: reachback channel.";
        try
        {
            await fx.StoreAsync(new InstanceSettings { EnforcementMode = EnforcementMode.Enforcing });

            var (alert, _) = await SendAndReadBackAsync(eventId, "slack", ok: false, Reason);

            Assert.Equal(new AlertDeliveryView("slack", "skipped", Reason), Assert.Single(alert.Deliveries));
            Assert.Equal(0, hook.Requests);
        }
        finally
        {
            await fx.StoreAsync(new InstanceSettings());
        }
    }

    [Fact]
    public async Task An_unconfigured_channel_is_recorded_as_skipped()
    {
        await fx.StoreAsync(new ChannelSettings());
        var eventId = await EventAsync();

        var (alert, _) = await SendAndReadBackAsync(eventId, "telegram", ok: false, "Channel is not configured.");

        Assert.Equal(new AlertDeliveryView("telegram", "skipped", "Channel is not configured."), Assert.Single(alert.Deliveries));
    }

    [Fact]
    public async Task An_unknown_event_or_a_non_admin_records_nothing()
    {
        await fx.StoreAsync(new ChannelSettings());
        var eventId = await EventAsync();
        var rows = await ManualRowsAsync();
        using var admin = fx.As(PostgresApiFixture.AdminEmail);
        using var editor = fx.As(PostgresApiFixture.EditorEmail);

        var unknown = await admin.PostAsync($"/api/health/events/{long.MaxValue}/send/telegram", null);
        var refused = await editor.PostAsync($"/api/health/events/{eventId}/send/telegram", null);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(rows, await ManualRowsAsync());
        var view = await admin.GetFromJsonAsync<HealthEventsView>("/api/health/events");
        Assert.DoesNotContain(Assert.Single(view!.Events, e => e.Id == eventId).Alerts, a => a.Manual);
    }
}
