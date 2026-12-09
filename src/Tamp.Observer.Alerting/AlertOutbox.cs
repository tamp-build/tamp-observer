using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Alerting;

/// <summary>
/// Which host delivers an outbox alert (TOBS-128). Each host's delivery worker claims only its own alerts, because
/// each resolves channels its own way: the evaluator falls back to its environment-configured channels and links
/// Issue alerts to the public URL; the API has no fallback channels (ADR 0016, health alerts).
/// </summary>
public static class AlertSources
{
    /// <summary>New and regressed Issue alerts, written by the evaluator's admit transaction.</summary>
    public const string Evaluator = "evaluator";

    /// <summary>Health alerts, written by the health watcher with the health-event log row that raised them.</summary>
    public const string Api = "api";
}

/// <summary>
/// The id of an outbox alert (TOBS-128). Deterministic where the cause has a stable identity, so writing the same
/// alert twice (an admit retried after its first write landed, a health event closed twice) keeps one alert, and
/// delivery deduplicates by it.
/// </summary>
public static class AlertIntentIds
{
    /// <summary>An Issue alert raised by admitting one raw-bucket item: the item's receipt id, the alert kind, and the
    /// Issue's project and fingerprint (the Issue's own id is new on every projection of a first sighting). Null
    /// <paramref name="receiptId"/> (a caller with no stable item identity) gets a random id.</summary>
    public static Guid ForIssue(string? receiptId, AlertKind kind, Guid projectId, string fingerprint) =>
        receiptId is null
            ? Guid.NewGuid()
            : Hash(string.Create(CultureInfo.InvariantCulture, $"issue|{receiptId}|{kind}|{projectId:N}|{fingerprint}"));

    /// <summary>A health alert: one when the logged event opens, one when it resolves.</summary>
    public static Guid ForHealth(long eventId, bool resolved) =>
        Hash(string.Create(CultureInfo.InvariantCulture, $"health|{eventId}|{(resolved ? "resolved" : "opened")}"));

    private static Guid Hash(string key)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), digest);
        return new Guid(digest[..16]);
    }
}

/// <summary>An outbox alert one delivery worker has claimed (TOBS-128): the alert, when it was raised, how many
/// delivery attempts have finished, and what each channel did with it so far. <see cref="ClaimToken"/> fences the
/// claim: a worker whose claim lapsed and was taken over cannot save over the new holder.</summary>
public sealed record ClaimedAlert(
    Guid Id, Guid ClaimToken, AlertEvent Alert, DateTimeOffset RaisedAt, int Attempts, IReadOnlyList<ChannelDelivery> Deliveries);

/// <summary>
/// The durable alert outbox (TOBS-128). An alert is written to it in the same transaction as the change that raised
/// it (the Issue write, the health-event log row), and a delivery worker sends it afterwards, off the ingest path.
/// A claim holds an alert for a lease; an alert whose claim lapses (its worker crashed or was killed) is claimed
/// again, and the channels it was already sent to are not sent again.
/// </summary>
public interface IAlertOutbox
{
    /// <summary>Claim the next due alert for <paramref name="lease"/>, or null when none is due.</summary>
    Task<ClaimedAlert?> ClaimAsync(TimeSpan lease, CancellationToken ct = default);

    /// <summary>Save the outcomes so far while still holding the claim, so a channel that accepted the alert is not
    /// sent it again if this worker dies before finishing. False when the claim was lost.</summary>
    Task<bool> SaveProgressAsync(ClaimedAlert claim, IReadOnlyList<ChannelDelivery> deliveries, CancellationToken ct = default);

    /// <summary>Release the claim with the outcomes so far and try again after <paramref name="delay"/>.</summary>
    Task<bool> RetryLaterAsync(
        ClaimedAlert claim, int attempts, IReadOnlyList<ChannelDelivery> deliveries, TimeSpan delay, CancellationToken ct = default);

    /// <summary>Finish the alert and append it to the alert history, atomically: false (and nothing recorded) when
    /// the claim was lost, so an alert is recorded once however many workers touched it.</summary>
    Task<bool> CompleteAsync(ClaimedAlert claim, int attempts, DispatchedAlert record, CancellationToken ct = default);
}

