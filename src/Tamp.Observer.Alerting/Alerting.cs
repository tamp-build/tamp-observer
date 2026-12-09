using Tamp.Observer.Domain;

namespace Tamp.Observer.Alerting;

/// <summary>What is worth alerting on (ADR 0016): an Issue that is new or regressed, or an instance health
/// warning that opened or resolved (TOBS-33).</summary>
public enum AlertKind
{
    NewIssue,
    RegressedIssue,
    Health,
}

/// <summary>A channel-agnostic alert produced by the alerting core. Issue alerts fill the issue fields; a
/// <see cref="AlertKind.Health"/> alert carries <see cref="Health"/> and leaves the issue ids empty.</summary>
public sealed record AlertEvent(
    AlertKind Kind,
    Guid ProjectId,
    Guid ServiceId,
    Guid IssueId,
    string Fingerprint,
    string Title,
    string? ErrorType,
    long Count,
    long VersionSequence,
    HealthAlert? Health = null)
{
    /// <summary>A health alert (TOBS-33): instance-wide, so it has no project, service or issue.</summary>
    public static AlertEvent ForHealth(HealthAlert health) =>
        new(AlertKind.Health, Guid.Empty, Guid.Empty, Guid.Empty, $"health:{health.Component}:{health.Rule}",
            health.Message, null, 0, 0, health);
}

/// <summary>
/// A health warning on one (component, rule) of the Storage and health watcher (TOBS-33). Sent when the event
/// opens (<see cref="EndedAt"/> null) and again when it resolves. <see cref="Severity"/> is warn or crit.
/// </summary>
public sealed record HealthAlert(
    string Component, string Rule, string Severity, string Message, DateTimeOffset StartedAt, DateTimeOffset? EndedAt)
{
    public bool Resolved => EndedAt is not null;
}

/// <summary>Renders an alert to a short human line shared by all channels.</summary>
public static class AlertText
{
    public static string Format(AlertEvent a)
    {
        if (a.Health is { } h)
            return FormatHealth(h);
        var tag = a.Kind == AlertKind.NewIssue ? "NEW" : "REGRESSED";
        var what = a.ErrorType ?? a.Title;
        return $"[{tag}] {what} (count {a.Count}, version seq {a.VersionSequence})";
    }

    private static string FormatHealth(HealthAlert h)
    {
        var level = h.Severity == "crit" ? "CRITICAL" : "WARNING";
        if (h.EndedAt is { } end)
            return $"[HEALTH RESOLVED] {h.Component}: {h.Message} (cleared after {Duration(end - h.StartedAt)})";
        return $"[HEALTH {level}] {h.Component}: {h.Message} (since {h.StartedAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC)";
    }

    /// <summary>A compact duration: the two largest units.</summary>
    public static string Duration(TimeSpan d)
    {
        if (d < TimeSpan.Zero)
            d = TimeSpan.Zero;
        return d switch
        {
            { TotalDays: >= 1 } => $"{(int)d.TotalDays}d {d.Hours}h",
            { TotalHours: >= 1 } => $"{(int)d.TotalHours}h {d.Minutes}m",
            { TotalMinutes: >= 1 } => $"{(int)d.TotalMinutes}m {d.Seconds}s",
            _ => $"{(int)d.TotalSeconds}s",
        };
    }
}

/// <summary>
/// A notification sink (ADR 0016). Implementations ship for SMTP, Telegram, Slack; the operator enables
/// one or more. <see cref="IsReachback"/> marks a channel that leaves the installation's network (a cloud
/// channel), which enforcement can gate off under lockdown (ADR 0002).
/// </summary>
public interface INotificationChannel
{
    string Name { get; }
    bool IsReachback { get; }
    Task SendAsync(AlertEvent alert, CancellationToken ct = default);
}

/// <summary>
/// The alerting core's fan-out (ADR 0016): sends each alert to each enabled channel. Reachback channels
/// are skipped when the enforcement gate refuses <see cref="Loosening.ComponentReachback"/> (locked /
/// air-gapped). Per-channel failures are isolated; delivery is best-effort and never blocks ingest.
/// </summary>
public interface IAlertDispatcher
{
    Task DispatchAsync(IReadOnlyList<AlertEvent> alerts, IEnforcementGate gate, CancellationToken ct = default);
}

/// <summary>Fans out to the enabled channels, honoring the enforcement gate for reachback channels. An optional
/// routing map (alert kind to the set of channel names that should receive it, ADR 0016 / TOBS-29) filters
/// delivery; when null, every alert goes to every channel (the pre-routing behaviour).</summary>
public sealed class AlertDispatcher(
    IEnumerable<INotificationChannel> channels,
    Action<string, Exception>? onError = null,
    IReadOnlyDictionary<AlertKind, IReadOnlySet<string>>? routing = null)
    : IAlertDispatcher
{
    private readonly IReadOnlyList<INotificationChannel> _channels = [.. channels];

    public async Task DispatchAsync(IReadOnlyList<AlertEvent> alerts, IEnforcementGate gate, CancellationToken ct = default)
    {
        if (_channels.Count == 0 || alerts.Count == 0)
            return;

        foreach (var alert in alerts)
        {
            // When a routing matrix is configured, only the channels mapped to this alert kind receive it.
            IReadOnlySet<string>? routed = null;
            routing?.TryGetValue(alert.Kind, out routed);

            foreach (var channel in _channels)
            {
                if (routing is not null && (routed is null || !routed.Contains(channel.Name)))
                    continue; // not routed to this channel for this alert kind.

                if (channel.IsReachback && !gate.Allows(Loosening.ComponentReachback, advisoryOverride: true))
                    continue; // reachback refused under enforcing/locked: the path is absent.

                try
                {
                    await channel.SendAsync(alert, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Best-effort: one channel's failure never blocks the others or the pipeline.
                    onError?.Invoke(channel.Name, ex);
                }
            }
        }
    }
}
