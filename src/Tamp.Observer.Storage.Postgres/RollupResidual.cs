using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The part of a backfill fold the live rollup does not already hold (TOBS-74). The fold is the rollup of every
/// stored event in a span of buckets; the live rows are what admission already counted for the same keys, from the
/// same snapshot. Admission folds each event into the live rollup in the same transaction that stores it, through
/// the same accumulator, so for every key the live row is exactly the fold of the events it counted, and the
/// difference is exactly the fold of the events it never saw. (An accumulator from before TOBS-156 bucketed a skewed
/// agent's events at their own time; the backfill moves those counts to where the events chart today before it
/// subtracts, <see cref="OwnTimeLiveRows"/>.)
/// <list type="bullet">
/// <item>Counts and histogram cells subtract and floor at zero. A live cell can only exceed the fold where the
/// events behind it are gone (raw telemetry is pruned before the rollup) or the payload bytes, which only
/// admission can measure; neither is something the backfill can add back.</item>
/// <item>The latency maximum (TOBS-143) is kept from the fold, not subtracted: a maximum merges by taking the larger,
/// and the fold's is the maximum over every stored event of the bucket, so the twin's row read together with the live
/// one still yields the bucket's true maximum.</item>
/// <item>Rows with nothing left are dropped, so a fully live bucket writes nothing.</item>
/// <item>Sessions pass through unchanged: the session set is a dedup keyed on (fingerprint, session) that keeps the
/// latest time seen, so re-stating a pair the live set already holds never changes a read. (Except a sighting the live
/// set holds at an earlier event time than the restatement, as an evaluator from before TOBS-156 recorded a skewed
/// agent's: the backfill leaves those out, <see cref="OwnTimeLiveRows.Uncounted"/>.)</item>
/// </list>
/// </summary>
internal static class RollupResidual
{
    public static RollupDelta Subtract(RollupDelta fold, RollupDelta live)
    {
        var liveSignals = live.Signals.ToDictionary(r => (r.ProjectId, r.ServiceId, r.Signal, r.BucketStart));
        var liveOps = live.Operations.ToDictionary(r => (r.ProjectId, r.ServiceId, r.Operation, r.BucketStart));
        var liveIssues = live.Issues.ToDictionary(r => (r.ProjectId, r.ServiceId, r.Fingerprint, r.BucketStart));

        var signals = new List<SignalRollupRow>(fold.Signals.Count);
        foreach (var f in fold.Signals)
        {
            if (!liveSignals.TryGetValue((f.ProjectId, f.ServiceId, f.Signal, f.BucketStart), out var l))
            {
                signals.Add(f);
                continue;
            }
            var r = f with
            {
                EventCount = Less(f.EventCount, l.EventCount),
                ErrorCount = Less(f.ErrorCount, l.ErrorCount),
                Bytes = Less(f.Bytes, l.Bytes),
                LatHist = Less(f.LatHist, l.LatHist),
                FreshHist = Less(f.FreshHist, l.FreshHist),
            };
            if (r.EventCount != 0 || r.ErrorCount != 0 || r.Bytes != 0 || Any(r.LatHist) || Any(r.FreshHist))
                signals.Add(r);
        }

        var ops = new List<OperationRollupRow>(fold.Operations.Count);
        foreach (var f in fold.Operations)
        {
            if (!liveOps.TryGetValue((f.ProjectId, f.ServiceId, f.Operation, f.BucketStart), out var l))
            {
                ops.Add(f);
                continue;
            }
            var r = f with
            {
                Count = Less(f.Count, l.Count),
                ErrorCount = Less(f.ErrorCount, l.ErrorCount),
                LatHist = Less(f.LatHist, l.LatHist),
            };
            if (r.Count != 0 || r.ErrorCount != 0 || Any(r.LatHist))
                ops.Add(r);
        }

        var issues = new List<IssueRollupRow>(fold.Issues.Count);
        foreach (var f in fold.Issues)
        {
            if (!liveIssues.TryGetValue((f.ProjectId, f.ServiceId, f.Fingerprint, f.BucketStart), out var l))
                issues.Add(f);
            else if (Less(f.Count, l.Count) is var count and not 0)
                issues.Add(f with { Count = count });
        }

        return new RollupDelta(signals, ops, issues, fold.Sessions);
    }

    private static long Less(long fold, long live) => Math.Max(0, fold - live);

    private static long[] Less(long[] fold, long[] live)
    {
        var result = new long[fold.Length];
        for (var i = 0; i < fold.Length; i++)
            result[i] = Less(fold[i], i < live.Length ? live[i] : 0);
        return result;
    }

    private static bool Any(long[] hist) => Array.Exists(hist, v => v != 0);
}
