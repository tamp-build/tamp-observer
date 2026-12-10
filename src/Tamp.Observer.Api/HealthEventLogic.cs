using System.Globalization;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api;

// The pure half of the persisted health-event log (TOBS-33, design 7.8): which conditions hold right now (derived
// from the same HealthView the Storage and health page shows, through HealthLogic, so thresholds are never
// duplicated), the restart tracking, and the flap control that turns a stream of observations into one event per
// (component, rule) with a start and an end. The I/O (Postgres, the advisory lock, channel delivery) lives in
// HealthWatcher.

/// <summary>A (component, rule) pair: the identity of a health event.</summary>
public readonly record struct HealthKey(string Component, string Rule);

/// <summary>A condition that holds at one observation. <see cref="Severity"/> is warn or crit.</summary>
public sealed record HealthCondition(string Component, string Rule, string Severity, string Message)
{
    public HealthKey Key => new(Component, Rule);
}

/// <summary>The rule keys, as stored in the log.</summary>
public static class HealthRuleKeys
{
    public const string Status = "status";
    public const string Freshness = "freshness";
    public const string RawBucketLag = "raw-bucket-lag";
    public const string RawBucketFault = "raw-bucket-fault";
    public const string Restarts = "restarts";
    public const string RetentionFailed = "retention-failed";
    public const string RetentionMissed = "retention-missed";
    public const string EvaluatorTiers = "evaluator-tiers";
    public const string Purge = RetentionRunner.PurgeRule;

    /// <summary>A human label for a rule key; unknown keys read as themselves.</summary>
    public static string Label(string rule) => rule switch
    {
        Status => "Component status",
        Freshness => "Freshness p95 over target",
        RawBucketLag => "Raw-bucket lag over threshold",
        RawBucketFault => "Raw bucket cannot read or remove events",
        Restarts => "Restarts",
        RetentionFailed => "Retention pass failed",
        RetentionMissed => "Retention pass missed",
        EvaluatorTiers => "Evaluator tiers need attention",
        Purge => "Retention purge",
        _ => rule,
    };
}

/// <summary>
/// The health watcher's configuration (TOBS-33). Every value comes from the environment with a design default
/// for anything missing or invalid, like <see cref="HealthLogic.Thresholds"/>: the watcher is a report, so a
/// typo never fails startup.
/// </summary>
public sealed record HealthWatchSettings(
    bool Enabled, TimeSpan Interval, TimeSpan OpenAfter, TimeSpan CloseAfter, HealthThresholds Thresholds)
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultOpenAfter = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DefaultCloseAfter = TimeSpan.FromSeconds(60);

    /// <summary>The shortest tick accepted; anything below reads as the default.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(10);

    /// <summary>Parse the raw environment values. Enabled unless set to 0/false/off.</summary>
    public static HealthWatchSettings From(
        string? enabled, string? intervalSec, string? openAfterSec, string? closeAfterSec, HealthThresholds thresholds)
    {
        var on = enabled?.Trim().ToLowerInvariant() is not ("0" or "false" or "off" or "no");
        var interval = Seconds(intervalSec, DefaultInterval);
        if (interval < MinInterval)
            interval = DefaultInterval;
        return new HealthWatchSettings(
            on, interval, Seconds(openAfterSec, DefaultOpenAfter, allowZero: true),
            Seconds(closeAfterSec, DefaultCloseAfter, allowZero: true), thresholds);
    }

    /// <summary>The setting that turns the watcher off (0/false/off/no).</summary>
    public const string EnabledKey = "OBSERVER_HEALTH_WATCH_ENABLED";

    /// <summary>Read the settings through <paramref name="read"/> (the API passes its configuration, which carries
    /// the environment variables unprefixed and also lets a test host turn the watcher off).</summary>
    public static HealthWatchSettings From(Func<string, string?> read) => From(
        read(EnabledKey),
        read("OBSERVER_HEALTH_WATCH_INTERVAL_SEC"),
        read("OBSERVER_HEALTH_EVENT_OPEN_AFTER_SEC"),
        read("OBSERVER_HEALTH_EVENT_CLOSE_AFTER_SEC"),
        HealthLogic.Thresholds(
            read("OBSERVER_HEALTH_FRESHNESS_TARGET_SEC"),
            read("OBSERVER_HEALTH_LAG_THRESHOLD_SEC")));

    private static TimeSpan Seconds(string? raw, TimeSpan fallback, bool allowZero = false) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
        && (v > 0 || (allowZero && v == 0)) && v <= 86_400
            ? TimeSpan.FromSeconds(v)
            : fallback;
}

