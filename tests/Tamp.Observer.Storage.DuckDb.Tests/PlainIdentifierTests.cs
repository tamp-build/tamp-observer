using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// The identifier guard in front of the remote catalog probe (TOBS-100): only names made of ASCII letters, digits
/// and underscores may be spliced into the nested Postgres query; anything else takes the plain refresh path.
/// </summary>
public sealed class PlainIdentifierTests
{
    [Theory]
    [InlineData("mt_doc_ingestedmetric")]
    [InlineData("observer")]
    [InlineData("T1_x")]
    public void Plain_names_are_accepted(string name) =>
        Assert.True(DuckDbObservabilityStore.PlainIdentifier(name));

    [Theory]
    [InlineData("")]
    [InlineData("a.b")]
    [InlineData("x'); DROP TABLE t; --")]
    [InlineData("name\n")]
    [InlineData("tab le")]
    [InlineData("été")]
    public void Anything_else_is_rejected(string name) =>
        Assert.False(DuckDbObservabilityStore.PlainIdentifier(name));
}
