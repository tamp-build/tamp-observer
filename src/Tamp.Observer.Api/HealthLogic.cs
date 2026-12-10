using System.Globalization;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api;

/// <summary>The chart window of the health history: its label, span and how many buckets it is drawn with.</summary>
public sealed record HistoryWindow(string Label, TimeSpan Span, int Buckets);

/// <summary>Health thresholds (design 7.8): freshness target and raw-bucket lag threshold, in seconds.</summary>
public sealed record HealthThresholds(double FreshnessTargetSec, double LagThresholdSec)
{
    public static HealthThresholds Default { get; } = new(10, 30);
}

/// <summary>
/// The pure decisions behind the Storage and health report (TOBS-33): status derivation, pod-to-component
/// matching, the history and KPI shaping over the rollup, and the retention view. Kept apart from the I/O in
/// <see cref="HealthReport"/> so every rule here is unit tested without Postgres, Valkey or a cluster.
/// </summary>
public static class HealthLogic
{
    /// <summary>The width of one rollup bucket (TOBS-25). History and KPI windows end on a whole rollup bucket so
    /// the in-progress minute never reads as a sudden drop.</summary>
    public const long RollupBucketNano = 60_000_000_000L;

    /// <summary>The recent window the ingest-rate and freshness KPIs are computed over.</summary>
    public static readonly TimeSpan KpiWindow = TimeSpan.FromMinutes(15);

    private const long NanoPerSec = 1_000_000_000L;

    /// <summary>Note for the replay signal: it is not part of the rollup, so it has no history to draw.</summary>
    public const string ReplayNote = "Replay chunks are written straight to the blob store, not through the raw bucket, so they are not rolled up.";

    /// <summary>Why the retention section shows no volume capacity or projection.</summary>
    public const string VolumeNote =
        "Volume capacity is not available: Postgres does not report the filesystem it runs on, and the API's "
        + "namespace-scoped role cannot read kubelet volume stats. Sizes are shown instead, with no fill projection.";

    // ----- status derivation -----

    /// <summary>Valkey status: off when no Valkey is configured (the floor tier spools the raw bucket to files, so
    /// Valkey is optional), critical when configured but unreachable, a warning when any stream lags.</summary>
    public static string ValkeyStatus(ValkeyHealth? valkey, bool configured) =>
        !configured ? "off" : valkey is null ? "crit" : valkey.LaggingCount > 0 ? "warn" : "ok";

    /// <summary>The storage tiers this instance runs (TOBS-147), from the startup selection: the one source the
    /// pipeline, the tier cards and the components derive from. With <paramref name="retention"/>, the evaluator's own
    /// report of its tiers rides along (<see cref="Evaluator"/>, TOBS-206).</summary>
    public static StorageTiers Tiers(bool valkeyConfigured, string storeTier, bool clickHouse, RetentionStatus? retention = null) =>
        new(valkeyConfigured, storeTier, storeTier == "duckdb", clickHouse || storeTier == "clickhouse",
            Evaluator(retention, valkeyConfigured, storeTier));

    /// <summary>
    /// What the evaluator reports it runs with (TOBS-206), judged against what the API is configured for. Null when the
    /// report does not say (no pass yet, or an evaluator from before it reported its tiers). Warns when:
    /// <list type="bullet">
    /// <item>it writes Postgres only while admitted receipts still owe a ClickHouse write: the tier was switched off with
    /// writes owed, and that telemetry is abandoned (tier moves are upward only, ADR 0005), each item the raw bucket still
    /// holds quarantined with its bytes as it is delivered again;</item>
    /// <item>it writes spans and logs to one store while the API reads them from another (TOBS-137): what it admits is
    /// not shown;</item>
    /// <item>it drains a different raw bucket from the one the API reports on.</item>
    /// </list>
    /// Writes owed while it does run the tier are only noted: they are in flight or being retried.
    /// </summary>
    public static EvaluatorTiers? Evaluator(RetentionStatus? retention, bool valkeyConfigured, string storeTier)
    {
        if (retention?.Sink is not { Length: > 0 } sink)
            return null;
        var rawBucket = retention.RawBucket is { Length: > 0 } rb ? rb : "file";
        var owed = retention.TelemetryWritesOwed;
        var tier = sink == "clickhouse";
        var warnings = new List<string>();
        string? note = null;
        if (owed is > 0 && !tier)
            warnings.Add(AbandonedTelemetryWarning(owed.Value));
        else if (owed is > 0)
            note = $"Waiting for their ClickHouse write: {Items(owed.Value)} (in flight, or retried until ClickHouse takes it).";
        if (tier && storeTier != "clickhouse")
            warnings.Add($"The evaluator writes spans and logs to ClickHouse, but the API reads {storeTier}: spans and logs admitted now are not shown.");
        else if (!tier && storeTier == "clickhouse")
            warnings.Add("The API reads ClickHouse, but the evaluator writes Postgres only: ClickHouse receives no new spans or logs.");
        if ((rawBucket == "valkey") != valkeyConfigured)
            warnings.Add(rawBucket == "valkey"
                ? "The evaluator drains Valkey, but the API has no Valkey configured, so the raw-bucket panels do not show it."
                : "The API reports on Valkey streams, but the evaluator drains the file spool.");
        return new EvaluatorTiers(sink, rawBucket, owed, retention.LastRunAt, warnings.Count > 0 ? "warn" : "ok", warnings, note);
    }