/// <summary>
/// Remembers each component's restart counter between observations, so a cumulative counter becomes a condition
/// ("restarted recently"). The first observation of a component is its baseline, never a restart, and a counter
/// that goes down (pods replaced) re-baselines. The watcher starts a new tracker whenever it (re)acquires the
/// writer lock (an API restart or a hand-over between replicas), so restarts that happened while this replica
/// was not the writer are not reported as recent.
/// </summary>
public sealed class RestartTracker(TimeSpan window)
{
    /// <summary>The default look-back: a component restarted within this window holds the restarts condition.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, int> _last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(DateTimeOffset At, int Count)>> _recent = new(StringComparer.Ordinal);

    public TimeSpan Window => window;

    /// <summary>Record one observation; a null count (no pod metrics) changes nothing.</summary>
    public void Observe(string component, int? restarts, DateTimeOffset now)
    {
        if (restarts is not { } count)
            return;
        if (_last.TryGetValue(component, out var prev) && count > prev)
        {
            if (!_recent.TryGetValue(component, out var list))
                _recent[component] = list = [];
            list.Add((now, count - prev));
        }
        _last[component] = count;
    }

    /// <summary>Restarts of <paramref name="component"/> within the window ending at <paramref name="now"/>.</summary>
    public int RecentRestarts(string component, DateTimeOffset now)
    {
        if (!_recent.TryGetValue(component, out var list))
            return 0;
        list.RemoveAll(e => now - e.At > window);
        return list.Sum(e => e.Count);
    }
}

/// <summary>The health rules (TOBS-33): what holds in one observation of the health report.</summary>
public static class HealthRules
{
    /// <summary>How many of the most recent history buckets are searched for a known freshness or wait value.
    /// The newest buckets can be empty (no admissions yet); an older known value stands in until a newer one
    /// arrives. Nothing known in the look-back reads as unknown: no condition.</summary>
    public const int RecentBuckets = 5;

    /// <summary>
    /// Evaluate every rule the health report already derives: each component's status (warn or crit), freshness
    /// p95 against its target, the raw-bucket wait against the lag threshold, recent restarts, a retention
    /// pass that failed or was missed, and what the evaluator reports of its tiers (TOBS-206): telemetry it abandoned
    /// because it runs without the tier it was owed to, or a tier it disagrees with the API about. Unknown inputs (no rollup, no pod metrics, no retention report) never raise
    /// a condition. Restart counters are fed into <paramref name="restarts"/> as a side effect.
    /// </summary>
    public static IReadOnlyList<HealthCondition> Evaluate(
        HealthView view, RetentionStatus? retention, HealthThresholds thresholds, RestartTracker restarts, DateTimeOffset now,
        RawBucketStatus? rawBucket = null)
    {
        var conditions = new List<HealthCondition>();
        var rawBucketFault = HealthLogic.RawBucketFaultMessage(rawBucket);

        foreach (var c in view.Components)
        {
            // One event per fault (TOBS-119): a raw-bucket fault raises its own condition below, so a row it degrades is
            // judged by what else is wrong with it (a lagging stream, a pod not ready), and raises nothing if nothing is.
            var status = rawBucketFault is not null && c.StatusWithoutRawBucketFault is { } without ? without : c.Status;
            if (status is "warn" or "crit")
            {
                var what = status == "crit" ? "down" : "degraded";
                var detail = c.RunningDesired is { } rd ? $" ({rd} ready)" : "";
                conditions.Add(new HealthCondition(c.Name, HealthRuleKeys.Status, status, $"{c.Name} is {what}{detail}."));
            }

            restarts.Observe(c.Name, c.Restarts, now);
            var recent = restarts.RecentRestarts(c.Name, now);
            if (recent > 0)
                conditions.Add(new HealthCondition(c.Name, HealthRuleKeys.Restarts, "warn",
                    $"{c.Name} restarted {recent} time{(recent == 1 ? "" : "s")} in the last {(int)restarts.Window.TotalMinutes} min."));
        }

        if (view.History is { } h)
        {
            if (LatestKnown(h.FreshnessP95Sec) is { } fresh && fresh > thresholds.FreshnessTargetSec)
                conditions.Add(new HealthCondition("Ingest", HealthRuleKeys.Freshness, "warn",
                    $"Freshness p95 is {Sec(fresh)}, over the {Sec(thresholds.FreshnessTargetSec)} target."));
            if (LatestKnown(h.RawBucketWaitMaxSec) is { } wait && wait > thresholds.LagThresholdSec)
                conditions.Add(new HealthCondition("Raw bucket", HealthRuleKeys.RawBucketLag, "warn",
                    $"Raw-bucket wait reached {Sec(wait)}, over the {Sec(thresholds.LagThresholdSec)} lag threshold."));
        }

        // Consumed events the evaluator could not remove from the raw bucket (TOBS-116), spool files it could not read
        // or orphans it could not remove (TOBS-118), malformed or rejected envelopes, or a spool directory it cannot
        // list (TOBS-123): critical once nothing is admitted (admission paused, or the spool cannot be listed),
        // otherwise a warning, the same status the Evaluator stage shows (TOBS-119).
        if (rawBucketFault is { } fault)
            conditions.Add(new HealthCondition("Raw bucket", HealthRuleKeys.RawBucketFault,
                HealthLogic.RawBucketFaultStatus(rawBucket), fault));

        // The evaluator's tiers (TOBS-206): the same warnings the Storage tiers section shows.
        if (view.Tiers.Evaluator is { Status: "warn" } evaluator)
            conditions.Add(new HealthCondition("Evaluator", HealthRuleKeys.EvaluatorTiers, "warn",
                string.Join(" ", evaluator.Warnings)));

        switch (HealthLogic.SchedulerState(retention, now))
        {
            case "failed":
                conditions.Add(new HealthCondition(RetentionRunner.PurgeComponent, HealthRuleKeys.RetentionFailed, "warn",
                    $"The last retention pass failed: {retention!.LastError}"));
                break;
            case "missed":
                conditions.Add(new HealthCondition(RetentionRunner.PurgeComponent, HealthRuleKeys.RetentionMissed, "warn",
                    HealthLogic.MissedPassNote));
                break;
        }

        return conditions;
    }

