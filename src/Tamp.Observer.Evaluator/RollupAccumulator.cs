using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// Accumulates per-bucket rollup deltas while admitting one event (TOBS-25), mirroring
/// <see cref="IssueProjector"/>'s per-event statefulness. Spans and logs fold into fixed-width (default 60s)
/// buckets across four rollups: signal (count/error/bytes + latency+freshness histograms), operation (span
/// name: calls/errors + latency), issue (per-fingerprint occurrence count), and an issue-session dedup set.
/// <see cref="Build"/> emits one row per (key, bucket) so the sink does one upsert per bucket, not per event.
/// <para>Every event is bucketed, and its session last-seen kept, at its chart time (TOBS-156,
/// <see cref="ClockSkewTolerance"/>): its own time when that is within the tolerance of when the collector received
/// it, otherwise the received time, so an agent whose clock is far off charts when its data arrived. The source delay
/// (freshness) is still measured from the event's own time, which is how the skew shows up.</para>
/// <para>An event time that is not positive is unknown (TOBS-175): a log with neither a time nor an observed time,
/// or a span or metric point sent without one. The admit path stores such an event at its received time, so it is
/// charted there too, and it is left out of freshness, which has no source time to measure from (measured from 0 it
/// read as a delay of about 56 years). The backfill folds stored rows, whose unknown time was already replaced by the
/// received time, so it records such an event's delay as 0; a row stored at 0 before that is left out, as on admit.</para>
/// <para>Every rollup is also keyed by the event's Environment and Version (TOBS-161), so the rollup reads can be narrowed
/// to the filter bar's scope. An event with no Environment is keyed under <see cref="RollupDimensions.Unknown"/>.</para>
/// </summary>
public sealed class RollupAccumulator(long bucketNanos = RollupAccumulator.DefaultBucketNanos, ClockSkewTolerance? clockSkew = null)
{
    public const long DefaultBucketNanos = RollupGrid.BucketNanos; // 60s

    private sealed class SignalAgg
    {
        public long Event, Error, Bytes;
        public readonly long[] Lat = LatencyHistogram.Empty();
        public readonly long[] Fresh = LatencyHistogram.Empty();
        public readonly long[] Admit = LatencyHistogram.Empty();
        public long AdmitMax;
        public long LatMax;
    }

    private sealed class OpAgg
    {
        public long Count, Error;
        public readonly long[] Lat = LatencyHistogram.Empty();
        public long LatMax;
    }

    // The Environment and Version of an event (TOBS-161), part of every key.
    private readonly record struct Dims(Guid Env, Guid Ver)
    {
        public static Dims Of(Guid? environmentId, Guid versionId) => new(RollupDimensions.Environment(environmentId), versionId);
    }

    private readonly Dictionary<(Guid P, Guid S, Dims D, string Signal, long Bucket), SignalAgg> _signals = [];
    private readonly Dictionary<(Guid P, Guid S, Dims D, string Op, long Bucket), OpAgg> _ops = [];
    private readonly Dictionary<(Guid P, Guid S, Dims D, string Fp, long Bucket), long> _issues = [];
    private readonly Dictionary<(Guid P, Guid S, Dims D, string Fp, string Sid), long> _sessions = [];
    private readonly long _bucket = bucketNanos > 0 ? bucketNanos : DefaultBucketNanos;
    private readonly ClockSkewTolerance _skew = clockSkew ?? ClockSkewTolerance.Default;

    private long BucketOf(long eventNano) => eventNano - (eventNano % _bucket);

    // The time an event is charted at: its chart time when it has a time of its own, else when it was received.
    private long ChartTime(long eventNano, long receivedAtNano) =>
        eventNano > 0 ? _skew.ChartTime(eventNano, receivedAtNano) : receivedAtNano;

    // The source delay (freshness) of an event, skipped when its own time is unknown: there is nothing to measure from.
    private static void ObserveFresh(SignalAgg sig, long eventNano, long receivedAtNano)
    {
        if (eventNano <= 0) return;
        LatencyHistogram.Observe(sig.Fresh, Math.Max(0, receivedAtNano - eventNano));
    }

