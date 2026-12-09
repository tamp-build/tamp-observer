using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>The Area managed vocabulary (ADR 0007, TOBS-26): one normalized token per tag.</summary>
public sealed class AreaTests
{
    [Theory]
    [InlineData("billing", "billing")]
    [InlineData("  Billing ", "billing")]
    [InlineData("web/checkout", "web/checkout")]
    [InlineData("api_v2.auth-flow", "api_v2.auth-flow")]
    public void Normalizes_usable_names(string input, string expected) =>
        Assert.Equal(expected, Area.NormalizeName(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("two words")]
    [InlineData("semi;colon")]
    [InlineData("café")]
    public void Rejects_unusable_names(string? input) =>
        Assert.Null(Area.NormalizeName(input));

    [Fact]
    public void Rejects_names_past_the_length_limit()
    {
        Assert.NotNull(Area.NormalizeName(new string('a', Area.MaxNameLength)));
        Assert.Null(Area.NormalizeName(new string('a', Area.MaxNameLength + 1)));
    }
}
