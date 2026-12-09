using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The backfill's reconcile across the rollup's Environment and Version dimensions (TOBS-161). The live rollup rows an
/// evaluator wrote before the rollup carried them hold every event of their (project, service, name, bucket) under the
/// unknown Environment and Version, while the backfill's fold keys each event under its own. Reconciled key by key,
/// the fold would find no live count at its keys for such an event and write it to the twin a second time.
/// <para>So the backfill reconciles with the dimensions taken out (<see cref="Coarse"/>): the fold and the live rows
/// (with the counts <see cref="OwnTimeLiveRows"/> moves in) are each summed over Environment and Version, and
/// <see cref="RollupResidual"/> runs on those sums exactly as before the dimensions existed. What is left is then handed
/// back to the fold's own keys (<see cref="Split"/>): each key takes first what its own live row does not already hold (exact on a bucket the live
/// rollup counted with the dimensions, where every key either is or is not counted), and only then, should any remain,
/// the rest of what it folded. A bucket counted under the unknown dimensions holds its events once in the total, but
/// which Environment the remainder is restated under can then only be a choice, in key order.</para>
/// </summary>
internal static class RollupKeySplit
{
    /// <summary>The delta with the Environment and Version taken out of every key and its rows summed per key, as one
    /// fold of all their events would build it (<see cref="OwnTimeLiveRows.Sum"/>).</summary>
    public static RollupDelta Coarse(RollupDelta delta) => OwnTimeLiveRows.Sum([new RollupDelta(
        [.. delta.Signals.Select(r => r with { EnvironmentId = RollupDimensions.Unknown, VersionId = RollupDimensions.Unknown })],
        [.. delta.Operations.Select(r => r with { EnvironmentId = RollupDimensions.Unknown, VersionId = RollupDimensions.Unknown })],
        [.. delta.Issues.Select(r => r with { EnvironmentId = RollupDimensions.Unknown, VersionId = RollupDimensions.Unknown })],
        [.. delta.Sessions.Select(r => r with { EnvironmentId = RollupDimensions.Unknown, VersionId = RollupDimensions.Unknown })])]);

    /// <summary>A key with its Environment and Version taken out.</summary>
    public static OwnTimeLiveRows.Key Coarse(OwnTimeLiveRows.Key key) =>
        key with { EnvironmentId = RollupDimensions.Unknown, VersionId = RollupDimensions.Unknown };

    /// <summary>
    /// The coarse residual <paramref name="residual"/> handed back to the keys of <paramref name="fold"/> (the fold of
    /// the same events, with its dimensions), field by field. A key takes first what it folded beyond its own row in
    /// <paramref name="live"/>, then, should the residual still hold more (it cannot when the live rows only ever
    /// counted events the fold holds), what else it folded, never more than that. Keys go in a fixed order, so a run
    /// is reproducible. Payload bytes are not reconciled (a fold measures none) and stay 0; the latency maximum is the
    /// fold's own for the key, and the sessions are the fold's, both as <see cref="RollupResidual"/> keeps them.
    /// </summary>
    public static RollupDelta Split(RollupDelta residual, RollupDelta fold, RollupDelta live)
    {
        var remaining = OwnTimeLiveRows.Rows(residual).ToDictionary(r => r.Key, r => (long[])r.Values.Clone());
        var liveRows = OwnTimeLiveRows.Rows(live).ToDictionary(r => r.Key, r => r.Values);
        var folded = OwnTimeLiveRows.Rows(fold)
            .OrderBy(r => r.Key.Table).ThenBy(r => r.Key.ProjectId).ThenBy(r => r.Key.ServiceId)
            .ThenBy(r => r.Key.Name, StringComparer.Ordinal).ThenBy(r => r.Key.Bucket)
            .ThenBy(r => r.Key.EnvironmentId).ThenBy(r => r.Key.VersionId)
            .ToList();

        var taken = new Dictionary<OwnTimeLiveRows.Key, long[]>();
        // First what each key's own live row lacks, then (only if anything is left) the rest of what it folded.
        foreach (var firstPass in new[] { true, false })
        foreach (var (key, values) in folded)
        {
            if (!remaining.TryGetValue(Coarse(key), out var left))
                continue;
            var have = taken.TryGetValue(key, out var t) ? t : taken[key] = new long[values.Length];
            var counted = liveRows.GetValueOrDefault(key);
            for (var i = 0; i < values.Length; i++)
            {
                var cap = firstPass
                    ? Math.Max(0, values[i] - (counted is not null && i < counted.Length ? counted[i] : 0))
                    : values[i] - have[i];
                var take = Math.Min(Math.Max(0, cap), left[i]);
                have[i] += take;
                left[i] -= take;
            }
        }

        var signals = new List<SignalRollupRow>();
        foreach (var r in fold.Signals)
        {
            if (Take(taken, OwnTimeLiveRows.SignalKey(r)) is not { } v)
                continue;
            signals.Add(r with
            {
                EventCount = v[0], ErrorCount = v[1], Bytes = 0,
                LatHist = v[2..(2 + N)], FreshHist = v[(2 + N)..(2 + 2 * N)],
            });
        }
        var ops = new List<OperationRollupRow>();
        foreach (var r in fold.Operations)
        {
            if (Take(taken, OwnTimeLiveRows.OperationKey(r)) is { } v)
                ops.Add(r with { Count = v[0], ErrorCount = v[1], LatHist = v[2..(2 + N)] });
        }
        var issues = new List<IssueRollupRow>();
        foreach (var r in fold.Issues)
        {
            if (Take(taken, OwnTimeLiveRows.IssueKey(r)) is { } v)
                issues.Add(r with { Count = v[0] });
        }
        return new RollupDelta(signals, ops, issues, fold.Sessions);
    }

    private const int N = Tamp.Observer.Domain.LatencyHistogram.Buckets;

    // What a key took, once (a fold names each key once), or null when it took nothing.
    private static long[]? Take(Dictionary<OwnTimeLiveRows.Key, long[]> taken, OwnTimeLiveRows.Key key) =>
        taken.Remove(key, out var v) && Array.Exists(v, x => x != 0) ? v : null;
}