    public void AddSpan(Guid projectId, Guid serviceId, string name, long startUnixNano, long durationNano,
        bool isError, string? fingerprint, string? sessionId, long receivedAtNano, long admittedAtNano = 0,
        Guid? environmentId = null, Guid versionId = default)
    {
        var dims = Dims.Of(environmentId, versionId);
        var at = ChartTime(startUnixNano, receivedAtNano);
        var start = BucketOf(at);
        var sig = Signal(projectId, serviceId, dims, "span", start);
        sig.Event++;
        if (isError) sig.Error++;
        var duration = Math.Max(0, durationNano);
        LatencyHistogram.Observe(sig.Lat, duration);
        // The slowest span in the histogram (TOBS-143): bounds the percentile read back from it.
        sig.LatMax = Math.Max(sig.LatMax, duration);
        ObserveFresh(sig, startUnixNano, receivedAtNano);
        ObserveAdmit(sig, receivedAtNano, admittedAtNano);

        var opKey = (projectId, serviceId, dims, name, start);
        if (!_ops.TryGetValue(opKey, out var op)) _ops[opKey] = op = new OpAgg();
        op.Count++;
        if (isError) op.Error++;
        LatencyHistogram.Observe(op.Lat, duration);
        op.LatMax = Math.Max(op.LatMax, duration);

        Occurrence(projectId, serviceId, dims, fingerprint, start, sessionId, at);
    }

    public void AddLog(Guid projectId, Guid serviceId, long timeUnixNano, bool isError,
        string? fingerprint, string? sessionId, long receivedAtNano, long admittedAtNano = 0,
        Guid? environmentId = null, Guid versionId = default)
    {
        var dims = Dims.Of(environmentId, versionId);
        var at = ChartTime(timeUnixNano, receivedAtNano);
        var start = BucketOf(at);
        var sig = Signal(projectId, serviceId, dims, "log", start);
        sig.Event++;
        if (isError) sig.Error++;
        ObserveFresh(sig, timeUnixNano, receivedAtNano);
        ObserveAdmit(sig, receivedAtNano, admittedAtNano);

        Occurrence(projectId, serviceId, dims, fingerprint, start, sessionId, at);
    }

    /// <summary>Fold an already-stored span (a backfill over persisted telemetry, not the admit path). Uses the
    /// same mapping as admit: status 2 is an error, the session is the <see cref="ResourceKeys.SessionId"/>
    /// attribute, and freshness is measured from the stored receive time (millisecond precision). Shared by the
    /// Postgres and ClickHouse backfills so the two cannot drift. Keyed by the stored Environment and Version.</summary>
    public void AddStoredSpan(IngestedSpan s) =>
        AddSpan(s.ProjectId, s.ServiceId, s.Name, s.StartUnixNano, s.DurationNano, s.StatusCode == 2,
            s.Fingerprint, s.Attributes.GetValueOrDefault(ResourceKeys.SessionId), ReceivedNano(s.ReceivedAt),
            environmentId: s.EnvironmentId, versionId: s.VersionId);

    /// <summary>Fold an already-stored log (backfill). Severity 17 (OTLP ERROR) and above is an error.</summary>
    public void AddStoredLog(IngestedLog l) =>
        AddLog(l.ProjectId, l.ServiceId, l.TimeUnixNano, l.SeverityNumber >= 17,
            l.Fingerprint, l.Attributes.GetValueOrDefault(ResourceKeys.SessionId), ReceivedNano(l.ReceivedAt),
            environmentId: l.EnvironmentId, versionId: l.VersionId);

    private static long ReceivedNano(DateTimeOffset receivedAt) => ClockSkewTolerance.ReceivedNano(receivedAt);