    /// <summary>The warning for telemetry owed to a tier the evaluator no longer runs (TOBS-206).</summary>
    public static string AbandonedTelemetryWarning(long owed) =>
        $"{Items(owed)} still owed a ClickHouse write at the last retention pass, and the evaluator runs without the "
        + "telemetry tier (OBSERVER_SINK=postgres): that telemetry is abandoned, not written to Postgres (tier moves are "
        + "upward only). Each item the raw bucket still holds is quarantined with its bytes as it is delivered again; a "
        + "receipt whose item is gone stays counted until the admission ledger forgets it.";

    private static string Items(long n) =>
        n == 1 ? "1 admitted item" : $"{n.ToString("N0", CultureInfo.InvariantCulture)} admitted items";

    /// <summary>
    /// The overall banner status and its one-sentence message (null when healthy). An unconfigured Valkey is not a
    /// fault: there is no buffering to read, so it neither degrades nor fails the banner. A freshness p95 over its
    /// target degrades it (TOBS-147): events are taking longer than promised to become queryable, which is the same
    /// condition the health watcher logs as an event. Open health events are folded in by <see cref="WithOpenEvents"/>.
    /// </summary>
    public static (string Status, string? Message) Overall(
        ValkeyHealth? valkey, bool valkeyConfigured, bool postgresOk, RawBucketStatus? rawBucket = null,
        double? freshnessP95Sec = null, double? freshnessTargetSec = null)
    {
        var lagging = valkey?.LaggingCount ?? 0;
        var buffered = valkey?.Streams.Sum(s => s.Pending) ?? 0;
        var dominant = valkey?.Streams.OrderByDescending(s => s.Pending).FirstOrDefault();
        if (valkeyConfigured && valkey is null)
            return ("critical", "Valkey is unreachable; ingest buffering cannot be read.");
        if (!postgresOk)
            return ("critical", "Postgres is unreachable.");
        if (RawBucketFaultStatus(rawBucket) == "crit")
            return ("critical", RawBucketFaultMessage(rawBucket));
        if (lagging > 0)
            return ("degraded", $"{dominant?.Name ?? "a stream"} is backing up ({buffered:N0} pending). Ingest is still accepting; nothing dropped.");
        if (RawBucketFaultMessage(rawBucket) is { } fault)
            return ("degraded", fault);
        if (freshnessP95Sec is { } fresh && freshnessTargetSec is { } target && fresh > target)
            return ("degraded", $"Freshness p95 is {Sec(fresh)}, over the {Sec(target)} target: new events are taking longer than that to become queryable.");
        return ("healthy", null);
    }

    /// <summary>
    /// Fold the open health events into the overall status (TOBS-147): the banner can never read healthy while the
    /// health-event log below it shows an open warning. An open critical event makes it critical, an open warning
    /// degraded; a worse state already derived from the live report keeps its own message. Informational events
    /// and closed ones are ignored. The message names the worst open event and how many others are open.
    /// </summary>
    public static (string Status, string? Message) WithOpenEvents(
        (string Status, string? Message) overall, IReadOnlyList<HealthEventRow> events)
    {
        var open = events
            .Where(e => e.EndedAt is null && e.Severity is "warn" or "crit")
            .OrderByDescending(e => e.Severity == "crit")
            .ThenBy(e => e.StartedAt)
            .ToList();
        if (open.Count == 0)
            return overall;
        var worst = open[0];
        var eventStatus = worst.Severity == "crit" ? "critical" : "degraded";
        if (Rank(overall.Status) >= Rank(eventStatus))
            return overall;
        var others = open.Count - 1;
        var more = others == 0 ? "" : $" {others} other open health event{(others == 1 ? "" : "s")}.";
        var label = HealthRuleKeys.Label(worst.Rule);
        return (eventStatus, $"Open health event: {worst.Component}, {label.ToLowerInvariant()}. {worst.Message}{more}");
    }

    private static int Rank(string status) => status switch
    {
        "critical" => 2,
        "degraded" => 1,
        _ => 0,
    };

    private static string Sec(double v) => $"{v.ToString("0.##", CultureInfo.InvariantCulture)} s";

