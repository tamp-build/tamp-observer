using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The folding every provider uses to serve the ingest-health history (TOBS-33): rollup rows into dense output
/// buckets, per signal, with the wait histograms summed and the longest wait kept.
/// </summary>
public sealed class IngestHealthFolderTests
{
    private const long Min = 60_000_000_000L;

    [Fact]
    public void Folds_rows_into_dense_buckets_per_signal()
    {
        var f = new IngestHealthFolder(new TimeWindow(0, 4 * Min), buckets: 2);
        Assert.Equal(2, f.Buckets);
        Assert.Equal(2 * Min, f.WidthNano);

        var wait = LatencyHistogram.Empty();
        LatencyHistogram.Observe(wait, 1_000_000);
        f.Add("span", 0, count: 3, errors: 1, bytes: 30, wait, admitMaxNano: 1_000_000);
        f.Add("span", Min, count: 2, errors: 0, bytes: 20, wait, admitMaxNano: 5_000_000);
        f.Add("log", Min, count: 4, errors: 2, bytes: 40, admitHist: null, admitMaxNano: 0);
        f.Add("span", 3 * Min, count: 7, errors: 0, bytes: 70, admitHist: null, admitMaxNano: 0);

        var b = f.Build();
        Assert.Equal(2, b.Count);
        Assert.Equal(0, b[0].StartUnixNano);
        Assert.Equal(2 * Min, b[1].StartUnixNano);
        Assert.Equal(5, b[0].CountBySignal["span"]);
        Assert.Equal(4, b[0].CountBySignal["log"]);
        Assert.Equal(3, b[0].ErrorCount);
        Assert.Equal(90, b[0].Bytes);
        Assert.Equal(2, b[0].AdmitHist.Sum());
        Assert.Equal(5_000_000, b[0].AdmitMaxNano);
        Assert.Equal(7, b[1].CountBySignal["span"]);
        Assert.Equal(0, b[1].AdmitHist.Sum());
    }

    [Fact]
    public void Ignores_rows_outside_the_window_and_clamps_the_bucket_count()
    {
        var f = new IngestHealthFolder(new TimeWindow(Min, 2 * Min), buckets: 0);
        Assert.Equal(1, f.Buckets);
        f.Add("span", 0, 9, 0, 0, null, 0);       // before the window
        f.Add("span", 2 * Min, 9, 0, 0, null, 0); // at the exclusive end
        f.Add("span", Min, 1, 0, 0, null, 0);
        var b = Assert.Single(f.Build());
        Assert.Equal(1, b.CountBySignal["span"]);

        Assert.Equal(500, new IngestHealthFolder(new TimeWindow(0, Min), 10_000).Buckets);
    }

    [Fact]
    public async Task A_store_without_a_rollup_read_answers_null()
    {
        IObservabilityStore store = new FakeObservabilityStore();
        Assert.Null(await store.GetIngestHealthSeriesAsync(new TimeWindow(0, Min), 1));
    }
}