    /// <summary>The newest non-null value among the last <see cref="RecentBuckets"/> buckets, or null.</summary>
    public static double? LatestKnown(IReadOnlyList<double?> values)
    {
        for (var i = values.Count - 1; i >= 0 && i >= values.Count - RecentBuckets; i--)
            if (values[i] is { } v)
                return v;
        return null;
    }

    private static string Sec(double v) => $"{v.ToString("0.##", CultureInfo.InvariantCulture)} s";
}

/// <summary>What the flap control asks the watcher to write.</summary>
public abstract record HealthAction(HealthKey Key);

/// <summary>Open an event that has held for the open delay. <see cref="StartedAt"/> is when it was first seen.</summary>
public sealed record OpenHealthEvent(HealthKey Key, string Severity, string Message, DateTimeOffset StartedAt) : HealthAction(Key);

/// <summary>An open event's severity or message changed.</summary>
public sealed record UpdateHealthEvent(HealthKey Key, long EventId, string Severity, string Message) : HealthAction(Key);

/// <summary>Close an event that has been clear for the close delay. <see cref="EndedAt"/> is when it first cleared.</summary>
public sealed record CloseHealthEvent(HealthKey Key, long EventId, DateTimeOffset EndedAt) : HealthAction(Key);

/// <summary>
/// Flap control for the health-event log (TOBS-33): one event per (component, rule) with a start and an end. A
/// condition opens an event only after holding for <c>openAfter</c> (the event starts when it was first seen) and
/// the event closes only after the condition has been clear for <c>closeAfter</c> (it ends when it first cleared).
/// A condition that blips back during the close delay keeps the same event open. Open events are loaded with
/// <see cref="Resume"/>, so a restarted watcher continues them instead of opening duplicates.
/// </summary>
public sealed class HealthFlapControl(TimeSpan openAfter, TimeSpan closeAfter)
{
    private enum Phase { Pending, Open, Closing }

    private sealed class Track
    {
        public Phase Phase;
        public DateTimeOffset Since; // Pending: first seen. Closing: first clear.
        public long EventId;         // 0 until the open is written.
        public string Severity = "warn";
        public string Message = "";
    }

    private readonly Dictionary<HealthKey, Track> _tracks = [];

    /// <summary>Severity order: crit outranks warn.</summary>
    public static string Worst(string a, string b) => a == "crit" || b == "crit" ? "crit" : "warn";

