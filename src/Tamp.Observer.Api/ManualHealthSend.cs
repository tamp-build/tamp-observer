using System.Diagnostics;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

/// <summary>
/// The health-event log's "send to a channel" action: one logged event to the one channel an admin picked, with the
/// same rules as the channel send-test (a reachback channel is refused outside advisory mode, an unconfigured one says
/// so) and no routing matrix, since the admin chose the channel. Every attempt is recorded in the alert history as a
/// manual alert linked to its event (TOBS-102), so the event log shows it beside the watcher's own alerts: sent,
/// failed with its reason, or skipped with the refusal or the missing configuration as the reason.
/// </summary>
public static class ManualHealthSend
{
    /// <summary>The reason given for a reachback channel refused under <paramref name="mode"/>.</summary>
    public static string RefusedReason(EnforcementMode mode) => $"Refused under {mode} mode: reachback channel.";

    /// <summary>The reason given for a channel with no configuration to send with.</summary>
    public const string NotConfiguredReason = "Channel is not configured.";

    /// <summary>
    /// Send <paramref name="alert"/> to the channel of <paramref name="type"/> and say what happened, with how long the
    /// send took. A refused or unconfigured channel is skipped without building it; <paramref name="build"/> runs only
    /// when there is something to send to. A channel that throws or times out is failed with
    /// <see cref="AlertDispatcher.Reason"/>; only the caller's own cancellation is raised.
    /// </summary>
    public static async Task<(ChannelDelivery Delivery, long Ms)> DeliverAsync(
        string type, EnforcementMode mode, ChannelSettings settings, AlertEvent alert,
        Func<INotificationChannel> build, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(build);
        if (ChannelFactory.IsReachback(type) && !ChannelMapper.ReachbackAllowed(mode))
            return (new ChannelDelivery(type, DeliveryOutcome.Skipped, RefusedReason(mode)), 0);
        if (!ChannelFactory.Configured(type, settings))
            return (new ChannelDelivery(type, DeliveryOutcome.Skipped, NotConfiguredReason), 0);

        var channel = build();
        var sw = Stopwatch.StartNew();
        try
        {
            await channel.SendAsync(alert, ct);
            return (new ChannelDelivery(type, DeliveryOutcome.Sent), sw.ElapsedMilliseconds);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // A channel's own timeout is a failure to report, not the request being cancelled.
            return (new ChannelDelivery(type, DeliveryOutcome.Failed, AlertDispatcher.Reason(ex)), sw.ElapsedMilliseconds);
        }
    }

    /// <summary>The result the caller sees, shaped as a channel test result so the UI shows it inline: ok only when
    /// sent, with the reason as the error otherwise.</summary>
    public static ChannelTestView View(ChannelDelivery delivery, DateTime atUtc, long ms) =>
        new(atUtc, delivery.Outcome == DeliveryOutcome.Sent, ms, delivery.Outcome == DeliveryOutcome.Sent ? null : delivery.Reason);

    /// <summary>The alert history row for one manual send: the event's alert with the one channel's outcome, marked
    /// manual, fired at <paramref name="firedAt"/> and sent by <paramref name="sentBy"/> (the caller's email, when it
    /// has one).</summary>
    public static DispatchedAlert Record(AlertEvent alert, DateTimeOffset firedAt, ChannelDelivery delivery, string? sentBy) =>
        new(alert, firedAt, [delivery], Manual: true, SentBy: string.IsNullOrWhiteSpace(sentBy) ? null : sentBy.Trim());
}
