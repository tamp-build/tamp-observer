using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>TOBS-192: a project key as sent or configured is looked up trimmed, and a blank one names no project.</summary>
public sealed class ProjectKeyTests
{
    [Theory]
    [InlineData("acme", "acme")]
    [InlineData(" acme", "acme")]
    [InlineData("acme ", "acme")]
    [InlineData("\tacme\r\n", "acme")]
    [InlineData(" acme ", "acme")]
    [InlineData(" my project ", "my project")] // only the surrounding whitespace goes
    public void A_key_is_trimmed(string sent, string expected) =>
        Assert.Equal(expected, Project.NormalizeKey(sent));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void A_missing_or_blank_key_names_no_project(string? sent) =>
        Assert.Null(Project.NormalizeKey(sent));
}
