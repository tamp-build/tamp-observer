using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>TOBS-130: an enum from user input is read by its name only. Enum.TryParse also reads numbers and comma
/// lists, which yield values no name stands for.</summary>
public sealed class EnumNamesTests
{
    [Theory]
    [InlineData("resolved", IssueStatus.Resolved)]
    [InlineData("IGNORED", IssueStatus.Ignored)]
    [InlineData("  Regressed\t", IssueStatus.Regressed)]
    [InlineData("unresolved", IssueStatus.Unresolved)]
    public void A_name_in_any_case_parses(string raw, IssueStatus expected)
    {
        Assert.True(EnumNames.TryParse<IssueStatus>(raw, out var status));
        Assert.Equal(expected, status);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("+1")]
    [InlineData("0x1")]
    [InlineData("Resolved,Ignored")]
    [InlineData("Resolved, Ignored")]
    [InlineData("open")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Anything_but_a_name_is_refused(string? raw)
    {
        Assert.False(EnumNames.TryParse<IssueStatus>(raw, out var status));
        Assert.Equal(default, status);
        Assert.False(EnumNames.TryParse<Role>(raw, out _));
    }

    [Fact]
    public void The_lower_case_names_are_listed_in_value_order()
    {
        Assert.Equal(["unresolved", "resolved", "ignored", "regressed"], EnumNames.Lower<IssueStatus>());
        Assert.Equal(["viewer", "editor", "admin"], EnumNames.Lower<Role>());
    }
}
