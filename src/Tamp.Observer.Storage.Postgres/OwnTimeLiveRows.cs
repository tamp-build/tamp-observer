using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Live rollup counts an evaluator released before TOBS-156 left at an event's own time (TOBS-170). The backfill
/// reconciles each chart-time bucket against the live row for the same key (<see cref="RollupResidual"/>), which
/// assumes the live row was built by today's accumulator. That holds for every event whose own time is within the
/// clock-skew tolerance of when it was received, since both accumulators bucket those alike. A skewed event, though,
/// is bucketed today at its received time, while an evaluator from before TOBS-156 counted it at its own time; then
/// the reconcile finds no live count at the received-time bucket, writes the event to the twin there, and every read
/// sums it twice.
/// <para>So before a day's residual is taken, the live counts such an event may sit under are moved to where it is
/// charted now. A key's count at an own-time bucket can only be such an event's where it exceeds what is charted at
/// that bucket today (<see cref="Learn"/>): everything the live row holds beyond the fold of the events charted there
/// came from somewhere else. Each skewed event's contribution moves from its own-time key to its chart-time key, taken
/// field by field from that excess and never beyond it (<see cref="Apply"/>). The excess is used up as it moves, across
/// the whole run, so one live count is never moved twice. The events whose contribution moved whole are the ones the
/// live rollup holds at their own time, so the twin restates neither their latency maximum nor their sessions at the
/// chart time (<see cref="Uncounted"/>): those stay where the live rows have them.</para>
/// <para>A move only ever adds to the live side of a reconcile, so it can only lower what the backfill writes, never
/// raise it; and since it takes no more than the excess, the reconcile at the own-time bucket, where the live row still
/// covers the fold, still writes nothing. An event the old evaluator counted, and nothing else, explains that excess
/// on any install where the live rollup has counted every event since it was introduced, so there the move is exact.
/// What it cannot tell apart is an own-time bucket holding both an event the old evaluator counted there and a
/// charted event the live rollup never saw (one stored before the live rollup existed): the two offset, and the read
/// total stays right while one bucket is off by the event in each direction. Excess left by raw rows that retention
/// pruned before the rollup's own rows may be taken by a skewed event the live rollup counted at its chart time, which
/// takes nothing from a reconcile there unless that bucket also holds events the live rollup never saw.</para>
/// </summary>
internal sealed class OwnTimeLiveRows
{
    internal enum Kind { Signal, Operation, Issue }

    /// <summary>A rollup key: the table, project, service, the signal, operation or fingerprint, the bucket, and the
    /// Environment and Version (TOBS-161).</summary>
    internal readonly record struct Key(Kind Table, Guid ProjectId, Guid ServiceId, string Name, long Bucket,
        Guid EnvironmentId = default, Guid VersionId = default)
    {
        public Key At(long bucket) => this with { Bucket = bucket };
    }

    /// <summary>What a day's skewed events add up to, per own-time bucket: the fold of the events whose own time is in
    /// <see cref="OwnBucket"/>, at the buckets they chart at today.</summary>
    internal sealed record Move(long OwnBucket, RollupDelta Charted);

    // What is left to move out of each own-time key, as the vector Values gives it. Present once learned. Keyed without
    // the Environment and Version (TOBS-161): every evaluator that counted an event at its own time predates them, so
    // its rows hold the unknown ones, and an excess is the same whatever the moved event's Environment.
    private readonly Dictionary<Key, long[]> _remaining = [];

    private static Key OwnTime(Key charted, long ownBucket) => RollupKeySplit.Coarse(charted.At(ownBucket));

    /// <summary>The own-time keys of <paramref name="moves"/> whose excess is not known yet, without their Environment
    /// and Version.</summary>
    public IReadOnlyList<Key> Unknown(IEnumerable<Move> moves) =>
        moves.SelectMany(m => Rows(m.Charted).Select(r => OwnTime(r.Key, m.OwnBucket)))
            .Distinct().Where(k => !_remaining.ContainsKey(k)).ToList();

