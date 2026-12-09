using Google.Protobuf;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Metrics.V1;
using OpenTelemetry.Proto.Resource.V1;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// Unit tests for OTLP metric gauge/sum data-point parsing (TOBS-43). Payloads are built with the official OTLP types
/// (vendored opentelemetry-proto), with the instrumentation scope filled in as every SDK does, so a field our trimmed
/// schema numbers wrongly cannot round-trip through its own mistake (TOBS-138). Fast lane.
/// </summary>
public sealed class OtlpMetricsParseTests
{
    private static readonly InstrumentationScope Scope = new()
    {
        Name = "Sample.Meter",
        Version = "1.2.3",
        Attributes = { new KeyValue { Key = "scope.attr", Value = new AnyValue { StringValue = "x" } } },
    };

    private static byte[] Payload(params Metric[] metrics)
    {
        var rm = new ResourceMetrics { Resource = new Resource() };
        rm.Resource.Attributes.Add(new KeyValue { Key = "tamp.project.key", Value = new AnyValue { StringValue = "p" } });
        var sm = new ScopeMetrics { Scope = Scope, SchemaUrl = "https://opentelemetry.io/schemas/1.26.0" };
        sm.Metrics.AddRange(metrics);
        rm.ScopeMetrics.Add(sm);
        return new MetricsData { ResourceMetrics = { rm } }.ToByteArray();
    }

    private static Metric GaugeMetric(string name, params NumberDataPoint[] points)
    {
        var m = new Metric { Name = name, Description = "d", Unit = "1", Gauge = new Gauge() };
        m.Gauge.DataPoints.AddRange(points);
        return m;
    }

    private static NumberDataPoint Point(ulong time, double? asDouble = null, long? asInt = null)
    {
        var dp = new NumberDataPoint { StartTimeUnixNano = time - 1, TimeUnixNano = time };
        if (asInt is long i) dp.AsInt = i; else dp.AsDouble = asDouble ?? 0;
        return dp;
    }

    [Fact]
    public void Parses_gauge_double_and_int_points()
    {
        var parsed = OtlpParser.Parse("metrics",
            Payload(GaugeMetric("sample.active_count", Point(1000, asDouble: 42.0)), GaugeMetric("up", Point(2000, asInt: 1))));

        Assert.Single(parsed);
        var pts = parsed[0].Metrics;
        Assert.Equal(2, pts.Count);

        var players = Assert.Single(pts, p => p.Name == "sample.active_count");
        Assert.Equal(42.0, players.Value);
        Assert.Equal(1000, players.TimeUnixNano);

        var up = Assert.Single(pts, p => p.Name == "up");
        Assert.Equal(1.0, up.Value); // int point widened to double
        Assert.Equal(2000, up.TimeUnixNano);
    }

    [Fact]
    public void Resource_attributes_still_parse_for_admit()
    {
        var parsed = OtlpParser.Parse("metrics", Payload(GaugeMetric("m", Point(1, asDouble: 1.0))));
        Assert.Equal("p", parsed[0].Attributes.Get("tamp.project.key"));
    }

    [Fact]
    public void The_instrumentation_scope_is_not_read_as_a_metric()
    {
        // TOBS-138: ScopeMetrics.scope is field 1 and metrics field 2. Read the other way round, the scope parsed as a
        // metric named after it with no data, and the real metrics were never seen.
        var parsed = OtlpParser.Parse("metrics", Payload(GaugeMetric("queue.depth", Point(5, asDouble: 3.0))));

        var only = Assert.Single(parsed[0].Metrics);
        Assert.Equal("queue.depth", only.Name);
        Assert.DoesNotContain(parsed[0].Metrics, p => p.Name == Scope.Name);
    }

    [Fact]
    public void Sum_data_points_are_parsed()
    {
        var m = new Metric
        {
            Name = "requests",
            Sum = new Sum { AggregationTemporality = AggregationTemporality.Cumulative, IsMonotonic = true },
        };
        m.Sum.DataPoints.Add(Point(5, asInt: 7));
        m.Sum.DataPoints.Add(Point(6, asDouble: 7.5));
        m.Sum.DataPoints[1].Attributes.Add(new KeyValue { Key = "route", Value = new AnyValue { StringValue = "/x" } });

        var parsed = OtlpParser.Parse("metrics", Payload(m));

        Assert.Equal([("requests", 5L, 7.0), ("requests", 6L, 7.5)], parsed[0].Metrics.Select(p => (p.Name, p.TimeUnixNano, p.Value)));
        Assert.Equal("/x", parsed[0].Metrics[1].Attributes["route"]);
    }

    [Fact]
    public void Each_point_records_whether_it_came_from_a_gauge_or_a_sum()
    {
        // TOBS-155: the reads add a sum's tied attribute sets and average a gauge's, so the kind must survive parsing.
        var sum = new Metric { Name = "requests", Sum = new Sum { IsMonotonic = true } };
        sum.Sum.DataPoints.Add(Point(5, asInt: 7));

        var parsed = OtlpParser.Parse("metrics", Payload(sum, GaugeMetric("up", Point(5, asInt: 1))));

        Assert.Equal(
            [("requests", MetricKinds.Sum), ("up", MetricKinds.Gauge)],
            parsed[0].Metrics.Select(p => (p.Name, p.Kind)));
    }

