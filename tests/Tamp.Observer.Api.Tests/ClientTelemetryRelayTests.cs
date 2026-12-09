using Tamp.Observer.Api;
using Tamp.Observer.Connector.AspNetCore;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The browser-telemetry relay against a fake collector (ADR 0018), and the OTLP ingest token it carries
/// (ADR 0020, TOBS-92): with a token configured the collector would refuse anything without
/// <c>Authorization: Bearer &lt;token&gt;</c>; without one, the relay must send no header at all.
/// </summary>
public sealed class ClientTelemetryRelayTests
{
    private const string Logs = """{"resourceLogs":[]}""";

    [Fact]
    public async Task With_a_token_the_relay_sends_it_as_a_bearer_header()
    {
        await using var collector = await StubHttpEndpoint.StartAsync(200);
        var relay = new ClientTelemetryRelay(collector.BaseUrl + "/", CollectorIngestToken.From("relay-token"));
        using var http = new HttpClient();

        var ok = await relay.SendLogsAsync(http, Logs, CancellationToken.None);

        Assert.True(ok);
        var request = Assert.Single(collector.Received);
        Assert.Equal("/v1/logs", request.Path);
        Assert.Equal("Bearer relay-token", request.Authorization);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Without_a_token_the_relay_sends_no_authorization_header(string? token)
    {
        await using var collector = await StubHttpEndpoint.StartAsync(200);
        var relay = new ClientTelemetryRelay(collector.BaseUrl, CollectorIngestToken.From(token));
        using var http = new HttpClient();

        await relay.SendLogsAsync(http, Logs, CancellationToken.None);

        var request = Assert.Single(collector.Received);
        Assert.Equal("/v1/logs", request.Path);
        Assert.Null(request.Authorization);
    }

    [Fact]
    public async Task A_refused_relay_reports_failure()
    {
        // What a collector with auth on answers a sender with the wrong token.
        await using var collector = await StubHttpEndpoint.StartAsync(401);
        var relay = new ClientTelemetryRelay(collector.BaseUrl, CollectorIngestToken.From("stale-token"));
        using var http = new HttpClient();

        Assert.False(await relay.SendLogsAsync(http, Logs, CancellationToken.None));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Without_an_endpoint_the_relay_is_off(string? endpoint)
    {
        var relay = new ClientTelemetryRelay(endpoint, CollectorIngestToken.From("relay-token"));

        Assert.False(relay.Enabled);
    }

    [Fact]
    public void The_token_is_trimmed_and_never_rendered()
    {
        var token = CollectorIngestToken.From("  secret-value \n");
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://collector.test/v1/logs");

        token.ApplyTo(request);

        Assert.True(token.IsSet);
        Assert.Equal("Bearer secret-value", request.Headers.Authorization!.ToString());
        Assert.Equal("[redacted]", token.ToString());
        Assert.DoesNotContain("secret-value", $"{token}");
        Assert.Equal("(none)", CollectorIngestToken.None.ToString());
    }

    [Fact]
    public void The_token_sets_the_self_telemetry_authorization_only_when_configured()
    {
        var withToken = new TampObserverConnectorOptions();
        var without = new TampObserverConnectorOptions();

        CollectorIngestToken.From("self-token").ApplyTo(withToken);
        CollectorIngestToken.None.ApplyTo(without);

        Assert.NotNull(withToken.Authorization);
        Assert.Equal("[redacted]", withToken.Authorization!.ToString());
        Assert.Null(without.Authorization);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_relay_endpoint_falls_back_to_the_self_telemetry_collector(string? relayEndpoint)
    {
        // Compose passes a declared but unset OBSERVER_SELF_OTLP_HTTP as an empty string (TOBS-183).
        var endpoint = ClientTelemetryRelay.ResolveEndpoint(relayEndpoint, "http://collector.test:4317");

        Assert.Equal("http://collector.test:4318", endpoint);
        Assert.True(new ClientTelemetryRelay(endpoint, CollectorIngestToken.None).Enabled);
    }

    [Fact]
    public void An_explicit_relay_endpoint_wins_over_the_default()
    {
        Assert.Equal("http://relay.test:9000",
            ClientTelemetryRelay.ResolveEndpoint(" http://relay.test:9000 ", "http://collector.test:4317"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData(" ", "  ")]
    public void With_neither_endpoint_set_the_relay_is_off(string? relayEndpoint, string? selfOtlp)
    {
        var endpoint = ClientTelemetryRelay.ResolveEndpoint(relayEndpoint, selfOtlp);

        Assert.Null(endpoint);
        Assert.False(new ClientTelemetryRelay(endpoint, CollectorIngestToken.None).Enabled);
    }
}