    /// <summary>Record the excess at each of <paramref name="keys"/>: what <paramref name="live"/> holds there beyond
    /// <paramref name="charted"/>, the fold of the events charted at those buckets today, per field, floored at zero,
    /// each summed over its Environments and Versions. A key with no live row has none.</summary>
    public void Learn(IEnumerable<Key> keys, RollupDelta live, RollupDelta charted)
    {
        var l = Rows(RollupKeySplit.Coarse(live)).ToDictionary(r => r.Key, r => r.Values);
        var c = Rows(RollupKeySplit.Coarse(charted)).ToDictionary(r => r.Key, r => r.Values);
        foreach (var key in keys)
        {
            var have = l.GetValueOrDefault(key);
            if (have is null)
            {
                _remaining[key] = [];
                continue;
            }
            var explained = c.GetValueOrDefault(key);
            var excess = new long[have.Length];
            for (var i = 0; i < have.Length; i++)
                excess[i] = Math.Max(0, have[i] - (explained?[i] ?? 0));
            _remaining[key] = excess;
        }
    }

    /// <summary>The live rows <paramref name="live"/> with each skewed event's contribution moved in from its own-time
    /// key, as far as that key's remaining excess allows, and the (own bucket, chart-time key) rows of
    /// <paramref name="moves"/> that moved whole. Every key of the moves must have been learned. A contribution moves
    /// to its own Environment and Version's key (TOBS-161), so the reconcile there knows it is counted.</summary>
    public (RollupDelta Live, HashSet<(long Own, Key Charted)> Covered) Apply(RollupDelta live, IEnumerable<Move> moves)
    {
        var moved = new Dictionary<Key, long[]>();
        var covered = new HashSet<(long, Key)>();
        foreach (var move in moves.OrderBy(m => m.OwnBucket))
        foreach (var (key, values) in Rows(move.Charted).OrderBy(r => r.Key.Bucket).ThenBy(r => r.Key.Table)
                     .ThenBy(r => r.Key.ProjectId).ThenBy(r => r.Key.ServiceId).ThenBy(r => r.Key.Name, StringComparer.Ordinal)
                     .ThenBy(r => r.Key.EnvironmentId).ThenBy(r => r.Key.VersionId))
        {
            var remaining = _remaining[OwnTime(key, move.OwnBucket)];
            if (remaining.Length == 0)
                continue;
            var take = new long[values.Length];
            for (var i = 0; i < values.Length; i++)
            {
                take[i] = Math.Min(values[i], remaining[i]);
                remaining[i] -= take[i];
            }
            if (take.AsSpan().SequenceEqual(values))
                covered.Add((move.OwnBucket, key));
            if (Array.TrueForAll(take, v => v == 0))
                continue;
            if (moved.TryGetValue(key, out var into))
                for (var i = 0; i < take.Length; i++)
                    into[i] += take[i];
            else
                moved[key] = take;
        }
        return (moved.Count == 0 ? live : Add(live, moved), covered);
    }

    /// <summary>
    /// The day's residual with the latency maxima and sessions of the events the live rollup did not already hold:
    /// those of <paramref name="plain"/> (the events charted at their own time, where both accumulators put them) and
    /// of every skewed row that did not move whole (<paramref name="covered"/>). A skewed event that moved whole is held
    /// by a live row at its own time, maximum and session included, so restating them at the chart time would move
    /// that session's latest sighting, or raise that bucket's maximum, by an event the twin does not count.
    /// </summary>
    public static RollupDelta Uncounted(
        RollupDelta residual, RollupDelta plain, IReadOnlyList<Move> moves, HashSet<(long Own, Key Charted)> covered)
    {
        var latMax = new Dictionary<Key, long>();
        void Max(Key k, long v) => latMax[k] = Math.Max(latMax.GetValueOrDefault(k), v);
        foreach (var r in plain.Signals) Max(SignalKey(r), r.LatMaxNano);
        foreach (var r in plain.Operations) Max(OperationKey(r), r.LatMaxNano);

        var sessions = new Dictionary<(Guid, Guid, string, string, Guid, Guid), IssueSessionRow>();
        void Session(IssueSessionRow s)
        {
            var k = SessionKey(s);
            if (!sessions.TryGetValue(k, out var had) || s.LastSeenNano > had.LastSeenNano)
                sessions[k] = s;
        }
        foreach (var s in plain.Sessions) Session(s);

        foreach (var move in moves)
        {
            foreach (var r in move.Charted.Signals.Where(r => !covered.Contains((move.OwnBucket, SignalKey(r)))))
                Max(SignalKey(r), r.LatMaxNano);
            foreach (var r in move.Charted.Operations.Where(r => !covered.Contains((move.OwnBucket, OperationKey(r)))))
                Max(OperationKey(r), r.LatMaxNano);
            // A session is kept unless every occurrence of its fingerprint among these events moved whole.
            // Per Environment and Version (TOBS-161), as the session set is kept.
            var held = move.Charted.Issues
                .GroupBy(i => (i.ProjectId, i.ServiceId, i.Fingerprint, i.EnvironmentId, i.VersionId))
                .Where(g => g.All(i => covered.Contains((move.OwnBucket, IssueKey(i)))))
                .Select(g => g.Key).ToHashSet();
            foreach (var s in move.Charted.Sessions.Where(s =>
                         !held.Contains((s.ProjectId, s.ServiceId, s.Fingerprint, s.EnvironmentId, s.VersionId))))
                Session(s);
        }

        return residual with
        {
            Signals = residual.Signals.Select(r => r with { LatMaxNano = latMax.GetValueOrDefault(SignalKey(r)) }).ToList(),
            Operations = residual.Operations.Select(r => r with { LatMaxNano = latMax.GetValueOrDefault(OperationKey(r)) }).ToList(),
            Sessions = sessions.Values.ToList(),
        };
    }