    /// <summary>Count one gauge/sum metric point into the "metric" signal (TOBS-33 throughput by signal). Metric
    /// points carry no latency and never open Issues, so only the count, source delay and raw-bucket wait move.</summary>
    public void AddMetric(Guid projectId, Guid serviceId, long timeUnixNano, long receivedAtNano, long admittedAtNano = 0,
        Guid? environmentId = null, Guid versionId = default)
    {
        var sig = Signal(projectId, serviceId, Dims.Of(environmentId, versionId), "metric",
            BucketOf(ChartTime(timeUnixNano, receivedAtNano)));
        sig.Event++;
        ObserveFresh(sig, timeUnixNano, receivedAtNano);
        ObserveAdmit(sig, receivedAtNano, admittedAtNano);
    }

    // The raw-bucket wait (TOBS-33): how long the event sat between landing in the raw bucket and being admitted,
    // which is the "received to queryable" freshness. Skipped when either end is unknown (the backfill passes no
    // admit time, because it cannot know when a historical event was admitted).
    private static void ObserveAdmit(SignalAgg sig, long receivedAtNano, long admittedAtNano)
    {
        if (admittedAtNano <= 0 || receivedAtNano <= 0) return;
        var wait = Math.Max(0, admittedAtNano - receivedAtNano);
        LatencyHistogram.Observe(sig.Admit, wait);
        if (wait > sig.AdmitMax) sig.AdmitMax = wait;
    }

    private SignalAgg Signal(Guid p, Guid s, Dims d, string signal, long bucket)
    {
        var key = (p, s, d, signal, bucket);
        if (!_signals.TryGetValue(key, out var agg)) _signals[key] = agg = new SignalAgg();
        return agg;
    }

    private void Occurrence(Guid p, Guid s, Dims d, string? fingerprint, long bucket, string? sessionId, long eventNano)
    {
        if (string.IsNullOrEmpty(fingerprint)) return;
        var key = (p, s, d, fingerprint, bucket);
        _issues[key] = _issues.GetValueOrDefault(key) + 1;
        if (!string.IsNullOrEmpty(sessionId))
        {
            var sk = (p, s, d, fingerprint, sessionId);
            var prev = _sessions.GetValueOrDefault(sk);
            if (eventNano > prev) _sessions[sk] = eventNano;
        }
    }

    /// <summary>Distribute one event's payload bytes across the accumulated SIGNAL rows by event-count share
    /// (approximate; an OTLP export item is single-signal so this attributes its size to that signal).</summary>
    public void AttributeBytes(long totalBytes)
    {
        if (totalBytes <= 0) return;
        long totalEvents = 0;
        foreach (var a in _signals.Values) totalEvents += a.Event;
        if (totalEvents == 0) return;
        foreach (var a in _signals.Values) a.Bytes += totalBytes * a.Event / totalEvents;
    }

    public RollupDelta Build()
    {
        if (_signals.Count == 0 && _ops.Count == 0 && _issues.Count == 0 && _sessions.Count == 0)
            return RollupDelta.Empty;

        var signals = new List<SignalRollupRow>(_signals.Count);
        foreach (var (k, a) in _signals)
            signals.Add(new SignalRollupRow(k.P, k.S, k.Signal, k.Bucket, a.Event, a.Error, a.Bytes, a.Lat, a.Fresh, a.Admit, a.AdmitMax, a.LatMax,
                k.D.Env, k.D.Ver));

        var ops = new List<OperationRollupRow>(_ops.Count);
        foreach (var (k, a) in _ops)
            ops.Add(new OperationRollupRow(k.P, k.S, k.Op, k.Bucket, a.Count, a.Error, a.Lat, a.LatMax, k.D.Env, k.D.Ver));

        var issues = new List<IssueRollupRow>(_issues.Count);
        foreach (var (k, c) in _issues)
            issues.Add(new IssueRollupRow(k.P, k.S, k.Fp, k.Bucket, c, k.D.Env, k.D.Ver));

        var sessions = new List<IssueSessionRow>(_sessions.Count);
        foreach (var (k, lastSeen) in _sessions)
            sessions.Add(new IssueSessionRow(k.P, k.S, k.Fp, k.Sid, lastSeen, k.D.Env, k.D.Ver));

        return new RollupDelta(signals, ops, issues, sessions);
    }
}
