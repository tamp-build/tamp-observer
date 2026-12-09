using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Alerting.Tests;

/// <summary>The health alert kind (TOBS-33, ADR 0016): its text on every channel and its place in the routing
/// matrix next to the issue kinds. Fast lane.</summary>
public sealed class HealthAlertTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 14, 2, 0, TimeSpan.Zero);

    private sealed class CollectingChannel(string name) : INotificationChannel
    {
        public string Name => name;
        public bool IsReachback => false;
        public List<AlertEvent> Received { get; } = [];
        public Task SendAsync(AlertEvent alert, CancellationToken ct = default)
        {
            Received.Add(alert);
            return Task.CompletedTask;
        }
    }

    private static AlertEvent Health(string severity = "warn", DateTimeOffset? end = null) => AlertEvent.ForHealth(
        new HealthAlert("Raw bucket", "raw-bucket-lag", severity, "Raw-bucket wait reached 42 s, over the 30 s lag threshold.", Start, end));

    [Fact]
    public void For_health_is_instance_wide()
    {
        var a = Health();
        Assert.Equal(AlertKind.Health, a.Kind);
        Assert.Equal(Guid.Empty, a.ProjectId);
        Assert.Equal(Guid.Empty, a.IssueId);
        Assert.Equal("health:Raw bucket:raw-bucket-lag", a.Fingerprint);
        Assert.False(a.Health!.Resolved);
        Assert.True(Health(end: Start.AddMinutes(1)).Health!.Resolved);
    }

    [Fact]
    public void Text_says_warning_critical_or_resolved()
    {
        Assert.Equal(
            "[HEALTH WARNING] Raw bucket: Raw-bucket wait reached 42 s, over the 30 s lag threshold. (since 2026-12-09 14:02 UTC)",
            AlertText.Format(Health()));
        Assert.StartsWith("[HEALTH CRITICAL] Raw bucket:", AlertText.Format(Health("crit")));
        Assert.Equal(
            "[HEALTH RESOLVED] Raw bucket: Raw-bucket wait reached 42 s, over the 30 s lag threshold. (cleared after 4m 30s)",
            AlertText.Format(Health(end: Start.AddSeconds(270))));
    }

    [Fact]
    public void Issue_alert_text_is_unchanged()
    {
        var issue = new AlertEvent(AlertKind.RegressedIssue, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fp", "t", "Boom", 3, 2);
        Assert.Equal("[REGRESSED] Boom (count 3, version seq 2)", AlertText.Format(issue));
    }

    [Theory]
    [InlineData(-5, "0s")]
    [InlineData(42, "42s")]
    [InlineData(270, "4m 30s")]
    [InlineData(3 * 3600 + 120, "3h 2m")]
    [InlineData(2 * 86400 + 5 * 3600, "2d 5h")]
    public void Duration_shows_the_two_largest_units(int seconds, string expected) =>
        Assert.Equal(expected, AlertText.Duration(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public async Task Dispatcher_routes_health_by_its_own_matrix_row()
    {
        var settings = new ChannelSettings();
        settings.Smtp.Enabled = true;
        settings.Smtp.Host = "relay.internal";
        settings.Smtp.From = "observer@internal";
        settings.Smtp.To = "ops@internal";
        // No matrix yet: every kind reaches every enabled channel.
        var fallback = new CollectingChannel("fallback");
        using var http = new HttpClient();
        var d = ChannelFactory.Dispatcher(settings, http, [fallback]);
        Assert.NotNull(d);

        // A matrix that routes issues but not health drops the health alert.
        settings.Routing["NewIssue"] = ["smtp"];
        Assert.Single(ChannelFactory.Routing(settings));
        settings.Routing["Health"] = ["smtp"];
        var map = ChannelFactory.Routing(settings);
        Assert.Contains("smtp", map[AlertKind.Health]);

        // A key is a kind's name, in any case; a number names no kind and is dropped (TOBS-130).
        var numeric = new ChannelSettings();
        numeric.Routing["0"] = ["slack"];
        numeric.Routing["2"] = ["slack"];
        numeric.Routing["regressedissue"] = ["smtp"];
        var numericMap = ChannelFactory.Routing(numeric);
        Assert.Equal([AlertKind.RegressedIssue], numericMap.Keys);

        // With nothing enabled the fallback channels get everything, health included.
        var none = ChannelFactory.Dispatcher(new ChannelSettings(), http, [fallback]);
        await none.DispatchAsync([Health()], new EnforcementGate(EnforcementMode.Advisory));
        Assert.Single(fallback.Received);
        await ChannelFactory.Dispatcher(null, http, [fallback]).DispatchAsync([Health()], new EnforcementGate(EnforcementMode.Advisory));
        Assert.Equal(2, fallback.Received.Count);
    }

    [Fact]
    public async Task Routing_matrix_without_a_health_row_drops_health_alerts()
    {
        var smtp = new CollectingChannel("smtp");
        var routing = new Dictionary<AlertKind, IReadOnlySet<string>> { [AlertKind.NewIssue] = new HashSet<string> { "smtp" } };
        await new AlertDispatcher([smtp], routing: routing).DispatchAsync([Health()], new EnforcementGate(EnforcementMode.Advisory));
        Assert.Empty(smtp.Received);

        routing[AlertKind.Health] = new HashSet<string> { "smtp" };
        await new AlertDispatcher([smtp], routing: routing).DispatchAsync([Health(), Health(end: Start.AddMinutes(2))], new EnforcementGate(EnforcementMode.Advisory));
        Assert.Equal(2, smtp.Received.Count);
    }
}