    /// <summary>The deltas added together, as one fold of all their events would build it: counts and histogram cells
    /// summed, maxima and session sightings kept at the larger. Every histogram is
    /// <see cref="LatencyHistogram.Buckets"/> cells.</summary>
    public static RollupDelta Sum(IEnumerable<RollupDelta> deltas)
    {
        var signals = new Dictionary<Key, SignalRollupRow>();
        var ops = new Dictionary<Key, OperationRollupRow>();
        var issues = new Dictionary<Key, IssueRollupRow>();
        var sessions = new Dictionary<(Guid, Guid, string, string, Guid, Guid), IssueSessionRow>();
        foreach (var d in deltas)
        {
            foreach (var r in d.Signals)
                signals[SignalKey(r)] = signals.TryGetValue(SignalKey(r), out var s)
                    ? s with
                    {
                        EventCount = s.EventCount + r.EventCount, ErrorCount = s.ErrorCount + r.ErrorCount, Bytes = s.Bytes + r.Bytes,
                        LatHist = Plus(s.LatHist, Cells(r.LatHist), 0), FreshHist = Plus(s.FreshHist, Cells(r.FreshHist), 0),
                        LatMaxNano = Math.Max(s.LatMaxNano, r.LatMaxNano),
                    }
                    : r;
            foreach (var r in d.Operations)
                ops[OperationKey(r)] = ops.TryGetValue(OperationKey(r), out var o)
                    ? o with
                    {
                        Count = o.Count + r.Count, ErrorCount = o.ErrorCount + r.ErrorCount,
                        LatHist = Plus(o.LatHist, Cells(r.LatHist), 0), LatMaxNano = Math.Max(o.LatMaxNano, r.LatMaxNano),
                    }
                    : r;
            foreach (var r in d.Issues)
                issues[IssueKey(r)] = issues.TryGetValue(IssueKey(r), out var i) ? i with { Count = i.Count + r.Count } : r;
            foreach (var r in d.Sessions)
            {
                var k = SessionKey(r);
                if (!sessions.TryGetValue(k, out var had) || r.LastSeenNano > had.LastSeenNano)
                    sessions[k] = r;
            }
        }
        return new RollupDelta(signals.Values.ToList(), ops.Values.ToList(), issues.Values.ToList(), sessions.Values.ToList());
    }

    // The live rows with the moved counts added, and a row for each key the live rollup has none at.
    private static RollupDelta Add(RollupDelta live, Dictionary<Key, long[]> moved)
    {
        var signals = live.Signals.Select(r => Signal(r, moved.Remove(SignalKey(r), out var v) ? v : null)).ToList();
        var ops = live.Operations.Select(r => Operation(r, moved.Remove(OperationKey(r), out var v) ? v : null)).ToList();
        var issues = live.Issues.Select(r => moved.Remove(IssueKey(r), out var v) ? r with { Count = r.Count + v[0] } : r).ToList();
        foreach (var (k, v) in moved)
        {
            switch (k.Table)
            {
                case Kind.Signal:
                    signals.Add(Signal(new SignalRollupRow(k.ProjectId, k.ServiceId, k.Name, k.Bucket, 0, 0, 0, new long[N], new long[N],
                        EnvironmentId: k.EnvironmentId, VersionId: k.VersionId), v));
                    break;
                case Kind.Operation:
                    ops.Add(Operation(new OperationRollupRow(k.ProjectId, k.ServiceId, k.Name, k.Bucket, 0, 0, new long[N],
                        EnvironmentId: k.EnvironmentId, VersionId: k.VersionId), v));
                    break;
                default:
                    issues.Add(new IssueRollupRow(k.ProjectId, k.ServiceId, k.Name, k.Bucket, v[0], k.EnvironmentId, k.VersionId));
                    break;
            }
        }
        return new RollupDelta(signals, ops, issues, live.Sessions);
    }