    /// <summary>Forget everything and continue from the open events in the log (restart, lock hand-over or a
    /// failed write). Pending conditions start their open delay again.</summary>
    public void Resume(IEnumerable<HealthEventRow> open)
    {
        _tracks.Clear();
        foreach (var e in open.Where(e => e.EndedAt is null && e.Severity != "info"))
            _tracks[new HealthKey(e.Component, e.Rule)] = new Track
            {
                Phase = Phase.Open, Since = e.StartedAt, EventId = e.Id, Severity = e.Severity, Message = e.Message,
            };
    }

    /// <summary>Bind the id of an event the watcher just wrote for an <see cref="OpenHealthEvent"/>.</summary>
    public void Opened(HealthKey key, long eventId)
    {
        if (_tracks.TryGetValue(key, out var t) && t.Phase != Phase.Pending)
            t.EventId = eventId;
    }

    /// <summary>The open events currently tracked (for tests and diagnostics).</summary>
    public IReadOnlyCollection<HealthKey> OpenKeys =>
        _tracks.Where(kv => kv.Value.Phase != Phase.Pending).Select(kv => kv.Key).ToList();

    /// <summary>Advance on one observation: the conditions that hold at <paramref name="now"/>.</summary>
    public IReadOnlyList<HealthAction> Step(IEnumerable<HealthCondition> active, DateTimeOffset now)
    {
        var actions = new List<HealthAction>();
        var holding = new Dictionary<HealthKey, HealthCondition>();
        foreach (var c in active)
            holding[c.Key] = holding.TryGetValue(c.Key, out var prev) && prev.Severity == "crit" ? prev : c;

        foreach (var (key, c) in holding)
        {
            if (!_tracks.TryGetValue(key, out var t))
                _tracks[key] = t = new Track { Phase = Phase.Pending, Since = now, Severity = c.Severity, Message = c.Message };

            switch (t.Phase)
            {
                case Phase.Pending:
                    t.Severity = Worst(t.Severity, c.Severity);
                    t.Message = c.Message;
                    if (now - t.Since >= openAfter)
                    {
                        t.Phase = Phase.Open;
                        actions.Add(new OpenHealthEvent(key, t.Severity, t.Message, t.Since));
                    }
                    break;
                case Phase.Closing:
                case Phase.Open:
                    t.Phase = Phase.Open;
                    var severity = Worst(t.Severity, c.Severity);
                    if (severity != t.Severity || c.Message != t.Message)
                    {
                        t.Severity = severity;
                        t.Message = c.Message;
                        if (t.EventId != 0)
                            actions.Add(new UpdateHealthEvent(key, t.EventId, severity, c.Message));
                    }
                    break;
            }
        }

        foreach (var (key, t) in _tracks.ToList())
        {
            if (holding.ContainsKey(key))
                continue;
            switch (t.Phase)
            {
                case Phase.Pending:
                    _tracks.Remove(key); // cleared before it held long enough: never an event.
                    break;
                case Phase.Open:
                    t.Phase = Phase.Closing;
                    t.Since = now;
                    if (closeAfter == TimeSpan.Zero)
                        goto case Phase.Closing;
                    break;
                case Phase.Closing:
                    if (now - t.Since >= closeAfter)
                    {
                        _tracks.Remove(key);
                        if (t.EventId != 0)
                            actions.Add(new CloseHealthEvent(key, t.EventId, t.Since));
                    }
                    break;
            }
        }
        return actions;
    }
}

/// <summary>One alert a health event raised (TOBS-101): the one sent when it opened (<see cref="Resolved"/> false)
/// or when it resolved, with the severity it carried and what each enabled channel did with it. An empty
/// <see cref="Deliveries"/> means no channel was enabled when it fired. A <see cref="Manual"/> one is an admin's
/// "send to a channel" from the event log (TOBS-102): one delivery, for the channel picked, and
/// <see cref="SentBy"/> the admin's email (null on every automatic alert).</summary>
public sealed record HealthEventAlertView(
    long Id, DateTimeOffset AtUtc, bool Resolved, string? Severity, IReadOnlyList<AlertDeliveryView> Deliveries,
    bool Manual, string? SentBy);

/// <summary>One health event on the Storage and health page (TOBS-33). <see cref="Severity"/> is info, warn or
/// crit. <see cref="DurationSec"/> is end minus start for a closed warning, start to now for an ongoing one, and
/// null for an informational event (an instant). <see cref="Alerts"/> are the alerts it raised, oldest first, with
/// their delivery outcomes (TOBS-101); empty for an informational event, and for one whose alerts were recorded
/// before the event id was kept or have aged out of the alert history.</summary>
public sealed record HealthEventView(
    long Id, string Component, string Rule, string RuleLabel, string Severity, string Message,
    DateTimeOffset StartedAt, DateTimeOffset? EndedAt, bool Ongoing, double? DurationSec,
    IReadOnlyList<HealthEventAlertView> Alerts);

