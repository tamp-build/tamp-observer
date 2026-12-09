namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// The rollup's time grid (TOBS-25): every rollup row covers one bucket of <see cref="BucketNanos"/>, starting at a
/// multiple of it, and an event falls in the bucket that starts at <c>t - t % BucketNanos</c>. Reads served from the
/// rollup can only resolve time to this grid, so the tiers that scan raw events key those same reads by it too
/// (TOBS-143), and callers that pick window ends (the Releases rail) put them on it so no bucket straddles an end.
/// </summary>
public static class RollupGrid
{
    /// <summary>The rollup bucket width: 60 seconds, in nanoseconds.</summary>
    public const long BucketNanos = 60_000_000_000L;

    /// <summary>The start of the rollup bucket holding <paramref name="unixNano"/>, as the rollup computes it
    /// (<c>t - t % width</c>, so truncation toward zero, as the evaluator's accumulator does).</summary>
    public static long BucketOf(long unixNano, long bucketNanos = BucketNanos) => unixNano - unixNano % bucketNanos;

    /// <summary>The latest grid point at or before <paramref name="unixNano"/> (a true floor, also for negative times).</summary>
    public static long Floor(long unixNano, long bucketNanos = BucketNanos) =>
        unixNano - ((unixNano % bucketNanos) + bucketNanos) % bucketNanos;

    /// <summary>The earliest grid point at or after <paramref name="unixNano"/>.</summary>
    public static long Ceiling(long unixNano, long bucketNanos = BucketNanos)
    {
        var floor = Floor(unixNano, bucketNanos);
        return floor == unixNano ? floor : floor + bucketNanos;
    }
}
