using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>Pure helpers of the ClickHouse translator that need no server (they run in the unit lane).</summary>
public sealed class ClickHouseStoreUnitTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("[1,2,3]")]
    public void Attributes_parse_tolerates_blank_malformed_and_non_object_input(string? json) =>
        Assert.Empty(ClickHouseObservabilityStore.ParseAttributes(json));

    [Fact]
    public void Attributes_parse_reads_strings_and_stringifies_other_values()
    {
        var attrs = ClickHouseObservabilityStore.ParseAttributes("""{"a":"x","n":42,"b":true,"nul":null}""");
        Assert.Equal("x", attrs["a"]);
        Assert.Equal("42", attrs["n"]);
        Assert.Equal(bool.TrueString, attrs["b"]);
        Assert.Equal("", attrs["nul"]);
    }

    [Theory]
    [InlineData(0, 1000, 4, 250)]
    [InlineData(0, 3, 4, 1)]       // never zero-width
    [InlineData(100, 100, 1, 1)]   // empty window
    public void Bucket_width_splits_the_window_and_is_never_zero(long start, long end, int buckets, long expected) =>
        Assert.Equal(expected, ClickHouseObservabilityStore.BucketWidth(new TimeWindow(start, end), buckets));

    [Theory]
    [InlineData(-3, 4, 0)]
    [InlineData(2, 4, 2)]
    [InlineData(9, 4, 3)]
    public void Bucket_index_is_clamped_into_range(long index, int buckets, int expected) =>
        Assert.Equal(expected, ClickHouseObservabilityStore.ClampBucket(index, buckets));
}