    // Every histogram in a vector is LatencyHistogram.Buckets cells long, so a field sits at the same index in every
    // vector; a shorter stored histogram reads its missing cells as zero, as the reconcile reads it.
    private const int N = LatencyHistogram.Buckets;

    private static long[] Cells(long[] hist)
    {
        var cells = new long[N];
        Array.Copy(hist, cells, Math.Min(hist.Length, N));
        return cells;
    }

    private static SignalRollupRow Signal(SignalRollupRow r, long[]? add) => add is null
        ? r
        : r with
        {
            EventCount = r.EventCount + add[0],
            ErrorCount = r.ErrorCount + add[1],
            LatHist = Plus(r.LatHist, add, 2),
            FreshHist = Plus(r.FreshHist, add, 2 + N),
        };

    private static OperationRollupRow Operation(OperationRollupRow r, long[]? add) => add is null
        ? r
        : r with { Count = r.Count + add[0], ErrorCount = r.ErrorCount + add[1], LatHist = Plus(r.LatHist, add, 2) };

    private static long[] Plus(long[] hist, long[] add, int offset)
    {
        var result = Cells(hist);
        for (var i = 0; i < N; i++)
            result[i] += add[offset + i];
        return result;
    }

    internal static Key SignalKey(SignalRollupRow r) =>
        new(Kind.Signal, r.ProjectId, r.ServiceId, r.Signal, r.BucketStart, r.EnvironmentId, r.VersionId);

    internal static Key OperationKey(OperationRollupRow r) =>
        new(Kind.Operation, r.ProjectId, r.ServiceId, r.Operation, r.BucketStart, r.EnvironmentId, r.VersionId);

    internal static Key IssueKey(IssueRollupRow r) =>
        new(Kind.Issue, r.ProjectId, r.ServiceId, r.Fingerprint, r.BucketStart, r.EnvironmentId, r.VersionId);

    private static (Guid, Guid, string, string, Guid, Guid) SessionKey(IssueSessionRow s) =>
        (s.ProjectId, s.ServiceId, s.Fingerprint, s.SessionId, s.EnvironmentId, s.VersionId);

    /// <summary>Every counted row of <paramref name="delta"/> as its key and the vector of what a reconcile subtracts:
    /// counts and histogram cells. Payload bytes and the latency maximum are not moved: the fold has no bytes to
    /// reconcile, and a maximum is never subtracted. Sessions are handled by <see cref="Uncounted"/>.</summary>
    internal static IEnumerable<(Key Key, long[] Values)> Rows(RollupDelta delta)
    {
        foreach (var r in delta.Signals)
            yield return (SignalKey(r), [r.EventCount, r.ErrorCount, .. Cells(r.LatHist), .. Cells(r.FreshHist)]);
        foreach (var r in delta.Operations)
            yield return (OperationKey(r), [r.Count, r.ErrorCount, .. Cells(r.LatHist)]);
        foreach (var r in delta.Issues)
            yield return (IssueKey(r), [r.Count]);
    }

    /// <summary>The keys as rows of a delta, for looking their live rows up (only the keys are read).</summary>
    internal static RollupDelta KeysAsDelta(IEnumerable<Key> keys)
    {
        var list = keys.ToList();
        return new RollupDelta(
            list.Where(k => k.Table == Kind.Signal).Select(k => new SignalRollupRow(k.ProjectId, k.ServiceId, k.Name, k.Bucket, 0, 0, 0, [], [],
                EnvironmentId: k.EnvironmentId, VersionId: k.VersionId)).ToList(),
            list.Where(k => k.Table == Kind.Operation).Select(k => new OperationRollupRow(k.ProjectId, k.ServiceId, k.Name, k.Bucket, 0, 0, [],
                EnvironmentId: k.EnvironmentId, VersionId: k.VersionId)).ToList(),
            list.Where(k => k.Table == Kind.Issue).Select(k => new IssueRollupRow(k.ProjectId, k.ServiceId, k.Name, k.Bucket, 0,
                k.EnvironmentId, k.VersionId)).ToList(),
            []);
    }
}