/// <summary>The health-event log panel: the watcher's configuration and the events of the window, newest first.
/// <see cref="Hours"/> is the window actually served.</summary>
public sealed record HealthEventsView(
    bool WatcherEnabled, int IntervalSec, int OpenAfterSec, int CloseAfterSec, int Hours,
    IReadOnlyList<HealthEventView> Events);

/// <summary>Shapes the health-event log for the page.</summary>
public static class HealthEventViews
{
    public const int DefaultHours = 24;
    public const int MaxHours = 24 * 30;
    public const int MaxEvents = 500;

    /// <summary>The window in hours: the default when missing, clamped to 1..<see cref="MaxHours"/>.</summary>
    public static int Hours(int? hours) => hours is { } h ? Math.Clamp(h, 1, MaxHours) : DefaultHours;

    public static HealthEventView Event(HealthEventRow r, DateTimeOffset now, IReadOnlyList<HealthEventAlertView>? alerts = null)
    {
        var info = r.Severity == "info";
        var ongoing = !info && r.EndedAt is null;
        double? duration = info ? null : Math.Max(0, Math.Round(((r.EndedAt ?? now) - r.StartedAt).TotalSeconds));
        return new HealthEventView(
            r.Id, r.Component, r.Rule, HealthRuleKeys.Label(r.Rule), r.Severity, r.Message, r.StartedAt, r.EndedAt,
            ongoing, duration, alerts ?? []);
    }

    /// <summary>The panel view: events newest first (by start, then id), each with the alerts it raised.</summary>
    public static HealthEventsView Build(
        IReadOnlyList<HealthEventRow> rows, HealthWatchSettings settings, int hours, DateTimeOffset now,
        IReadOnlyList<AlertHistoryRow>? alerts = null)
    {
        var raised = AlertsByEvent(rows, alerts ?? []);
        return new(
            settings.Enabled, (int)settings.Interval.TotalSeconds, (int)settings.OpenAfter.TotalSeconds,
            (int)settings.CloseAfter.TotalSeconds, hours,
            rows.OrderByDescending(r => r.StartedAt).ThenByDescending(r => r.Id)
                .Select(r => Event(r, now, raised.GetValueOrDefault(r.Id)))
                .ToList());
    }

    /// <summary>
    /// The alerts each event raised (TOBS-101), oldest first. The watcher records the id of the event an alert was
    /// raised for, so an alert belongs to the event with that id; it must also name the same component and rule and
    /// have fired no earlier than the event started. The two tables are pruned on their own schedules and their ids
    /// are independent sequences, so the extra checks keep a stale alert from attaching to an unrelated event that
    /// happens to reuse its id (a recreated log). Alerts with no event id, or for no listed event, are left out.
    /// </summary>
    public static IReadOnlyDictionary<long, IReadOnlyList<HealthEventAlertView>> AlertsByEvent(
        IReadOnlyList<HealthEventRow> events, IReadOnlyList<AlertHistoryRow> alerts)
    {
        var byId = new Dictionary<long, HealthEventRow>();
        foreach (var e in events)
            byId.TryAdd(e.Id, e);
        return alerts
            .Where(a => a.HealthEventId is { } id && byId.TryGetValue(id, out var e) && Matches(e, a))
            .GroupBy(a => a.HealthEventId!.Value)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<HealthEventAlertView>)g.OrderBy(a => a.FiredAt).ThenBy(a => a.Id).Select(AlertView).ToList());
    }

    private static bool Matches(HealthEventRow e, AlertHistoryRow a) =>
        a.Kind == nameof(Alerting.AlertKind.Health)
        && string.Equals(a.HealthComponent, e.Component, StringComparison.Ordinal)
        && string.Equals(a.HealthRule, e.Rule, StringComparison.Ordinal)
        && a.FiredAt >= e.StartedAt;

    private static HealthEventAlertView AlertView(AlertHistoryRow a) => new(
        a.Id, a.FiredAt, a.HealthResolved ?? false, a.HealthSeverity,
        [.. a.Deliveries.Select(d => new AlertDeliveryView(d.Channel, d.Outcome, d.Reason))],
        a.Manual, a.Manual ? a.SentBy : null);
}
