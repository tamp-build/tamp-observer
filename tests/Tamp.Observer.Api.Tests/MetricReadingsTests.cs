using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-155, TOBS-158: the one definition of a metric reading every tier serves the latest and series reads with. The
/// latest point of every live series (instance and attribute set) is combined (a sum adds, a gauge averages), never
/// picked by the order rows arrived in or by which instance reported last, a series that stopped reporting drops out
/// after the staleness interval, and an empty bucket is null rather than 0.
/// </summary>
public sealed class MetricReadingsTests
{
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private static readonly long Minute = (long)TimeSpan.FromMinutes(1).TotalNanoseconds;

    private static StoredMetricPoint P(
        string name, double value, long at, string? kind = MetricKinds.Gauge, Guid? svc = null, string series = "") =>
        new(name, svc ?? A, value, at, kind, series);

    private static StoredMetricPoint Sum(string series, double value, long at, Guid? svc = null) =>
        P("jobs", value, at, MetricKinds.Sum, svc, series);

    [Fact]
    public void A_sum_adds_the_attribute_sets_that_share_the_newest_timestamp()
    {
        var latest = MetricReadings.Latest(
        [
            Sum("a", 3, 100), Sum("b", 4, 100), Sum("c", 5, 100),
            Sum("a", 40, 50), // an older point of a series: not part of the reading
        ]);

        Assert.Equal([new MetricLatest("jobs", A, 12, 100, MetricKinds.Sum, 3)], latest);
    }

    [Fact]
    public void A_gauge_averages_them_and_stays_exact_when_they_agree()
    {
        Assert.Equal(
            new MetricLatest("util", A, 0.5, 100, MetricKinds.Gauge, 3),
            Assert.Single(MetricReadings.Latest(
                [P("util", 0.25, 100, series: "a"), P("util", 0.75, 100, series: "b"), P("util", 0.5, 100, series: "c")])));
        // The plain sum-then-divide would read 0.10000000000000002 here.
        Assert.Equal(0.1, Assert.Single(MetricReadings.Latest(
            [P("x", 0.1, 1, series: "a"), P("x", 0.1, 1, series: "b"), P("x", 0.1, 1, series: "c")])).Value);
    }

    [Fact]
    public void The_result_does_not_depend_on_row_order()
    {
        // Floating-point addition is not associative: (0.3 + 0.1) + 0.2 and (0.1 + 0.2) + 0.3 differ in the last bit.
        // The values are added in ascending order, so every tier gets the same double.
        StoredMetricPoint[] rows =
        [
            P("b", 0.3, 9, MetricKinds.Sum, series: "1"), P("b", 0.1, 9, MetricKinds.Sum, series: "2"),
            P("b", 0.2, 9, MetricKinds.Sum, series: "3"),
            P("g", 0.3, 9, series: "1"), P("g", 0.1, 8, series: "2"), P("g", 0.7, 9, series: "3"), P("g", double.NaN, 9, series: "4"),
            P("g", 0.9, 8, series: "4"), P("b", 5, 8, MetricKinds.Sum, series: "1"),
        ];
        var expected = MetricReadings.Latest(rows);
        foreach (var order in Permutations(rows.Length).Take(200))
            Assert.Equal(expected, MetricReadings.Latest(order.Select(i => rows[i])));
        Assert.Equal(0.1 + 0.2 + 0.3, expected[0].Value);
    }

    [Fact]
    public void A_non_finite_point_beside_a_finite_one_is_left_out()
    {
        var reading = Assert.Single(MetricReadings.Latest(
            [P("disk", double.NaN, 5, series: "a"), P("disk", 8, 5, series: "b"), P("disk", 1, 4, series: "b")]));
        Assert.Equal(new MetricLatest("disk", A, 8, 5, MetricKinds.Gauge, 1), reading);
    }

    [Fact]
    public void An_all_non_finite_instant_is_reported_as_sent()
    {
        Assert.True(double.IsNaN(Assert.Single(MetricReadings.Latest([P("x", double.NaN, 5), P("x", 1, 4)])).Value));
        Assert.Equal(double.PositiveInfinity, Assert.Single(MetricReadings.Latest(
            [P("x", double.PositiveInfinity, 5, series: "a"), P("x", double.PositiveInfinity, 5, series: "b")])).Value);
        Assert.True(double.IsNaN(Assert.Single(MetricReadings.Latest(
            [P("x", double.PositiveInfinity, 5, series: "a"), P("x", double.NegativeInfinity, 5, series: "b")])).Value));
        Assert.Equal(2, Assert.Single(MetricReadings.Latest(
            [P("x", double.NaN, 5, series: "a"), P("x", double.NaN, 5, series: "b")])).Points);
    }

    [Fact]
    public void Mixed_or_unknown_kinds_average()
    {
        // One name sent as both types, or a point stored before the kind was recorded (null): averaged, as a gauge.
        Assert.Equal(
            new MetricLatest("m", A, 3, 1, MetricKinds.Gauge, 2),
            Assert.Single(MetricReadings.Latest([P("m", 2, 1, MetricKinds.Sum, series: "a"), P("m", 4, 1, series: "b")])));
        Assert.Equal(
            new MetricLatest("m", A, 3, 1, MetricKinds.Gauge, 2),
            Assert.Single(MetricReadings.Latest([P("m", 2, 1, kind: null, series: "a"), P("m", 4, 1, kind: null, series: "b")])));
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
        // Buckets ten minutes wide, so a series is never carried from one bucket into a later one here.
        var series = MetricReadings.Series(
        [
            Sum("a", 1, 1 * Minute), Sum("a", 2, 3 * Minute), Sum("b", 5, 3 * Minute),
            Sum("b", double.NaN, 4 * Minute), // newest in its bucket, but non-finite: skipped
            Sum("a", double.PositiveInfinity, 17 * Minute), // the only point of its bucket: empty
            Sum("a", 0, 35 * Minute), // a real zero, distinct from no data
        ], new TimeWindow(0, 40 * Minute), buckets: 4);

        Assert.Equal([0L, 10 * Minute, 20 * Minute, 30 * Minute], series.Select(b => b.StartUnixNano));
        Assert.Equal([7.0, null, null, 0.0], series.Select(b => b.Value));
    }

