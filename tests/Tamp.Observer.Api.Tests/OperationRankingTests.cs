using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-172: the one ranking and limit every tier applies to the top operations and the operation series, so the two
/// reads the Overview joins pick the same operations, in the same order, on every tier.
/// </summary>
public sealed class OperationRankingTests
{
    [Fact]
    public void Rows_naming_an_operation_twice_are_summed_before_ranking()
    {
        // The live rollup and its backfill twin each contribute a row for the same operation.
        var top = OperationStat.Top([("a", 2, 1), ("b", 3, 0), ("a", 2, 1)], 10);

        Assert.Equal([new OperationStat("a", 4, 2), new OperationStat("b", 3, 0)], top);
    }

    [Fact]
    public void A_tie_breaks_on_the_name_ordinally_not_linguistically()
    {
        string[] names = ["b-op", "_op", "a_op", "B-op", "A-op"];
        var top = OperationStat.Top(names.Select(n => (n, 3L, 0L)).Append(("z-op", 5, 0)), 3);

        // Upper case before "_" before lower case: a linguistic collation would put "_op" last or first and the cases
        // together.
        Assert.Equal(["z-op", "A-op", "B-op"], top.Select(o => o.Operation));
        Assert.Equal(["z-op", "A-op", "B-op", "_op", "a_op", "b-op"], OperationStat.Top(names.Select(n => (n, 3L, 0L)).Append(("z-op", 5, 0)), 10).Select(o => o.Operation));
    }

    [Theory]
    [InlineData(0, OperationStat.DefaultLimit)]
    [InlineData(-5, OperationStat.DefaultLimit)]
    [InlineData(1, 1)]
    [InlineData(10_000, 10_000)]
    [InlineData(10_001, OperationStat.MaxLimit)]
    [InlineData(int.MaxValue, OperationStat.MaxLimit)]
    public void The_limit_defaults_when_not_positive_and_is_capped(int limit, int applied) =>
        Assert.Equal(applied, OperationStat.Limit(limit));

    [Fact]
    public void The_cap_holds_however_many_operations_there_are()
    {
        var rows = Enumerable.Range(0, OperationStat.MaxLimit + 5).Select(i => ($"op-{i:D6}", 1L, 0L));

        var top = OperationStat.Top(rows, int.MaxValue);

        Assert.Equal(OperationStat.MaxLimit, top.Count);
        Assert.Equal("op-000000", top[0].Operation);
    }

    [Fact]
    public void Rank_orders_the_operation_series_as_the_top_operations()
    {
        var series = new Dictionary<string, long> { ["b"] = 2, ["B"] = 2, ["a"] = 7 };

        Assert.Equal(["a", "B", "b"], OperationStat.Rank(series, kv => kv.Key, kv => kv.Value).Select(kv => kv.Key));
    }
}