    /// <summary>
    /// The raw-bucket fault in a sentence or two, or null when there is none. Consumed events the evaluator could not
    /// remove from the raw bucket (a spool file it can read but not delete, TOBS-116) are held and never admitted
    /// twice, so nothing is duplicated, but the bucket does not drain; at the reader's cap, admission pauses. Orphaned
    /// spool files it could not remove and spool files it could not read are faults too (TOBS-118), as are a spool
    /// directory it cannot list, malformed envelopes and envelopes naming a payload outside the spool (TOBS-123).
    /// Orphans it did remove are not a fault and are not mentioned here.
    /// </summary>
    public static string? RawBucketFaultMessage(RawBucketStatus? status)
    {
        if (status is not { IsFaulted: true })
            return null;
        var since = status.FaultSince is { } at ? $" since {at.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC" : "";
        var parts = new List<string>();
        string Since()
        {
            // Stated once, on the first sentence.
            var s = since;
            since = "";
            return s;
        }

        if (status.SpoolUnreadable)
            parts.Add($"The evaluator cannot list the spool directory{Since()}, so nothing is admitted; "
                + "check the evaluator's read access to the spool directory.");
        if (status.HeldItems > 0)
        {
            var effect = status.AdmissionPaused
                ? "Admission is paused until they can be removed."
                : "They are held as consumed and not admitted again; check the evaluator's write access to the spool.";
            parts.Add($"The evaluator could not remove {status.HeldItems:N0} consumed event(s) from the raw bucket{Since()}. {effect}");
        }
        if (status.UndeletableOrphans > 0)
            parts.Add($"The evaluator could not remove {status.UndeletableOrphans:N0} orphaned spool file(s){Since()}: "
                + "files whose pair is gone, which are never admitted; check the evaluator's write access to the spool.");
        if (status.UnreadableItems > 0)
            parts.Add($"The evaluator could not read {status.UnreadableItems:N0} spool file(s){Since()}; "
                + "their events are skipped until they can be read.");
        if (status.MalformedItems > 0)
            parts.Add($"The evaluator found {status.MalformedItems:N0} malformed spool envelope(s){Since()}; "
                + "they are never admitted, and are removed with their payload once past the orphan grace period.");
        if (status.UnsafePayloadPaths > 0)
            parts.Add($"The evaluator rejected {status.UnsafePayloadPaths:N0} spool envelope(s) naming a payload outside "
                + $"the spool directory{Since()}; the payload is never read or removed. Inspect and remove the envelope(s).");

        var error = string.IsNullOrWhiteSpace(status.LastError) ? "" : $" Last error: {status.LastError}";
        return string.Join(" ", parts) + error;
    }

    // The Evaluator stage's raw-bucket facts (TOBS-116, TOBS-118, TOBS-123).
    private static IEnumerable<string> RawBucketFacts(RawBucketStatus? rawBucket)
    {
        if (rawBucket is null)
            yield break;
        if (rawBucket.SpoolUnreadable)
            yield return "spool directory cannot be listed";
        if (rawBucket.HeldItems > 0)
            yield return rawBucket.AdmissionPaused
                ? $"{rawBucket.HeldItems:N0} consumed not removable · admission paused"
                : $"{rawBucket.HeldItems:N0} consumed not removable from the raw bucket";
        if (rawBucket.UndeletableOrphans > 0)
            yield return $"{rawBucket.UndeletableOrphans:N0} orphaned spool file(s) not removable";
        if (rawBucket.UnreadableItems > 0)
            yield return $"{rawBucket.UnreadableItems:N0} spool file(s) unreadable";
        if (rawBucket.MalformedItems > 0)
            yield return $"{rawBucket.MalformedItems:N0} malformed spool envelope(s)";
        if (rawBucket.UnsafePayloadPaths > 0)
            yield return $"{rawBucket.UnsafePayloadPaths:N0} spool envelope(s) with a payload outside the spool";
        if (rawBucket.OrphansRemoved > 0)
            yield return $"{rawBucket.OrphansRemoved:N0} orphaned spool file(s) removed";
    }

    /// <summary>
    /// The ingest pipeline stages. Optional stages read "off" with a "not configured" fact when their tier is not
    /// configured (Valkey on the floor tier, the DuckDB read accelerator, ClickHouse); only a configured stage that
    /// cannot be reached reads as down.
    /// </summary>
    public static IReadOnlyList<PipelineStage> Pipeline(
        ValkeyHealth? valkey, bool valkeyConfigured, bool postgresOk, string storeTier, bool clickHouse, long quarantineTotal,
        RawBucketStatus? rawBucket = null)
    {
        var buffered = valkey?.Streams.Sum(s => s.Pending) ?? 0;
        var lagging = valkey?.LaggingCount ?? 0;
        // The same tier record the page's KPI tiles, tier cards and components read (TOBS-147).
        var tiers = Tiers(valkeyConfigured, storeTier, clickHouse);
        var duck = tiers.DuckDb;
        var valkeyStatus = ValkeyStatus(valkey, valkeyConfigured);
        return
        [
            new("Receivers", "ok", ["OTLP gRPC :4317", "OTLP HTTP :4318", "POST /ingest/replay"], null),
            new("Collector", "ok", ["Go OTel", valkeyConfigured ? "landing to Valkey" : "landing to the file spool"], null),
            new("Valkey streams", valkeyStatus,
                !valkeyConfigured
                    ? ["not configured", "raw bucket is the file spool"]
                    : valkey is null
                        ? ["unreachable"]
                        : [$"{valkey.Streams.Count} stream(s) · {buffered:N0} pending", lagging > 0 ? $"{lagging} lagging" : "draining cleanly"],
                null, ValkeyReason(valkeyStatus)),
            // A raw-bucket fault (TOBS-116, TOBS-118, TOBS-123) is the evaluator's: it consumed events it could not
            // remove, found spool files it could not read or use or orphans it could not remove, or could not list the
            // spool at all. Removed orphans are only counted. Once nothing new is admitted it is critical, matching the
            // health event (TOBS-119).
            new("Evaluator", RawBucketFaultStatus(rawBucket),
                [".NET workers", $"{quarantineTotal} quarantined", .. RawBucketFacts(rawBucket)], null, RawBucketReason(rawBucket)),
            new("Postgres", postgresOk ? "ok" : "crit", postgresOk ? ["write store"] : ["unreachable"], "write",
                postgresOk ? null : StageReasons.Unreachable),
            new("DuckDB", duck ? "ok" : "off", [duck ? "read store · in-process" : "not configured"], "read",
                duck ? null : StageReasons.NotConfigured),
            new("ClickHouse", tiers.ClickHouse ? "ok" : "off", [tiers.ClickHouse ? "analytical tier" : "not configured"], "analytics",
                tiers.ClickHouse ? null : StageReasons.NotConfigured),
        ];
    }

