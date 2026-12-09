using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// <see cref="ExceptionDetail"/> carries the display name of an occurrence's exception type, the spelling its Issue
/// was grouped by (TOBS-120), whichever storage tier built it.
/// </summary>
public sealed class ExceptionDetailTests
{
    private const string ExporterStack = "App.Errors.BoomException: it broke\n   at App.Orders.Place() in /src/Orders.cs:line 7";

    [Fact]
    public void A_short_name_reads_as_the_full_name_its_stack_trace_states()
    {
        var detail = new ExceptionDetail("BoomException", "it broke", ExporterStack);

        Assert.Equal("App.Errors.BoomException", detail.Type);
        Assert.Equal("it broke", detail.Message);
        Assert.Equal(ExporterStack, detail.Stacktrace);
    }

    [Theory]
    [InlineData("App.Failure`1[System.String]", null, "App.Failure`1")]
    [InlineData("App.Failure`1[[System.String, System.Private.CoreLib, Version=10.0.0.0]]", null, "App.Failure`1")]
    [InlineData("Failure`1", "App.Failure`1[System.String]: boom\n   at A.B()", "App.Failure`1")]
    [InlineData("Inner", "App.Outer+Inner: boom", "App.Outer+Inner")]
    public void A_generic_reads_as_its_open_form_as_grouping_spells_it(string stored, string? stack, string expected) =>
        Assert.Equal(expected, new ExceptionDetail(stored, "m", stack).Type);

    [Theory]
    [InlineData("TypeError", "TypeError: x is undefined\n    at render (app.js:10:5)")]
    [InlineData("TimeoutException", "System.InvalidOperationException: a different type")]
    [InlineData("InvalidOperationException", null)]
    [InlineData("System.InvalidOperationException", "App.Other: not consulted for a full name")]
    public void Any_other_type_is_shown_as_stored(string stored, string? stack) =>
        Assert.Equal(stored, new ExceptionDetail(stored, "m", stack).Type);

    [Fact]
    public void No_type_stays_no_type()
    {
        Assert.Null(new ExceptionDetail(null, "m", ExporterStack).Type);
        Assert.Equal(new ExceptionDetail(null, null, null), new ExceptionDetail(null, null, null));
    }

    [Fact]
    public void Two_spellings_of_one_occurrence_are_the_same_detail()
    {
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        Assert.Equal(
            new ExceptionDetail("App.Errors.BoomException", "it broke", ExporterStack, service, version),
            new ExceptionDetail("BoomException", "it broke", ExporterStack, service, version));
    }
}
