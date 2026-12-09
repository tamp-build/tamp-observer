using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Alerting.Tests;

/// <summary>
/// The per-channel outcomes the dispatcher reports and records (TOBS-99): sent, failed with the reason, skipped by
/// the enforcement gate, or not routed; an alert with no channel enabled is still recorded; and a recorder that
/// fails is reported, never raised, so it cannot fail the caller. Fast lane.
/// </summary>
public sealed class AlertOutcomeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    private static readonly IEnforcementGate Advisory = new EnforcementGate(EnforcementMode.Advisory);

    private static AlertEvent Sample(AlertKind kind = AlertKind.NewIssue) =>
        new(kind, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fp", "NullRef", "NullReferenceException", 3, 2);

    private sealed class Channel(string name, bool reachback = false, Exception? fails = null) : INotificationChannel
    {
        public string Name => name;
        public bool IsReachback => reachback;
        public int Sent { get; private set; }

        public Task SendAsync(AlertEvent alert, CancellationToken ct = default)
        {
            if (fails is not null)
                throw fails;
            Sent++;
            return Task.CompletedTask;
        }
    }

    private sealed class Recorder(Exception? fails = null) : IAlertRecorder
    {
        public List<DispatchedAlert> Recorded { get; } = [];

        public Task RecordAsync(IReadOnlyList<DispatchedAlert> alerts, CancellationToken ct = default)
        {
            if (fails is not null)
                throw fails;
            Recorded.AddRange(alerts);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task Each_enabled_channel_gets_an_outcome_in_channel_order()
    {
        var smtp = new Channel("smtp");
        var slack = new Channel("slack", reachback: true);
        var telegram = new Channel("telegram", reachback: true);
        var webhook = new Channel("webhook", fails: new HttpRequestException("Response status code does not indicate success: 500."));
        var routing = new Dictionary<AlertKind, IReadOnlySet<string>>
        {
            [AlertKind.NewIssue] = new HashSet<string> { "smtp", "slack", "webhook" },
        };
        var recorder = new Recorder();
        var dispatcher = new AlertDispatcher([smtp, slack, telegram, webhook], routing: routing, recorder: recorder, time: new FixedTime(T0));

        var alert = Sample();
        var result = await dispatcher.SendAsync([alert], new EnforcementGate(EnforcementMode.Enforcing));

        var fired = Assert.Single(result);
        Assert.Same(alert, fired.Alert);
        Assert.Equal(T0, fired.FiredAt);
        Assert.Equal(
            [
                new ChannelDelivery("smtp", DeliveryOutcome.Sent),
                new ChannelDelivery("slack", DeliveryOutcome.Skipped, "Reachback channel refused under Enforcing mode."),
                new ChannelDelivery("telegram", DeliveryOutcome.NotRouted, AlertDispatcher.NotRoutedReason),
                new ChannelDelivery("webhook", DeliveryOutcome.Failed, "Response status code does not indicate success: 500."),
            ],
            fired.Deliveries);
        Assert.Equal((1, 0, 0), (smtp.Sent, slack.Sent, telegram.Sent)); // delivery itself is unchanged
        Assert.Equal(result, recorder.Recorded);
    }

    [Fact]
    public async Task A_channel_timeout_is_a_failure_that_does_not_stop_the_others()
    {
        // HttpClient reports its own timeout as a cancellation the caller did not ask for.
        var slow = new Channel("slack", fails: new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 15 seconds elapsing."));
        var smtp = new Channel("smtp");
        var errors = new List<string>();
        var dispatcher = new AlertDispatcher([slow, smtp], (name, _) => errors.Add(name));

        var fired = Assert.Single(await dispatcher.SendAsync([Sample()], Advisory));

        Assert.Equal([DeliveryOutcome.Failed, DeliveryOutcome.Sent], fired.Deliveries.Select(d => d.Outcome));
        Assert.Contains("HttpClient.Timeout", fired.Deliveries[0].Reason);
        Assert.Equal(1, smtp.Sent);
        Assert.Equal(["slack"], errors);
    }

    [Fact]
    public async Task The_callers_own_cancellation_still_ends_the_fan_out()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var dispatcher = new AlertDispatcher([new Channel("smtp", fails: new OperationCanceledException(cts.Token))]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dispatcher.SendAsync([Sample()], Advisory, cts.Token));
    }

    [Fact]
    public async Task An_alert_with_no_channel_enabled_is_still_recorded()
    {
        var recorder = new Recorder();
        var dispatcher = new AlertDispatcher([], recorder: recorder);

        await dispatcher.DispatchAsync([Sample(), Sample(AlertKind.RegressedIssue)], Advisory);

        Assert.Equal(2, recorder.Recorded.Count);
        Assert.All(recorder.Recorded, r => Assert.Empty(r.Deliveries));
    }

    [Fact]
    public async Task A_recorder_failure_is_reported_not_raised()
    {
        var smtp = new Channel("smtp");
        var reported = new List<Exception>();
        var dispatcher = new AlertDispatcher([smtp], recorder: new Recorder(new InvalidOperationException("db down")),
            onRecordError: reported.Add);

        await dispatcher.DispatchAsync([Sample()], Advisory); // does not throw

        Assert.Equal(1, smtp.Sent);
        Assert.Equal("db down", Assert.Single(reported).Message);
    }

    [Fact]
    public async Task Nothing_is_recorded_for_no_alerts()
    {
        var recorder = new Recorder();
        Assert.Empty(await new AlertDispatcher([new Channel("smtp")], recorder: recorder).SendAsync([], Advisory));
        Assert.Empty(recorder.Recorded);
    }

    [Fact]
    public void A_long_failure_reason_is_capped()
    {
        var reason = AlertDispatcher.Reason(new InvalidOperationException(new string('x', 2000)));
        Assert.Equal(AlertDispatcher.MaxReasonLength, reason.Length);
        Assert.EndsWith("...", reason);
        Assert.Equal("InvalidOperationException", AlertDispatcher.Reason(new InvalidOperationException(" ")));
    }

    [Fact]
    public async Task The_channel_factory_hands_the_recorder_to_the_live_dispatcher()
    {
        var recorder = new Recorder();
        var reported = new List<Exception>();
        using var http = new HttpClient();
        var fallback = new Channel("smtp");

        await ChannelFactory.Dispatcher(null, http, [fallback], recorder: recorder).DispatchAsync([Sample()], Advisory);
        await ChannelFactory.Dispatcher(null, http, [fallback], recorder: new Recorder(new InvalidOperationException("x")),
            onRecordError: reported.Add).DispatchAsync([Sample()], Advisory);

        Assert.Equal(new ChannelDelivery("smtp", DeliveryOutcome.Sent), Assert.Single(Assert.Single(recorder.Recorded).Deliveries));
        Assert.Single(reported);
        Assert.Equal(2, fallback.Sent);
    }
}