    /// <summary>The reason code for the Valkey streams stage's status (TOBS-119), null when it is ok.</summary>
    public static string? ValkeyReason(string status) => status switch
    {
        "off" => StageReasons.NotConfigured,
        "crit" => StageReasons.Unreachable,
        "warn" => StageReasons.Lagging,
        _ => null,
    };

    /// <summary>The status a raw-bucket fault gives the Evaluator (TOBS-119): crit once nothing new is admitted (the
    /// spool directory cannot be listed, TOBS-123, or admission has paused), as the critical health event says; warn
    /// for any other fault (events held, files unreadable, envelopes malformed or rejected, orphans not removable);
    /// ok with no fault. Shared by the pipeline stage, the components row and the health event so all read the
    /// same.</summary>
    public static string RawBucketFaultStatus(RawBucketStatus? status) => status switch
    {
        not { IsFaulted: true } => "ok",
        { SpoolUnreadable: true } or { AdmissionPaused: true } => "crit",
        _ => "warn",
    };

    /// <summary>
    /// The reason code for a raw-bucket fault on the Evaluator stage (TOBS-119), null when there is no fault. A stage
    /// shows one reason, so with several faults at once the worst wins: spool unlistable (nothing is read at all,
    /// TOBS-123), then admission paused (nothing new admitted), then delete failing (the bucket does not drain), then
    /// read failing (events skipped until readable), then payload path rejected (an envelope pointing outside the
    /// spool, left for an operator, TOBS-123), then malformed envelopes (removed once past the orphan grace,
    /// TOBS-123), then orphans not removable (nothing is lost, the files only linger). Every fault is still listed in
    /// the stage's facts.
    /// </summary>
    public static string? RawBucketReason(RawBucketStatus? status) => status switch
    {
        not { IsFaulted: true } => null,
        { SpoolUnreadable: true } => StageReasons.SpoolUnlistable,
        { AdmissionPaused: true } => StageReasons.AdmissionPaused,
        { HeldItems: > 0 } => StageReasons.DeleteFailing,
        { UnreadableItems: > 0 } => StageReasons.ReadFailing,
        { UnsafePayloadPaths: > 0 } => StageReasons.PayloadPathRejected,
        { MalformedItems: > 0 } => StageReasons.MalformedEnvelopes,
        _ => StageReasons.OrphansUndeletable,
    };

    /// <summary>
    /// The components table. Valkey is optional: with none configured its row reads "off" (not configured), never
    /// critical, so the health watcher never opens an event for it (<see cref="HealthRules"/> only acts on warn and
    /// crit). Postgres is required, so unreachable is critical. The Evaluator row warns for a lagging stream and for
    /// a raw-bucket fault, and is critical once that fault stops admission (admission paused, TOBS-119, or the spool
    /// cannot be listed, TOBS-123).
    /// </summary>
    public static IReadOnlyList<ComponentHealth> Components(
        ValkeyHealth? valkey, bool valkeyConfigured, bool postgresOk, IReadOnlyList<PodMetrics> pods, DateTimeOffset now,
        RawBucketStatus? rawBucket = null, string storeTier = "postgres")
    {
        var lagging = valkey?.LaggingCount ?? 0;
        // A lagging stream shows on the Evaluator row (it is the one falling behind), not on Valkey.
        var valkeyStatus = !valkeyConfigured ? "off" : valkey is null ? "crit" : "ok";
        var fault = RawBucketFaultStatus(rawBucket);
        // Without the fault the row is judged as before: a lagging stream, or a pod that is not ready.
        var evaluator = Component(EvaluatorComponent, "evaluator", ".NET workers", lagging > 0 ? "warn" : "ok", pods, now);
        if (fault != "ok")
            evaluator = Component(EvaluatorComponent, "evaluator", ".NET workers", Worse(fault, evaluator.Status), pods, now)
                with { StatusWithoutRawBucketFault = evaluator.Status };
        return
        [
            Component("API", "api", ApiSubtitle(storeTier), "ok", pods, now),
            Component("Collector", "collector", "Go OTel", "ok", pods, now),
            evaluator,
            Component("Valkey", "valkey", valkeyConfigured ? "streams" : "not configured", valkeyStatus, pods, now),
            Component("Postgres", "postgres", "write store", postgresOk ? "ok" : "crit", pods, now),
            Component("Dex", "dex", "OIDC broker", "ok", pods, now),
        ];
    }