/// <summary>The channels an alert is delivered through, as configured at the moment of the attempt: the enabled
/// channels, the routing matrix (null sends every kind everywhere) and the enforcement gate for reachback.</summary>
public sealed record AlertChannelSet(
    IReadOnlyList<INotificationChannel> Channels,
    IReadOnlyDictionary<AlertKind, IReadOnlySet<string>>? Routing,
    IEnforcementGate Gate);

/// <summary>
/// How the delivery worker sends (TOBS-128). Every channel send is bounded by <see cref="ChannelTimeout"/>, so one
/// unresponsive channel costs that long per attempt and never more. An alert with a failed channel is retried after
/// an exponential backoff from <see cref="RetryBase"/>, capped at <see cref="RetryMax"/>, until
/// <see cref="MaxAttempts"/> attempts have been made; then it is recorded in the alert history with the failure.
/// </summary>
public sealed record AlertDeliveryOptions
{
    public const string ChannelTimeoutKey = "OBSERVER_ALERT_CHANNEL_TIMEOUT_SEC";
    public const string MaxAttemptsKey = "OBSERVER_ALERT_MAX_ATTEMPTS";
    public const string RetryBaseKey = "OBSERVER_ALERT_RETRY_BASE_SEC";
    public const string RetryMaxKey = "OBSERVER_ALERT_RETRY_MAX_SEC";

    public static readonly TimeSpan DefaultChannelTimeout = TimeSpan.FromSeconds(10);
    public const int DefaultMaxAttempts = 5;
    public static readonly TimeSpan DefaultRetryBase = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan DefaultRetryMax = TimeSpan.FromMinutes(5);

    /// <summary>The most channels one alert can go to (the channel types this build ships).</summary>
    private const int MaxChannels = 3;

    /// <summary>How long one channel may take to accept one alert.</summary>
    public TimeSpan ChannelTimeout { get; init; } = DefaultChannelTimeout;

    /// <summary>Delivery attempts per alert, the first included.</summary>
    public int MaxAttempts { get; init; } = DefaultMaxAttempts;

    /// <summary>The wait before the first retry; each later retry waits twice the one before.</summary>
    public TimeSpan RetryBase { get; init; } = DefaultRetryBase;

    /// <summary>The longest wait between attempts.</summary>
    public TimeSpan RetryMax { get; init; } = DefaultRetryMax;

    /// <summary>How often an idle worker looks for due alerts.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long a claim holds an alert: long enough for every channel to time out, with room to save. An
    /// alert whose worker died is delivered again once this has passed.</summary>
    public TimeSpan Lease { get; init; } = TimeSpan.Zero;

    /// <summary>The effective lease: <see cref="Lease"/> when set, else every channel timing out plus 30 s.</summary>
    public TimeSpan EffectiveLease => Lease > TimeSpan.Zero ? Lease : ChannelTimeout * (MaxChannels + 1) + TimeSpan.FromSeconds(30);

    /// <summary>The wait after the <paramref name="attempt"/>-th failed attempt (1-based): the base, doubled per
    /// attempt, capped at <see cref="RetryMax"/>.</summary>
    public TimeSpan Backoff(int attempt)
    {
        var doublings = Math.Clamp(attempt - 1, 0, 30);
        var ticks = RetryBase.Ticks * Math.Pow(2, doublings);
        return ticks >= RetryMax.Ticks ? RetryMax : TimeSpan.FromTicks((long)ticks);
    }

    /// <summary>Read the options through <paramref name="read"/> (environment variables or configuration). A
    /// missing or invalid value falls back to its default rather than failing startup.</summary>
    public static AlertDeliveryOptions From(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var retryBase = Seconds(read(RetryBaseKey), DefaultRetryBase, max: 3_600);
        var retryMax = Seconds(read(RetryMaxKey), DefaultRetryMax, max: 86_400);
        return new AlertDeliveryOptions
        {
            ChannelTimeout = Seconds(read(ChannelTimeoutKey), DefaultChannelTimeout, max: 300),
            MaxAttempts = int.TryParse(read(MaxAttemptsKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 100
                ? n
                : DefaultMaxAttempts,
            RetryBase = retryBase,
            RetryMax = retryMax < retryBase ? retryBase : retryMax,
        };
    }

    private static TimeSpan Seconds(string? raw, TimeSpan fallback, double max) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 && v <= max
            ? TimeSpan.FromSeconds(v)
            : fallback;
}
