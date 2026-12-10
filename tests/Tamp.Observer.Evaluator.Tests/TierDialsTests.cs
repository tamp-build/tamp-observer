using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// The tier dials the evaluator and API boot from (TOBS-137). An unknown value used to fall back silently to the floor
/// (the evaluator's OBSERVER_SINK and OBSERVER_RAWBUCKET), so a typo left the evaluator writing Postgres while the API
/// read ClickHouse. Now unset keeps the floor, a known value matches in any case, and anything else refuses to start.
/// </summary>
public sealed class TierDialsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Unset_keeps_the_floor_default(string? value)
    {
        Assert.Equal("postgres", TierDials.Sink(value));
        Assert.Equal("postgres", TierDials.Store(value));
        Assert.Equal("file", TierDials.RawBucket(value));
    }

    [Theory]
    [InlineData("clickhouse", "clickhouse")]
    [InlineData("ClickHouse", "clickhouse")]
    [InlineData(" CLICKHOUSE ", "clickhouse")]
    [InlineData("Postgres", "postgres")]
    public void The_sink_matches_case_insensitively_and_comes_back_canonical(string value, string expected) =>
        Assert.Equal(expected, TierDials.Sink(value));

    [Theory]
    [InlineData("DuckDB", "duckdb")]
    [InlineData("clickhouse", "clickhouse")]
    [InlineData("POSTGRES", "postgres")]
    public void The_store_matches_case_insensitively(string value, string expected) =>
        Assert.Equal(expected, TierDials.Store(value));

    [Theory]
    [InlineData("Valkey", "valkey")]
    [InlineData("FILE", "file")]
    public void The_raw_bucket_matches_case_insensitively(string value, string expected) =>
        Assert.Equal(expected, TierDials.RawBucket(value));

    [Fact]
    public void A_misspelled_sink_refuses_to_start_and_names_the_valid_values()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => TierDials.Sink("clickhous"));

        Assert.Contains("OBSERVER_SINK", ex.Message);
        Assert.Contains("'clickhous'", ex.Message);
        Assert.Contains("postgres, clickhouse", ex.Message);
    }

    [Fact]
    public void A_misspelled_raw_bucket_refuses_to_start_and_names_the_valid_values()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => TierDials.RawBucket("redis"));

        Assert.Contains("OBSERVER_RAWBUCKET", ex.Message);
        Assert.Contains("file, valkey", ex.Message);
    }

    [Fact]
    public void A_tier_valid_for_one_dial_is_refused_by_another()
    {
        // DuckDB is a read accelerator over Postgres; the evaluator has no DuckDB sink.
        var ex = Assert.Throws<InvalidOperationException>(() => TierDials.Sink("duckdb"));

        Assert.Contains("postgres, clickhouse", ex.Message);
    }

    [Fact]
    public void An_unknown_store_names_every_read_tier() =>
        Assert.Contains("postgres, duckdb, clickhouse",
            Assert.Throws<InvalidOperationException>(() => TierDials.Store("flatfile")).Message);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\n")]
    public void A_blank_clickhouse_connection_counts_as_unset(string? value)
    {
        // TOBS-209: set but blank passed the "requires OBSERVER_CLICKHOUSE" check in both hosts and failed later, on the
        // first ClickHouse write or read.
        Assert.Null(TierDials.ClickHouse(value));
        var ex = Assert.Throws<InvalidOperationException>(() => TierDials.RequireClickHouse(TierDials.SinkVariable, value));
        Assert.Contains("OBSERVER_SINK=clickhouse requires OBSERVER_CLICKHOUSE", ex.Message);
    }

    [Fact]
    public void A_clickhouse_connection_is_taken_trimmed()
    {
        Assert.Equal("Host=ch;Port=8123", TierDials.ClickHouse(" Host=ch;Port=8123 "));
        Assert.Equal("Host=ch", TierDials.RequireClickHouse(TierDials.StoreVariable, "Host=ch"));
    }

    [Theory]
    [InlineData(" ClickHouse ", "clickhouse")]
    [InlineData("\tpostgres\n", "postgres")]
    public void The_sink_is_trimmed_and_lower_cased_as_the_chart_does(string value, string expected) =>
        Assert.Equal(expected, TierDials.Sink(value));

    [Fact]
    public void An_unknown_store_names_the_variable() =>
        Assert.Contains("OBSERVER_STORE 'flatfile'",
            Assert.Throws<InvalidOperationException>(() => TierDials.Store("flatfile")).Message);
}