    /// <summary>What the API row says it does: it serves the UI and the reads of the configured read store, with
    /// DuckDB in-process only when DuckDB is that store (TOBS-147).</summary>
    public static string ApiSubtitle(string storeTier) => storeTier switch
    {
        "duckdb" => "serves UI + DuckDB in-process",
        "clickhouse" => "serves UI + reads ClickHouse",
        _ => "serves UI + reads Postgres",
    };

    /// <summary>The Evaluator's name in the components table: the row a raw-bucket fault degrades.</summary>
    public const string EvaluatorComponent = "Evaluator";

    private static string Worse(string a, string b) => a == "crit" || b == "crit" ? "crit" : a == "warn" || b == "warn" ? "warn" : a;

    // ----- components -----

    /// <summary>
    /// Merge a static component descriptor with live pod metrics. Pods match a component by the "-token" segment of
    /// their name (e.g. "observer-tamp-observer-api-xxxx" matches "api"). CPU and memory sum across matched pods;
    /// running/desired counts ready pods against matched pods; restarts sum; uptime is from the oldest start. With
    /// no matching pod (not in a cluster, or no RBAC) the live fields stay null and the static status stands.
    /// </summary>
    public static ComponentHealth Component(
        string name, string token, string subtitle, string status, IReadOnlyList<PodMetrics> pods, DateTimeOffset now)
    {
        var matched = pods.Where(p => p.Pod.Contains($"-{token}", StringComparison.Ordinal)).ToList();
        if (matched.Count == 0)
            return new ComponentHealth(name, subtitle, status, null, null, null, null, null);

        var cpu = matched.Any(p => p.CpuMillicores is not null) ? matched.Sum(p => p.CpuMillicores ?? 0) : (double?)null;
        var mem = matched.Any(p => p.MemoryBytes is not null) ? matched.Sum(p => p.MemoryBytes ?? 0) : (long?)null;
        var running = matched.Count(p => p.Running && p.Ready);
        var restarts = matched.Sum(p => p.Restarts);
        var starts = matched.Where(p => p.StartedAt is not null).Select(p => p.StartedAt!.Value).ToList();
        var uptime = starts.Count == 0 ? null : FormatUptime(now - starts.Min());
        // A matched pod that is not ready downgrades a healthy component.
        var liveStatus = running < matched.Count && status == "ok" ? "warn" : status;
        return new ComponentHealth(name, subtitle, liveStatus, $"{running} / {matched.Count}", cpu, mem, restarts, uptime);
    }

    /// <summary>A compact uptime: the two largest units.</summary>
    public static string FormatUptime(TimeSpan up) => up switch
    {
        { TotalDays: >= 1 } => $"{(int)up.TotalDays}d {up.Hours}h",
        { TotalHours: >= 1 } => $"{(int)up.TotalHours}h {up.Minutes}m",
        { TotalMinutes: >= 1 } => $"{(int)up.TotalMinutes}m",
        _ => $"{Math.Max(0, (int)up.TotalSeconds)}s",
    };

    // ----- thresholds and windows -----

    /// <summary>Thresholds from configuration values (seconds), falling back to the design defaults for any
    /// value that is missing, unparseable or not positive.</summary>
    public static HealthThresholds Thresholds(string? freshnessTargetSec, string? lagThresholdSec) => new(
        PositiveOr(freshnessTargetSec, HealthThresholds.Default.FreshnessTargetSec),
        PositiveOr(lagThresholdSec, HealthThresholds.Default.LagThresholdSec));

    private static double PositiveOr(string? raw, double fallback) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v > 0 ? v : fallback;

    /// <summary>The chart window from the query string: 1h (default), 6h or 24h, each drawn with 60 buckets.</summary>
    public static HistoryWindow Window(string? label) => label?.Trim().ToLowerInvariant() switch
    {
        "6h" => new HistoryWindow("6h", TimeSpan.FromHours(6), 60),
        "24h" => new HistoryWindow("24h", TimeSpan.FromHours(24), 60),
        _ => new HistoryWindow("1h", TimeSpan.FromHours(1), 60),
    };

    /// <summary>Whether <paramref name="label"/> names one of the chart windows <see cref="Window"/> knows (TOBS-146):
    /// anything else is refused rather than silently drawn as the default hour.</summary>
    public static bool IsWindow(string label) => label.Trim().ToLowerInvariant() is "1h" or "6h" or "24h";

    /// <summary>A window of <paramref name="span"/> ending on the last whole rollup bucket before
    /// <paramref name="now"/>, so the in-progress bucket is excluded.</summary>
    public static TimeWindow CompleteWindow(DateTimeOffset now, TimeSpan span)
    {
        var nowNano = now.ToUnixTimeMilliseconds() * 1_000_000L;
        var end = nowNano - (nowNano % RollupBucketNano);
        return new TimeWindow(end - (long)span.TotalMilliseconds * 1_000_000L, end);
    }

