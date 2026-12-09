using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>The display form of an Issue's short number (TOBS-65).</summary>
public sealed class IssueShortIdTests
{
    [Fact]
    public void Formats_with_the_prefix()
    {
        Assert.Equal("ISS-1042", IssueShortId.Format(1042));
        Assert.Equal("ISS-1", IssueShortId.Format(1));
    }

    [Theory]
    [InlineData("ISS-1042", 1042)]
    [InlineData("iss-1042", 1042)]
    [InlineData(" ISS-7 ", 7)]
    [InlineData("ISS-0997", 997)]
    public void Parses_the_display_form(string text, long expected)
    {
        Assert.True(IssueShortId.TryParse(text, out var n));
        Assert.Equal(expected, n);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ISS-")]
    [InlineData("ISS-0")]
    [InlineData("ISS--3")]
    [InlineData("ISS-+3")]
    [InlineData("ISS-1 2")]
    [InlineData("ISS-12a")]
    [InlineData("ISS-99999999999999999999")]
    [InlineData("1042")]
    [InlineData("BUG-1042")]
    public void Rejects_anything_else(string? text)
    {
        Assert.False(IssueShortId.TryParse(text, out _));
    }

    [Fact]
    public void A_bare_number_parses_only_when_allowed()
    {
        Assert.True(IssueShortId.TryParse("1042", out var n, allowBare: true));
        Assert.Equal(1042, n);
        Assert.True(IssueShortId.TryParse("ISS-5", out n, allowBare: true));
        Assert.Equal(5, n);
        Assert.False(IssueShortId.TryParse("0", out _, allowBare: true));
        Assert.False(IssueShortId.TryParse("-4", out _, allowBare: true));
    }
}
