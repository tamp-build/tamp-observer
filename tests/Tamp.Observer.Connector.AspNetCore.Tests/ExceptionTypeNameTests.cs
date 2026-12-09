using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// The exception.type value the connector emits (TOBS-106): a generic exception is named by its open definition, so
/// the Issue key carries no type-argument assembly versions and survives framework upgrades.
/// </summary>
public sealed class ExceptionTypeNameTests
{
    private sealed class Failure<T>(string message) : Exception(message);

    [Fact]
    public void A_plain_exception_keeps_its_full_name() =>
        Assert.Equal("System.InvalidOperationException", ExceptionAttributes.TypeOf(new InvalidOperationException("x")));

    [Fact]
    public void A_closed_generic_exception_is_named_by_its_open_definition()
    {
        var name = ExceptionAttributes.TypeOf(new Failure<int>("x"));

        Assert.Equal(typeof(Failure<>).FullName, name);
        Assert.EndsWith("Failure`1", name);
        Assert.DoesNotContain("[", name);
        Assert.DoesNotContain("Version=", name);
    }

    [Fact]
    public void Different_type_arguments_share_one_name() =>
        Assert.Equal(
            ExceptionAttributes.TypeOf(new Failure<int>("x")),
            ExceptionAttributes.TypeOf(new Failure<string>("y")));
}