    // ----- rollup shaping -----

    /// <summary>The ingest-rate (events/s across every signal) and freshness p95 (received to queryable, seconds)
    /// KPIs over a recent window. Rate is null when there is no rollup to read; freshness is null when no wait was
    /// recorded in the window.</summary>
    public static (double? Rate, double? FreshnessP95Sec) Kpis(IReadOnlyList<IngestHealthBucket>? recent, TimeSpan window)
    {
        if (recent is null)
            return (null, null);
        var events = recent.Sum(b => b.CountBySignal.Values.Sum());
        var admit = LatencyHistogram.Empty();
        foreach (var b in recent)
            LatencyHistogram.AddInto(admit, b.AdmitHist);
        return (Math.Round(events / window.TotalSeconds, 2), P95Sec(admit));
    }

    /// <summary>
    /// The history arrays for the charts: per-signal events/s (spans, logs, metrics, errors; replay carries a note
    /// instead), freshness p95 and the longest raw-bucket wait per bucket. Null when there is no rollup to read.
    /// A bucket with no recorded wait reads null (unknown), never zero.
    /// </summary>
    public static HealthHistory? History(
        IReadOnlyList<IngestHealthBucket>? buckets, HistoryWindow window, HealthThresholds thresholds)
    {
        if (buckets is null || buckets.Count == 0)
            return null;
        var bucketSec = window.Span.TotalSeconds / buckets.Count;
        List<double> Rate(Func<IngestHealthBucket, long> pick) =>
            buckets.Select(b => Math.Round(pick(b) / bucketSec, 3)).ToList();

        var throughput = new List<SignalThroughput>
        {
            new("span", "Spans", Rate(b => b.CountBySignal.GetValueOrDefault("span")), null),
            new("log", "Logs", Rate(b => b.CountBySignal.GetValueOrDefault("log")), null),
            new("metric", "Metrics", Rate(b => b.CountBySignal.GetValueOrDefault("metric")), null),
            new("error", "Errors", Rate(b => b.ErrorCount), null),
            new("replay", "Replay", null, ReplayNote),
        };
        var freshness = buckets.Select(b => P95Sec(b.AdmitHist)).ToList();
        var waitMax = buckets.Select(b => HasSamples(b.AdmitHist) ? Math.Round(b.AdmitMaxNano / (double)NanoPerSec, 3) : (double?)null).ToList();

        return new HealthHistory(
            window.Label, buckets[0].StartUnixNano, (int)Math.Round(bucketSec), throughput, freshness, waitMax,
            thresholds.FreshnessTargetSec, thresholds.LagThresholdSec);
    }

    private static bool HasSamples(IReadOnlyList<long> hist) => hist.Any(c => c > 0);

    private static double? P95Sec(IReadOnlyList<long> hist) =>
        HasSamples(hist) ? Math.Round(LatencyHistogram.Percentile(hist, 0.95) / NanoPerSec, 3) : null;

    // ----- retention -----

