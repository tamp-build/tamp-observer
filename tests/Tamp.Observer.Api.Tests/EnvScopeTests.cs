using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The <see cref="EnvScope"/> test helper (TOBS-157): it sets variables for a test and puts back what was there,
/// including when the same variable is listed more than once. Changes the process environment, so it runs in the
/// environment collection.
/// </summary>
[Collection(EnvironmentCollection.Name)]
public sealed class EnvScopeTests
{
    private static string NewName() => "TOBS_ENVSCOPE_TEST_" + Guid.NewGuid().ToString("N");

    [Fact]
    public void A_variable_listed_twice_takes_its_last_value_and_is_restored_to_its_original()
    {
        var name = NewName();
        Environment.SetEnvironmentVariable(name, "original");
        try
        {
            using (new EnvScope((name, "first"), (name, "second")))
                Assert.Equal("second", Environment.GetEnvironmentVariable(name));

            Assert.Equal("original", Environment.GetEnvironmentVariable(name));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public void A_variable_unset_before_the_scope_and_listed_twice_is_unset_again()
    {
        var name = NewName();
        using (new EnvScope((name, "first"), (name, null), (name, "third")))
            Assert.Equal("third", Environment.GetEnvironmentVariable(name));

        Assert.Null(Environment.GetEnvironmentVariable(name));
    }

    [Fact]
    public void Distinct_variables_are_each_restored()
    {
        var kept = NewName();
        var unset = NewName();
        Environment.SetEnvironmentVariable(kept, "kept");
        try
        {
            using (new EnvScope((kept, "changed"), (unset, "set")))
            {
                Assert.Equal("changed", Environment.GetEnvironmentVariable(kept));
                Assert.Equal("set", Environment.GetEnvironmentVariable(unset));
            }

            Assert.Equal("kept", Environment.GetEnvironmentVariable(kept));
            Assert.Null(Environment.GetEnvironmentVariable(unset));
        }
        finally
        {
            Environment.SetEnvironmentVariable(kept, null);
        }
    }
}
