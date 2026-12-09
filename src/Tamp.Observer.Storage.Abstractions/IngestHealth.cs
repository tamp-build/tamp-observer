using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// One instance-wide bucket of the ingest-health history (TOBS-33): events per signal, errors and bytes, plus the
/// summed raw-bucket wait histogram (received to admitted) and the longest single wait seen in the bucket. Summed
/// across every project and service, because the Storage and health page describes the shared pipeline.
/// <see cref="AdmitHist"/> is a <see cref="LatencyHistogram"/> layout; all zeros means no wait was recorded for
/// the bucket (no events, or rows written before the wait was measured), which is "unknown", not "zero wait".
/// </summary>
public sealed record IngestHealthBucket(
    long StartUnixNano,
    IReadOnlyDictionary<string, long> CountBySignal,
    long ErrorCount,
    long Bytes,
    long[] AdmitHist,
    long AdmitMaxNano);

/// <summary>
/// Folds per-rollup-bucket signal rows into a fixed number of dense output buckets over a window (TOBS-33).
/// Pure, so every provider that serves <see cref="IObservabilityStore.GetIngestHealthSeriesAsync"/> folds the same
/// way and the folding is unit tested without a database. Rows outside the window are ignored.
/// </summary>
public sealed class IngestHealthFolder
{
    private readonly TimeWindow _window;
    private readonly long _width;
    private readonly Dictionary<string, long>[] _counts;
    private readonly long[] _errors;
    private readonly long[] _bytes;
    private readonly long[][] _admit;
    private readonly long[] _admitMax;

    public IngestHealthFolder(TimeWindow window, int buckets)
    {
        Buckets = Math.Clamp(buckets, 1, 500);
        _window = window;
        _width = Math.Max(1, (window.EndUnixNano - window.StartUnixNano) / Buckets);
        _counts = new Dictionary<string, long>[Buckets];
        _errors = new long[Buckets];
        _bytes = new long[Buckets];
        _admit = new long[Buckets][];
        _admitMax = new long[Buckets];
        for (var i = 0; i < Buckets; i++)
        {
            _counts[i] = new Dictionary<string, long>(StringComparer.Ordinal);
            _admit[i] = LatencyHistogram.Empty();
        }
    }

    /// <summary>The number of output buckets (clamped to 1..500).</summary>
    public int Buckets { get; }

    /// <summary>The width of one output bucket in nanoseconds.</summary>
    public long WidthNano => _width;

    /// <summary>Fold one rollup row in. A null admit histogram (a row written before the wait was measured)
    /// contributes counts but no wait samples.</summary>
    public void Add(string signal, long bucketStart, long count, long errors, long bytes, IReadOnlyList<long>? admitHist, long admitMaxNano)
    {
        if (bucketStart < _window.StartUnixNano || bucketStart >= _window.EndUnixNano)
            return;
        var b = (int)Math.Min(Buckets - 1, (bucketStart - _window.StartUnixNano) / _width);
        _counts[b][signal] = _counts[b].GetValueOrDefault(signal) + count;
        _errors[b] += errors;
        _bytes[b] += bytes;
        if (admitHist is not null)
            LatencyHistogram.AddInto(_admit[b], admitHist);
        _admitMax[b] = Math.Max(_admitMax[b], admitMaxNano);
    }

    /// <summary>The dense output, one bucket per slot, oldest first.</summary>
    public IReadOnlyList<IngestHealthBucket> Build()
    {
        var list = new List<IngestHealthBucket>(Buckets);
        for (var i = 0; i < Buckets; i++)
            list.Add(new IngestHealthBucket(
                _window.StartUnixNano + i * _width, _counts[i], _errors[i], _bytes[i], _admit[i], _admitMax[i]));
        return list;
    }
}
