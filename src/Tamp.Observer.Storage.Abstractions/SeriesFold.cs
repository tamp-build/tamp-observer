using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// The one fold every tier applies to serve a series from rollup-shaped rows (TOBS-165): per rollup bucket a count, an
/// error count, a latency histogram (<see cref="LatencyHistogram"/> layout), the longest duration folded into it and,
/// for the signal rollup, the bytes; folded into <see cref="Buckets"/> equal output buckets over a window. Each output
/// bucket's p95 is the histogram estimate bounded by its maximum (TOBS-143), and so is the p95 over the whole window.
/// <para>Postgres and ClickHouse hand it their rollup rows, DuckDB its rollup rows or the raw spans it bands into the
/// same histogram (TOBS-159). One fold rather than a copy per tier, so the arithmetic the parity suites compare to the
/// nanosecond cannot drift between tiers. Pure, so it is unit tested without a database.</para>
/// </summary>
public sealed class SeriesFold
{
    /// <summary>The most output buckets a series read returns.</summary>
    public const int MaxBuckets = 500;

    private readonly long _start;
    private readonly long[] _counts;
    private readonly long[] _errors;
    private readonly long[] _bytes;
    private readonly long[][] _latency;
    private readonly long[] _max;

    /// <summary>A fold of <paramref name="buckets"/> (clamped to 1..<see cref="MaxBuckets"/>) equal buckets over
    /// <paramref name="window"/>.</summary>
    public SeriesFold(TimeWindow window, int buckets)
    {
        Buckets = Math.Clamp(buckets, 1, MaxBuckets);
        _start = window.StartUnixNano;
        WidthNano = Math.Max(1, (window.EndUnixNano - window.StartUnixNano) / Buckets);
        _counts = new long[Buckets];
        _errors = new long[Buckets];
        _bytes = new long[Buckets];
        _latency = new long[Buckets][];
        for (var i = 0; i < Buckets; i++) _latency[i] = LatencyHistogram.Empty();
        _max = new long[Buckets];
    }

    /// <summary>The number of output buckets.</summary>
    public int Buckets { get; }

    /// <summary>Each output bucket's width: the window split evenly, at least 1ns; the remainder goes to the last.</summary>
    public long WidthNano { get; }

    /// <summary>Every count folded in.</summary>
    public long Total { get; private set; }

    /// <summary>Every error folded in.</summary>
    public long TotalErrors { get; private set; }

    /// <summary>The output bucket a time falls in: <c>floor((t - start) / width)</c>, clamped to the buckets, so a row
    /// past the last even boundary folds into the last bucket.</summary>
    public int IndexOf(long unixNano) => (int)Math.Clamp((unixNano - _start) / WidthNano, 0, Buckets - 1);

    /// <summary>Fold one rollup row, by the start of its rollup bucket.</summary>
    public void Add(long bucketStartUnixNano, long count, long errors, IReadOnlyList<long> histogram, long maxNano, long bytes = 0) =>
        AddAt(IndexOf(bucketStartUnixNano), count, errors, histogram, maxNano, bytes);

    /// <summary>Fold one rollup row into output bucket <paramref name="index"/> (clamped to the buckets).</summary>
    public void AddAt(int index, long count, long errors, IReadOnlyList<long> histogram, long maxNano, long bytes = 0)
    {
        var b = Math.Clamp(index, 0, Buckets - 1);
        Count(b, count, errors, maxNano, bytes);
        LatencyHistogram.AddInto(_latency[b], histogram);
    }

    /// <summary>Fold <paramref name="count"/> durations that all lie in histogram band <paramref name="band"/> into
    /// output bucket <paramref name="index"/> (both clamped): the shape a reader that bands raw durations itself hands
    /// over (DuckDB, TOBS-159).</summary>
    public void AddBand(int index, int band, long count, long errors, long maxNano)
    {
        var b = Math.Clamp(index, 0, Buckets - 1);
        Count(b, count, errors, maxNano, 0);
        _latency[b][Math.Clamp(band, 0, LatencyHistogram.Buckets - 1)] += count;
    }

    private void Count(int b, long count, long errors, long maxNano, long bytes)
    {
        _counts[b] += count;
        _errors[b] += errors;
        _bytes[b] += bytes;
        _max[b] = Math.Max(_max[b], maxNano);
        Total += count;
        TotalErrors += errors;
    }

    /// <summary>The dense series: every output bucket, from the window's start, with its count, errors, p95 estimate
    /// and bytes.</summary>
    public IReadOnlyList<SeriesBucket> Series()
    {
        var series = new List<SeriesBucket>(Buckets);
        for (var i = 0; i < Buckets; i++)
            series.Add(new SeriesBucket(
                _start + i * WidthNano, _counts[i], _errors[i],
                (long)LatencyHistogram.Percentile(_latency[i], 0.95, _max[i]), _bytes[i]));
        return series;
    }

    /// <summary>The p95 estimate over the whole window: every bucket's histogram summed, bounded by the largest
    /// maximum.</summary>
    public long OverallP95()
    {
        var all = LatencyHistogram.Empty();
        foreach (var h in _latency) LatencyHistogram.AddInto(all, h);
        return (long)LatencyHistogram.Percentile(all, 0.95, _max.Max());
    }
}

/// <summary>
/// The operation series fold every tier shares (TOBS-165): one <see cref="SeriesFold"/> per operation over the same
/// window and buckets, then the top operations by <see cref="OperationStat.Rank{T}"/> within
/// <see cref="OperationStat.Limit"/>, each with its totals, overall p95 and dense series.
/// </summary>
public sealed class OperationSeriesFold(TimeWindow window, int buckets)
{
    private readonly Dictionary<string, SeriesFold> _operations = new(StringComparer.Ordinal);

    /// <summary>The fold of one operation, started on first use.</summary>
    public SeriesFold Of(string operation)
    {
        if (!_operations.TryGetValue(operation, out var fold))
            _operations[operation] = fold = new SeriesFold(window, buckets);
        return fold;
    }

    /// <summary>Fold one (operation, rollup bucket) row.</summary>
    public void Add(string operation, long bucketStartUnixNano, long count, long errors, IReadOnlyList<long> histogram, long maxNano) =>
        Of(operation).Add(bucketStartUnixNano, count, errors, histogram, maxNano);

    /// <summary>The top <paramref name="limit"/> operations by calls (ties by name, ordinally).</summary>
    public IReadOnlyList<OperationSeries> Top(int limit) =>
        OperationStat.Rank(_operations, kv => kv.Key, kv => kv.Value.Total)
            .Take(OperationStat.Limit(limit))
            .Select(kv => new OperationSeries(kv.Key, kv.Value.Total, kv.Value.TotalErrors, kv.Value.OverallP95(), kv.Value.Series()))
            .ToList();
}
