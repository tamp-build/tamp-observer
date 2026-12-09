using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-155: the one definition of a metric reading every tier serves the latest and series reads with. Points that
/// share the newest instant are combined (a sum adds, a gauge averages), never picked by the order rows arrived in, and
/// an empty bucket is null rather than 0.
/// </summary>
public sealed class MetricReadingsTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private static StoredMetricPoint P(string name, double value, long at, string? kind = MetricKinds.Gauge, Guid? svc = null) =>
        new(name, svc ?? A, value, at, kind);

    [Fact]
    public void A_sum_adds_the_attribute_sets_that_share_the_newest_timestamp()
    {
        var latest = MetricReadings.Latest(
        [
            P("jobs", 3, 100, MetricKinds.Sum), P("jobs", 4, 100, MetricKinds.Sum), P("jobs", 5, 100, MetricKinds.Sum),
            P("jobs", 40, 50, MetricKinds.Sum), // older: not part of the reading
        ]);

        Assert.Equal([new MetricLatest("jobs", A, 12, 100, MetricKinds.Sum, 3)], latest);
    }

    [Fact]
    public void A_gauge_averages_them_and_stays_exact_when_they_agree()
    {
        Assert.Equal(
            new MetricLatest("util", A, 0.5, 100, MetricKinds.Gauge, 3),
            Assert.Single(MetricReadings.Latest([P("util", 0.25, 100), P("util", 0.75, 100), P("util", 0.5, 100)])));
        // The plain sum-then-divide would read 0.10000000000000002 here.
        Assert.Equal(0.1, Assert.Single(MetricReadings.Latest([P("x", 0.1, 1), P("x", 0.1, 1), P("x", 0.1, 1)])).Value);
    }

    [Fact]
    public void The_result_does_not_depend_on_row_order()
    {
        // Floating-point addition is not associative: (0.3 + 0.1) + 0.2 and (0.1 + 0.2) + 0.3 differ in the last bit.
        // The values are added in ascending order, so every tier gets the same double.
        StoredMetricPoint[] rows =
        [
            P("b", 0.3, 9, MetricKinds.Sum), P("b", 0.1, 9, MetricKinds.Sum), P("b", 0.2, 9, MetricKinds.Sum),
            P("g", 0.3, 9), P("g", 0.1, 9), P("g", 0.7, 9), P("g", double.NaN, 9),
        ];
        var expected = MetricReadings.Latest(rows);
        foreach (var order in Permutations(rows.Length).Take(200))
            Assert.Equal(expected, MetricReadings.Latest(order.Select(i => rows[i])));
        Assert.Equal(0.1 + 0.2 + 0.3, expected[0].Value);
    }

    [Fact]
    public void A_non_finite_point_beside_a_finite_one_is_left_out()
    {
        var reading = Assert.Single(MetricReadings.Latest([P("disk", double.NaN, 5), P("disk", 8, 5), P("disk", 1, 4)]));
        Assert.Equal(new MetricLatest("disk", A, 8, 5, MetricKinds.Gauge, 1), reading);
    }

    [Fact]
    public void An_all_non_finite_instant_is_reported_as_sent()
    {
        Assert.True(double.IsNaN(Assert.Single(MetricReadings.Latest([P("x", double.NaN, 5), P("x", 1, 4)])).Value));
        Assert.Equal(double.PositiveInfinity,
            Assert.Single(MetricReadings.Latest([P("x", double.PositiveInfinity, 5), P("x", double.PositiveInfinity, 5)])).Value);
        Assert.True(double.IsNaN(
            Assert.Single(MetricReadings.Latest([P("x", double.PositiveInfinity, 5), P("x", double.NegativeInfinity, 5)])).Value));
        Assert.Equal(2, Assert.Single(MetricReadings.Latest([P("x", double.NaN, 5), P("x", double.NaN, 5)])).Points);
    }

    [Fact]
    public void Mixed_or_unknown_kinds_average()
    {
        // One name sent as both types, or a point stored before the kind was recorded (null): averaged, as a gauge.
        Assert.Equal(
            new MetricLatest("m", A, 3, 1, MetricKinds.Gauge, 2),
            Assert.Single(MetricReadings.Latest([P("m", 2, 1, MetricKinds.Sum), P("m", 4, 1)])));
        Assert.Equal(
            new MetricLatest("m", A, 3, 1, MetricKinds.Gauge, 2),
            Assert.Single(MetricReadings.Latest([P("m", 2, 1, kind: null), P("m", 4, 1, kind: null)])));
    }

    [Fact]
    public void Each_name_and_service_gets_its_own_reading_in_a_fixed_order()
    {
        var latest = MetricReadings.Latest([P("up", 1, 10, svc: B), P("up", 0, 20, svc: A), P("a", 7, 5, svc: B)]);
        Assert.Equal([("a", B, 7.0), ("up", A, 0.0), ("up", B, 1.0)], latest.Select(m => (m.Name, m.ServiceId, m.Value)));
    }

    [Fact]
    public void A_series_bucket_is_the_reading_at_its_newest_instant_and_null_when_empty()
    {
        var series = MetricReadings.Series(
        [
            P("q", 1, 100, MetricKinds.Sum), P("q", 2, 300, MetricKinds.Sum), P("q", 5, 300, MetricKinds.Sum),
            P("q", double.NaN, 400, MetricKinds.Sum), // newest in its bucket, but non-finite: skipped
            P("q", double.PositiveInfinity, 700, MetricKinds.Sum), // the only point of its bucket: empty
            P("q", 0, 1_500, MetricKinds.Sum), // a real zero, distinct from no data
        ], new TimeWindow(0, 2_000), buckets: 4);

        Assert.Equal([0L, 500, 1_000, 1_500], series.Select(b => b.StartUnixNano));
        Assert.Equal([7.0, null, null, 0.0], series.Select(b => b.Value));
    }

    [Fact]
    public void Combining_nothing_is_an_error()
    {
        Assert.Throws<ArgumentException>(() => MetricReadings.Combine([]));
    }

    // Heap's algorithm over indices, lazily, so the test can stop after enough distinct orders.
    private static IEnumerable<int[]> Permutations(int n)
    {
        var a = Enumerable.Range(0, n).ToArray();
        var c = new int[n];
        yield return [.. a];
        var i = 0;
        while (i < n)
        {
            if (c[i] < i)
            {
                var j = i % 2 == 0 ? 0 : c[i];
                (a[j], a[i]) = (a[i], a[j]);
                yield return [.. a];
                c[i]++;
                i = 0;
            }
            else
            {
                c[i] = 0;
                i++;
            }
        }
    }
}
