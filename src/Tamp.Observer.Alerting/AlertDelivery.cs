using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Tamp.Observer.Alerting;

/// <summary>
/// Delivers the alerts in the outbox (TOBS-128, ADR 0016), off the path that raised them. Each claimed alert goes to
/// each enabled channel under the routing matrix and the enforcement gate, read fresh on every attempt so admin edits
/// apply at once. Every send is bounded by <see cref="AlertDeliveryOptions.ChannelTimeout"/>. A channel that accepts
/// the alert is saved as sent at once, so neither a retry nor a worker that takes over after a crash sends it again.
/// An alert with a failed channel is retried with a capped backoff; once every channel has an outcome other than
/// failed, or the attempts run out, it is recorded in the alert history, once, with each channel's outcome.
/// </summary>
/// <remarks>
/// No alert is lost and none is recorded twice. A channel is sent an alert once, with two narrow exceptions, since no
/// channel takes an idempotency key: a channel that accepted the alert just before its worker died (or lost the
/// database) without saving that, and a channel that ignored the timeout and finished its send anyway. Both are sent
/// it again on the next attempt.
/// </remarks>
public sealed class AlertDelivery(
    IAlertOutbox outbox,
    Func<CancellationToken, Task<AlertChannelSet>> channels,
    AlertDeliveryOptions options,
    ILogger log,
    Uri? publicUrl = null)
{
    /// <summary>The most alerts one <see cref="DeliverDueAsync"/> pass delivers before yielding.</summary>
    public const int MaxPerPass = 100;

    public AlertDeliveryOptions Options => options;

    /// <summary>Deliver due alerts one after another until none is due (or <see cref="MaxPerPass"/>). Returns how many
    /// were attempted.</summary>
    public async Task<int> DeliverDueAsync(CancellationToken ct = default)
    {
        var n = 0;
        while (n < MaxPerPass && await DeliverNextAsync(ct))
            n++;
        return n;
    }

    /// <summary>Claim and attempt the next due alert. False when none was due.</summary>
    public async Task<bool> DeliverNextAsync(CancellationToken ct = default)
    {
        var claim = await outbox.ClaimAsync(options.EffectiveLease, ct);
        if (claim is null)
            return false;
        await AttemptAsync(claim, ct);
        return true;
    }

    private async Task AttemptAsync(ClaimedAlert claim, CancellationToken ct)
    {
        var alert = AlertLinks.Apply(claim.Alert, publicUrl);
        var attempt = claim.Attempts + 1;

        AlertChannelSet set;
        try
        {
            set = await channels(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The channel settings could not be read (a database blip): not the alert's fault, so the attempt is not
            // counted. Try again later; if even this save fails, the claim lapses and the alert is claimed again.
            log.LogWarning(ex, "Reading the alert channel settings failed; alert {AlertId} will be retried", claim.Id);
            await outbox.RetryLaterAsync(claim, claim.Attempts, claim.Deliveries, options.Backoff(Math.Max(attempt, 1)), ct);
            return;
        }

        // Channels an earlier attempt already delivered to are never sent again.
        var sentBefore = new Dictionary<string, ChannelDelivery>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in claim.Deliveries)
        {
            if (d.Outcome == DeliveryOutcome.Sent)
                sentBefore[d.Channel] = d;
        }

        var results = new List<ChannelDelivery>(set.Channels.Count + sentBefore.Count);
        foreach (var channel in set.Channels)
        {
            if (sentBefore.Remove(channel.Name, out var sent))
            {
                results.Add(sent);
                continue;
            }
            if (AlertDispatcher.Withheld(channel, alert.Kind, set.Routing, set.Gate) is { } withheld)
            {
                results.Add(withheld);
                continue;
            }

            var outcome = await SendAsync(channel, alert, claim.Id, ct);
            results.Add(outcome);
            if (outcome.Outcome == DeliveryOutcome.Sent)
                await SaveProgressAsync(claim, [.. results, .. sentBefore.Values], ct);
        }
        // A channel sent to earlier and disabled since keeps its record.
        results.AddRange(sentBefore.Values);

        var failed = results.Any(d => d.Outcome == DeliveryOutcome.Failed);
        if (failed && attempt < options.MaxAttempts)
        {
            var delay = options.Backoff(attempt);
            log.LogInformation("Alert {AlertId} failed on a channel (attempt {Attempt} of {Max}); retrying in {Delay}",
                claim.Id, attempt, options.MaxAttempts, delay);
            if (!await outbox.RetryLaterAsync(claim, attempt, results, delay, ct))
                log.LogWarning("Alert {AlertId}: the claim lapsed before the retry was saved; another worker has it", claim.Id);
            return;
        }

        if (failed)
        {
            log.LogWarning("Alert {AlertId} still failed on a channel after {Attempts} attempt(s); recording the failure",
                claim.Id, attempt);
            results = [.. results.Select(d => d.Outcome == DeliveryOutcome.Failed ? d with { Reason = GaveUp(d.Reason, attempt) } : d)];
        }
        if (!await outbox.CompleteAsync(claim, attempt, new DispatchedAlert(alert, claim.RaisedAt, results), ct))
            log.LogWarning("Alert {AlertId}: the claim lapsed before it was recorded; another worker has it", claim.Id);
    }

    private async Task<ChannelDelivery> SendAsync(INotificationChannel channel, AlertEvent alert, Guid id, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.ChannelTimeout);
        try
        {
            // WaitAsync bounds the wait even for a channel that ignores its token.
            await channel.SendAsync(alert, timeout.Token).WaitAsync(options.ChannelTimeout, ct);
            return new ChannelDelivery(channel.Name, DeliveryOutcome.Sent);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var timedOut = ex is TimeoutException || (ex is OperationCanceledException && timeout.IsCancellationRequested);
            log.LogWarning(ex, "Alert {AlertId} delivery to {Channel} failed", id, channel.Name);
            return new ChannelDelivery(channel.Name, DeliveryOutcome.Failed,
                timedOut ? TimedOut(options.ChannelTimeout) : AlertDispatcher.Reason(ex));
        }
    }

    private async Task SaveProgressAsync(ClaimedAlert claim, IReadOnlyList<ChannelDelivery> deliveries, CancellationToken ct)
    {
        try
        {
            if (!await outbox.SaveProgressAsync(claim, deliveries, ct))
                log.LogWarning("Alert {AlertId}: the claim lapsed during delivery; another worker has it", claim.Id);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Carry on: the final save records it. Only a crash before that could send this channel again.
            log.LogWarning(ex, "Saving the delivery progress of alert {AlertId} failed", claim.Id);
        }
    }

    /// <summary>The reason recorded for a channel that did not answer within the timeout.</summary>
    public static string TimedOut(TimeSpan timeout) =>
        string.Create(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalSeconds:0.###} s.");

    /// <summary>A failure's reason once delivery gave up: the last error and how many attempts were made, within
    /// <see cref="AlertDispatcher.MaxReasonLength"/>.</summary>
    public static string GaveUp(string? reason, int attempts)
    {
        var suffix = string.Create(CultureInfo.InvariantCulture, $" (gave up after {attempts} attempt{(attempts == 1 ? "" : "s")})");
        var text = string.IsNullOrWhiteSpace(reason) ? "Failed." : reason.Trim();
        var room = AlertDispatcher.MaxReasonLength - suffix.Length;
        if (text.Length > room)
            text = text[..(room - 3)] + "...";
        return text + suffix;
    }
}

/// <summary>Runs <see cref="AlertDelivery"/> on an interval in a host (TOBS-128). Every failure is logged and retried
/// on the next pass; the worker never takes its host down.</summary>
public sealed class AlertDeliveryWorker(AlertDelivery delivery, ILogger<AlertDeliveryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = delivery.Options.PollInterval;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await delivery.DeliverDueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Alert delivery pass failed; retrying in {Interval}", interval);
            }
            try { await Task.Delay(interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
