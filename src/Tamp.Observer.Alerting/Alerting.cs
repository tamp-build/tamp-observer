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
/// <see cref="AlertKind.Health"/> alert carries <see cref="Health"/> and leaves the issue ids empty.
/// <see cref="ShortId"/> is the Issue's per-project number (TOBS-65), null until it has one; <see cref="Link"/> is the
/// absolute link to the Issue's page, set by <see cref="AlertLinks.Apply"/> when the installation knows its public
/// URL (TOBS-98).</summary>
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
    HealthAlert? Health = null,
    long? ShortId = null,
    string? Link = null)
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
    /// <summary>The whole message: the <see cref="Headline"/>, then the Issue's link when the alert carries one
    /// (TOBS-98). Chat channels turn a bare URL into a link, so it is appended as plain text.</summary>
    public static string Format(AlertEvent a)
    {
        var line = Headline(a);
        return a.Health is null && !string.IsNullOrEmpty(a.Link) ? $"{line} {a.Link}" : line;
    }

    /// <summary>The one-line summary, without the link (an email subject). A numbered Issue is named by its short
    /// id first (TOBS-98, <c>[NEW] ISS-1042 TimeoutException ...</c>), the token the Issues search and URLs accept;
    /// an Issue with no number yet reads as it always has.</summary>
    public static string Headline(AlertEvent a)
    {
        if (a.Health is { } h)
            return FormatHealth(h);
        var tag = a.Kind == AlertKind.NewIssue ? "NEW" : "REGRESSED";
        var what = a.ErrorType ?? a.Title;
        var key = a.ShortId is > 0 and var n ? IssueShortId.Format(n) + " " : "";
        return $"[{tag}] {key}{what} (count {a.Count}, version seq {a.VersionSequence})";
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
/// The short link an Issue alert carries (TOBS-98): <c>{publicUrl}/p/{projectId}/issues/ISS-1042</c>, the same page
/// the SPA opens from a pasted short id. Only an Issue with a number gets one, and only when the installation is told
/// its public URL (<c>OBSERVER_PUBLIC_URL</c>), since the evaluator has no other way to know the address people open
/// the UI at. Without either, the alert is sent exactly as before.
/// </summary>
public static class AlertLinks
{
    /// <summary>Parse a configured public URL: an absolute http(s) URL, else null (no links).</summary>
    public static Uri? ParsePublicUrl(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri
            : null;

    /// <summary>The absolute link to a numbered Issue's page under <paramref name="publicUrl"/> (which may carry a
    /// path prefix).</summary>
    public static string IssueUrl(Uri publicUrl, Guid projectId, long shortId)
    {
        ArgumentNullException.ThrowIfNull(publicUrl);
        var root = publicUrl.GetLeftPart(UriPartial.Path).TrimEnd('/');
        return $"{root}/p/{projectId}/issues/{IssueShortId.Format(shortId)}";
    }

    /// <summary>The alert with its Issue link set, when it is an Issue alert with a number and a public URL is
    /// known; otherwise the alert unchanged.</summary>
    public static AlertEvent Apply(AlertEvent alert, Uri? publicUrl)
    {
        ArgumentNullException.ThrowIfNull(alert);
        if (publicUrl is null || alert.Health is not null || alert.ShortId is not > 0 || alert.ProjectId == Guid.Empty)
            return alert;
        return alert with { Link = IssueUrl(publicUrl, alert.ProjectId, alert.ShortId.Value) };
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