    private static readonly IReadOnlyDictionary<string, string> RetentionLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["spans"] = "Spans",
        ["logs"] = "Logs",
        ["metrics"] = "Metric points",
        ["rollup"] = "Rollup (charts, sparklines)",
        ["health-events"] = "Health events",
        ["alerts"] = "Alert history",
        [RetentionInventory.Replay] = "Session replay (metadata + blobs)",
        [RetentionInventory.Quarantine] = "Quarantine records",
        [RetentionInventory.QuarantinePayloads] = "Quarantine kept bytes",
    };

    /// <summary>The store a retention row's data is held in (TOBS-173).</summary>
    public const string PostgresStore = RetentionInventory.PostgresStore;

    /// <summary>The ClickHouse telemetry tier's store name.</summary>
    public const string ClickHouseStore = "clickhouse";

    /// <summary>The types the ClickHouse telemetry tier holds in Postgres's place: on that tier the evaluator writes
    /// them to ClickHouse only, so Postgres's own rows for them are shown only while it still holds some (data from
    /// before the tier was dialed up, until retention removes it). The rollup is not one: Postgres keeps the canonical
    /// rollup on every tier and ClickHouse a derived copy, so both are listed.</summary>
    private static readonly HashSet<string> ClickHouseTierTypes = new(StringComparer.Ordinal) { "spans", "logs" };

    /// <summary>The note on a ClickHouse row when the tier could not be read.</summary>
    public const string ClickHouseUnreadableNote = "ClickHouse could not be read.";

    /// <summary>The note on the kept quarantine bytes when a size cap is reported.</summary>
    public const string QuarantinePayloadCapNote =
        "Also capped in total size (OBSERVER_QUARANTINE_PAYLOAD_MAX_MB): past the cap the oldest go first.";

    /// <summary>The retention scheduler's state: off (no pass reported yet), failed (the last pass reported an
    /// error), missed (no pass for two intervals past the scheduled one) or ok. Shared by the retention section
    /// and the health watcher's retention rules, so both judge a pass the same way.</summary>
    public static string SchedulerState(RetentionStatus? status, DateTimeOffset now)
    {
        if (status?.LastRunAt is not { } last)
            return "off";
        if (status.LastError is not null)
            return "failed";
        var interval = status.IntervalMinutes > 0 ? TimeSpan.FromMinutes(status.IntervalMinutes) : (TimeSpan?)null;
        return interval is { } iv && now > last + iv + iv ? "missed" : "ok";
    }

    /// <summary>
    /// The retention section: per type keep window, size, oldest record and the scheduler's last and next purge.
    /// Keep windows come only from what the scheduler reported (<paramref name="status"/>); with no report they stay
    /// null and the section says so. A type whose oldest record is older than its keep window plus two scheduler
    /// intervals is flagged, as is a scheduler that has missed two passes or whose last pass failed. The rollup's
    /// keep window is the one its prune applies: the reported days plus the past clock-skew bound (TOBS-156, TOBS-173).
    /// Replay is pruned by the API, not the evaluator (TOBS-126), so its row takes its keep window, cadence and failures
    /// from <paramref name="replay"/>, the replay pass's own report.
    /// <para>
    /// With <paramref name="clickHouseTier"/> (TOBS-173) the rows also describe what the ClickHouse telemetry tier holds,
    /// from <paramref name="clickHouse"/> (null: it could not be read). Its rows are judged against the same windows,
    /// which the evaluator applies there as TTL, with the server's TTL merge interval as the cadence. Postgres's spans
    /// and logs rows are then shown only while Postgres still holds rows of them.
    /// </para>
    /// </summary>
    public static RetentionView Retention(
        IReadOnlyList<RetentionInventoryRow>? inventory, RetentionStatus? status, DateTimeOffset now,
        ReplayRetentionStatus? replay = null, bool clickHouseTier = false, ClickHouseInventory? clickHouse = null)
    {
        var interval = status is { IntervalMinutes: > 0 } ? TimeSpan.FromMinutes(status.IntervalMinutes) : (TimeSpan?)null;
        var next = status?.LastRunAt is { } last && interval is { } iv ? last + iv : (DateTimeOffset?)null;

        var tierRows = clickHouseTier ? ClickHouseRows(clickHouse, status, now) : [];
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<RetentionRow>();
        foreach (var inv in inventory ?? [])
        {
            // The tier's row for a type goes just before Postgres's.
            foreach (var tierRow in tierRows.Where(r => r.Type == inv.Type && placed.Add(r.Type)))
                rows.Add(tierRow);
            if (clickHouseTier && ClickHouseTierTypes.Contains(inv.Type) && inv.OldestUnixNano is null
                && (clickHouse is null || clickHouse.Types.Any(t => t.Type == inv.Type)))
                continue;
            if (inv.Type == RetentionInventory.Replay)
            {
                rows.Add(ReplayRow(inv, replay, now));
                continue;
            }
            rows.Add(Row(inv, status, interval, now));
        }
        rows.InsertRange(0, tierRows.Where(r => !placed.Contains(r.Type)));

        var (schedulerStatus, schedulerNote) = SchedulerState(status, now) switch
        {
            "off" => ("off", "The retention scheduler has not reported a pass yet."),
            "failed" => ("warn", $"The last pass failed: {status!.LastError}"),
            "missed" => ("warn", MissedPassNote),
            _ => ("ok", (string?)null),
        };

        return new RetentionView(
            schedulerStatus, schedulerNote, status?.IntervalMinutes, status?.LastRunAt, next,
            status is null ? null : RetentionRunner.Removed(status),
            rows, VolumeNote);
    }

    /// <summary>The keep window the evaluator applies to <paramref name="type"/>, as reported in
    /// <paramref name="status"/>: the days shown, and the window rows are judged against. Null when not reported.</summary>
    private static (int? Days, TimeSpan? Window) Keep(string type, RetentionStatus? status)
    {
        if (status is null)
            return (null, null);
        int? days = type switch
        {
            "rollup" => status.RollupRetentionDays,
            // 0 means the reporting evaluator predates the health-event log: not reported, not "keep 0 days".
            "health-events" => status.HealthEventRetentionDays > 0 ? status.HealthEventRetentionDays : null,
            // Likewise for an evaluator that predates the alert history (TOBS-99).
            "alerts" => status.AlertRetentionDays > 0 ? status.AlertRetentionDays : null,
            // And for one that kept quarantine records forever (TOBS-154).
            RetentionInventory.Quarantine => status.QuarantineRetentionDays > 0 ? status.QuarantineRetentionDays : null,
            // And for one that left the kept bytes unpruned, or predates reporting their window (TOBS-173).
            RetentionInventory.QuarantinePayloads =>
                status.QuarantinePayloadRetentionDays > 0 ? status.QuarantinePayloadRetentionDays : null,
            _ => status.TelemetryRetentionDays,
        };
        if (days is not { } d)
            return (null, null);
        var window = TimeSpan.FromDays(d);
        // The rollup is bucketed by chart time, up to the past clock-skew bound before receipt, and its prune (and the
        // ClickHouse TTL) keeps that much on top of the window (TOBS-156); judging it against the bare window flagged
        // every install older than the window, forever (TOBS-173). An evaluator that does not report the bound applies
        // the default one.
        if (type == "rollup")
            window += status.RollupClockSkewPastMinutes is { } skew ? TimeSpan.FromMinutes(skew) : ClockSkewTolerance.DefaultPast;
        return (days, window);
    }

    private static DateTimeOffset? Oldest(long? unixNano) =>
        unixNano is { } o ? DateTimeOffset.FromUnixTimeMilliseconds(o / 1_000_000L) : null;

    // A row Postgres holds, pruned by the evaluator's scheduler.
    private static RetentionRow Row(RetentionInventoryRow inv, RetentionStatus? status, TimeSpan? interval, DateTimeOffset now)
    {
        var (days, window) = Keep(inv.Type, status);
        var oldest = Oldest(inv.OldestUnixNano);
        var (rowStatus, note) = RowStatus(window, oldest, interval, now);
        long? cap = null;
        if (inv.Type == RetentionInventory.QuarantinePayloads && days is not null && status!.QuarantinePayloadMaxBytes > 0)
        {
            cap = status.QuarantinePayloadMaxBytes;
            note ??= QuarantinePayloadCapNote;
        }
        return new RetentionRow(
            inv.Type, RetentionLabels.GetValueOrDefault(inv.Type, inv.Type), days, inv.SizeBytes, oldest, rowStatus, note,
            inv.Store, cap);
    }

    // The ClickHouse tier's rows (TOBS-173): what it reported, or every type it holds marked unreadable.
    private static List<RetentionRow> ClickHouseRows(ClickHouseInventory? clickHouse, RetentionStatus? status, DateTimeOffset now)
    {
        if (clickHouse is null)
        {
            return ClickHouseRetentionInventory.Types
                .Select(t => new RetentionRow(
                    t.Type, RetentionLabels.GetValueOrDefault(t.Type, t.Type), Keep(t.Type, status).Days, null, null, "off",
                    ClickHouseUnreadableNote, ClickHouseStore))
                .ToList();
        }
        return clickHouse.Types
            .Select(t =>
            {
                var (days, window) = Keep(t.Type, status);
                var oldest = Oldest(t.OldestUnixNano);
                // TTL is applied by a background merge, so the server's TTL merge interval is this tier's cadence.
                var (rowStatus, note) = RowStatus(window, oldest, clickHouse.TtlMergeInterval, now);
                return new RetentionRow(
                    t.Type, RetentionLabels.GetValueOrDefault(t.Type, t.Type), days, t.SizeBytes, oldest, rowStatus, note,
                    ClickHouseStore);
            })
            .ToList();
    }

    // The replay row (TOBS-126): keep window and cadence from the API's replay pass, which reports apart from the
    // evaluator's scheduler; a failed or missed replay pass flags the row, since the scheduler status above does not
    // cover it.
    private static RetentionRow ReplayRow(RetentionInventoryRow inv, ReplayRetentionStatus? replay, DateTimeOffset now)
    {
        int? keep = replay is { RetentionDays: > 0 } ? replay.RetentionDays : null;
        var interval = replay is { IntervalMinutes: > 0 } ? TimeSpan.FromMinutes(replay.IntervalMinutes) : (TimeSpan?)null;
        var oldest = Oldest(inv.OldestUnixNano);
        var (rowStatus, note) = RowStatus(keep is { } k ? TimeSpan.FromDays(k) : null, oldest, interval, now);
        if (keep is not null && replay!.LastError is { } error)
            (rowStatus, note) = ("warn", $"The last replay pass failed: {error}");
        else if (keep is not null && replay!.LastRunAt is { } last && interval is { } iv && now > last + iv + iv)
            (rowStatus, note) = ("warn", ReplayMissedPassNote);
        return new RetentionRow(
            inv.Type, RetentionLabels.GetValueOrDefault(inv.Type, inv.Type), keep, inv.SizeBytes, oldest, rowStatus, note, inv.Store);
    }

    /// <summary>The replay row's note when the API's replay pass has missed its passes.</summary>
    public const string ReplayMissedPassNote =
        "The replay retention pass has missed its last pass. Is it turned off (OBSERVER_REPLAY_RETENTION_ENABLED)?";

    /// <summary>The note for a scheduler that has missed its passes.</summary>
    public const string MissedPassNote = "The retention scheduler has missed its last pass. Is the evaluator running?";

    private static (string Status, string? Note) RowStatus(TimeSpan? keep, DateTimeOffset? oldest, TimeSpan? interval, DateTimeOffset now)
    {
        if (keep is null)
            return ("off", "Keep window not reported yet.");
        if (oldest is null)
            return ("ok", "No records.");
        var slack = 2 * (interval ?? TimeSpan.FromHours(1));
        return now - oldest.Value > keep.Value + slack
            ? ("warn", "Holds records older than its keep window; purges may not be running.")
            : ("ok", null);
    }
}