    [Fact]
    public void Points_flagged_as_holding_no_recorded_value_are_dropped()
    {
        // TOBS-155: FLAG_NO_RECORDED_VALUE (DataPointFlags bit 0) marks a point with no value, e.g. a series that went
        // stale. Its value field is unset, which parses as 0: stored, that 0 would read as a real, newest reading. The
        // payload is built with the official types, so the flag sits at the official field number.
        var stale = Point(20, asDouble: 0);
        stale.Flags = (uint)DataPointFlags.NoRecordedValueMask;
        var otherBit = Point(30, asDouble: 4); // a bit the spec reserves: not "no value", so the point is kept
        otherBit.Flags = 2;
        var sum = new Metric { Name = "requests", Sum = new Sum() };
        var staleSum = Point(20, asInt: 0);
        staleSum.Flags = (uint)DataPointFlags.NoRecordedValueMask;
        sum.Sum.DataPoints.Add(staleSum);
        sum.Sum.DataPoints.Add(Point(10, asInt: 3));

        var parsed = OtlpParser.Parse("metrics",
            Payload(GaugeMetric("conn.open", Point(10, asDouble: 5), stale, otherBit), sum));

        Assert.Equal(
            [("conn.open", 10L, 5.0), ("conn.open", 30L, 4.0), ("requests", 10L, 3.0)],
            parsed[0].Metrics.Select(p => (p.Name, p.TimeUnixNano, p.Value)));
    }

    [Fact]
    public void Points_that_set_no_value_are_dropped_but_an_explicit_zero_is_kept()
    {
        // TOBS-158: a point with neither as_double nor as_int set carries no value even without the flag, and used to
        // parse as 0. The oneof keeps presence on the wire, so a 0 that was really sent still arrives.
        var none = new NumberDataPoint { StartTimeUnixNano = 19, TimeUnixNano = 20 };
        var noneSum = new NumberDataPoint { StartTimeUnixNano = 19, TimeUnixNano = 20 };
        var sum = new Metric { Name = "requests", Sum = new Sum() };
        sum.Sum.DataPoints.Add(Point(10, asInt: 3));
        sum.Sum.DataPoints.Add(noneSum);
        sum.Sum.DataPoints.Add(Point(30, asInt: 0));

        var parsed = OtlpParser.Parse("metrics",
            Payload(GaugeMetric("conn.open", Point(10, asDouble: 5), none, Point(30, asDouble: 0)), sum));

        Assert.Equal(
            [("conn.open", 10L, 5.0), ("conn.open", 30L, 0.0), ("requests", 10L, 3.0), ("requests", 30L, 0.0)],
            parsed[0].Metrics.Select(p => (p.Name, p.TimeUnixNano, p.Value)));
    }

    [Fact]
    public void Histograms_and_summaries_are_dropped_without_disturbing_their_neighbours()
    {
        // Histogram (9), ExponentialHistogram (10) and Summary (11) are deferred (TOBS-43): the trimmed schema declares
        // them only for the quarantine redaction (TOBS-191), so they yield nothing, while the gauge beside them is
        // unaffected.
        var histogram = new Metric
        {
            Name = "latency",
            Histogram = new Histogram
            {
                AggregationTemporality = AggregationTemporality.Delta,
                DataPoints =
                {
                    new HistogramDataPoint
                    {
                        TimeUnixNano = 10, Count = 2, Sum = 30, BucketCounts = { 1, 1 }, ExplicitBounds = { 10 },
                        Min = 5, Max = 25,
                    },
                },
            },
        };
        var exponential = new Metric
        {
            Name = "latency.exp",
            ExponentialHistogram = new ExponentialHistogram
            {
                DataPoints =
                {
                    new ExponentialHistogramDataPoint
                    {
                        TimeUnixNano = 11, Count = 1, Scale = 3,
                        Positive = new ExponentialHistogramDataPoint.Types.Buckets { Offset = 2, BucketCounts = { 1 } },
                    },
                },
            },
        };
        var summary = new Metric
        {
            Name = "latency.summary",
            Summary = new Summary
            {
                DataPoints =
                {
                    new SummaryDataPoint
                    {
                        TimeUnixNano = 12, Count = 2, Sum = 30,
                        QuantileValues = { new SummaryDataPoint.Types.ValueAtQuantile { Quantile = 0.5, Value = 15 } },
                    },
                },
            },
        };

        var parsed = OtlpParser.Parse("metrics",
            Payload(histogram, GaugeMetric("up", Point(20, asInt: 1)), exponential, summary));

        var only = Assert.Single(parsed[0].Metrics);
        Assert.Equal(("up", 20L, 1.0), (only.Name, only.TimeUnixNano, only.Value));
    }

    /// <summary>TOBS-193: OTLP times are unsigned. One past <see cref="long.MaxValue"/> is no real time and would turn
    /// negative as a signed value, so it reads as 0, unset, which the admit path places at the received time
    /// (TOBS-175). The largest real value is kept as sent.</summary>
    [Theory]
    [InlineData(9_223_372_036_854_775_808UL, 0L)]
    [InlineData(ulong.MaxValue, 0L)]
    [InlineData(9_223_372_036_854_775_807UL, long.MaxValue)]
    public void A_point_time_past_the_signed_range_reads_as_unset(ulong time, long expected)
    {
        var point = new NumberDataPoint { TimeUnixNano = time, AsDouble = 1 };

        var parsed = Assert.Single(Assert.Single(OtlpParser.Parse("metrics", Payload(GaugeMetric("up", point)))).Metrics);

        Assert.Equal(expected, parsed.TimeUnixNano);
    }
}