    [Fact]
    public void Instances_that_report_at_different_times_all_count()
    {
        // TOBS-158: two instances' cumulative counters, collected half a minute apart. The reading used to be the
        // newest instance alone (20); every series live at the newest point counts. A gauge averages the same way.
        var latest = MetricReadings.Latest(
        [
            Sum("instance-1", 4, 0), Sum("instance-1", 10, Minute), Sum("instance-2", 20, Minute + Minute / 2),
            P("mem", 100, Minute, series: "instance-1"), P("mem", 300, Minute + Minute / 2, series: "instance-2"),
        ]);

        Assert.Equal(
            [
                new MetricLatest("jobs", A, 30, Minute + Minute / 2, MetricKinds.Sum, 2),
                new MetricLatest("mem", A, 200, Minute + Minute / 2, MetricKinds.Gauge, 2),
            ],
            latest);
    }

    [Fact]
    public void A_series_that_stopped_reporting_drops_out_after_the_staleness_interval()
    {
        var stale = MetricReadings.StalenessNano;
        Assert.Equal(5 * Minute, stale);
        // Exactly the interval old: still live. One nanosecond more: an instance that went away, left out.
        Assert.Equal(120.0, Assert.Single(MetricReadings.Latest([Sum("gone", 100, 0), Sum("live", 20, stale)])).Value);
        var reading = Assert.Single(MetricReadings.Latest([Sum("gone", 100, 0), Sum("live", 20, stale + 1)]));
        Assert.Equal((20.0, 1), (reading.Value, reading.Points));
    }

    [Fact]
    public void A_point_stored_twice_in_one_series_counts_once()
    {
        // The same export admitted twice: two identical rows of one series. A counter must not read double.
        var reading = Assert.Single(MetricReadings.Latest([Sum("a", 7, 10), Sum("a", 7, 10), Sum("b", 1, 10)]));
        Assert.Equal((8.0, 2), (reading.Value, reading.Points));
        Assert.Equal([8.0], MetricReadings.Series([Sum("a", 7, 10), Sum("a", 7, 10), Sum("b", 1, 10)], new TimeWindow(0, 20), 1)
            .Select(b => b.Value));
    }

    [Fact]
    public void Each_service_keeps_its_own_latest_reading()
    {
        // TOBS-158: services are read separately; B reporting later does not hide A.
        var latest = MetricReadings.Latest([Sum("i", 3, 0, svc: A), Sum("i", 9, Minute, svc: B)]);
        Assert.Equal([(A, 3.0), (B, 9.0)], latest.Select(m => (m.ServiceId, m.Value)));
    }

    [Fact]
    public void A_series_without_a_service_combines_every_service_live_in_the_bucket()
    {
        // TOBS-158: a bucket used to read whichever service reported last in it (here B's 5).
        var series = MetricReadings.Series(
            [Sum("i", 30, 1 * Minute, svc: A), Sum("i", 5, 2 * Minute, svc: B)], new TimeWindow(0, 10 * Minute), buckets: 1);
        Assert.Equal([35.0], series.Select(b => b.Value));
    }

    [Fact]
    public void A_bucket_carries_live_series_from_before_it_and_leaves_stale_ones_out()
    {
        // One-minute buckets; instance-1 exports at 0:30 and 2:30, instance-2 at 1:10 and 3:10, and instance-1 stops.
        // A point from before the window carries instance-3 into the first bucket only, as a store passes the
        // staleness interval before the window for exactly this. No bucket is filled by carrying alone: one with no
        // point of its own is still null.
        var half = Minute / 2;
        var series = MetricReadings.Series(
        [
            Sum("instance-3", 1_000, -4 * Minute - half), // five minutes before the first reading at 0:30: live there only
            Sum("instance-1", 10, half), Sum("instance-2", 100, Minute + Minute / 6),
            Sum("instance-1", 11, 2 * Minute + half), Sum("instance-2", 101, 3 * Minute + Minute / 6),
            Sum("instance-2", 102, 8 * Minute),
        ], new TimeWindow(0, 10 * Minute), buckets: 10);

        Assert.Equal(
            [1_010.0, 110, 111, 112, null, null, null, null, 102, null],
            series.Select(b => b.Value));
    }

    [Fact]
    public void A_series_key_ignores_attribute_order_and_cannot_be_confused()
    {
        var env = Guid.NewGuid().ToString();
        Assert.Equal(
            MetricReadings.SeriesKey(env, "i", [new("a", "1"), new("b", "2")]),
            MetricReadings.SeriesKey(env, "i", [new("b", "2"), new("a", "1")]));
        string[] keys =
        [
            MetricReadings.SeriesKey(env, "i", [new("a", "1"), new("b", "2")]),
            MetricReadings.SeriesKey(env, "i", [new("a", "1,b"), new("2", "")]),
            MetricReadings.SeriesKey(env, "i", [new("a", "1")]),
            MetricReadings.SeriesKey(env, "j", [new("a", "1")]),
            MetricReadings.SeriesKey(null, "i", [new("a", "1")]),
            MetricReadings.SeriesKey(env, "i", null),
            MetricReadings.SeriesKey(env, null, null),
        ];
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Equal(MetricReadings.SeriesKey(env, "i", null), MetricReadings.SeriesKey(env, "i", []));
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
