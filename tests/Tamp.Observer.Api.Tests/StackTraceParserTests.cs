using Tamp.Observer.Api;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// StackTraceParser turns a captured exception.stacktrace (a .NET ToString() or a browser Error.stack) into the
/// frames the issue-detail panel shows (TOBS-27). It never throws and never fails loudly: a regex regression just
/// makes frames vanish or lose their file and line, so these pin both formats and the in-app classification.
/// </summary>
public sealed class StackTraceParserTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void A_missing_stack_yields_no_frames(string? raw)
    {
        Assert.Empty(StackTraceParser.Parse(raw));
    }

    [Fact]
    public void A_dotnet_trace_is_parsed_into_function_file_and_line()
    {
        const string raw =
            "System.InvalidOperationException: boom\r\n" +
            "   at Shop.Orders.OrderService.Place(Order o) in /src/Shop/Orders/OrderService.cs:line 42\r\n" +
            "   at Shop.Api.Program.<Main>b__0_1() in C:\\build\\Shop.Api\\Program.cs:line 7\r\n";

        var frames = StackTraceParser.Parse(raw);

        Assert.Equal(2, frames.Count); // the message line is not a frame
        Assert.Equal(("Shop.Orders.OrderService.Place(Order o)", "OrderService.cs", 42, true), (frames[0].Function, frames[0].File, frames[0].Line, frames[0].InApp));
        // Windows paths are shortened on the backslash too, and the trailing \r is not carried into the frame.
        Assert.Equal(("Shop.Api.Program.<Main>b__0_1()", "Program.cs", 7, true), (frames[1].Function, frames[1].File, frames[1].Line, frames[1].InApp));
    }

    [Fact]
    public void A_dotnet_frame_without_source_info_keeps_the_function_and_has_no_file()
    {
        var frame = Assert.Single(StackTraceParser.Parse("   at Shop.Worker.Run()"));

        Assert.Equal("Shop.Worker.Run()", frame.Function);
        Assert.Null(frame.File);
        Assert.Null(frame.Line);
    }

    [Theory]
    [InlineData("   at System.Threading.Tasks.Task.Run()")]
    [InlineData("   at Microsoft.AspNetCore.Routing.EndpointMiddleware.Invoke(HttpContext ctx)")]
    [InlineData("   at Npgsql.NpgsqlConnector.ReadMessage()")]
    public void Framework_frames_are_not_in_app(string line)
    {
        Assert.False(Assert.Single(StackTraceParser.Parse(line)).InApp);
    }

    [Fact]
    public void A_browser_trace_is_parsed_with_and_without_a_function_name()
    {
        const string raw = """
            TypeError: x is undefined
                at renderCart (https://shop.example/assets/app.3f2a.js:120:15)
                at https://shop.example/assets/vendor.js:9:1
            """;

        var frames = StackTraceParser.Parse(raw);

        Assert.Equal(2, frames.Count);
        Assert.Equal(("renderCart", "app.3f2a.js", 120, true), (frames[0].Function, frames[0].File, frames[0].Line, frames[0].InApp));
        Assert.Equal(("(anonymous)", "vendor.js", 9, true), (frames[1].Function, frames[1].File, frames[1].Line, frames[1].InApp));
    }

    [Fact]
    public void Lines_that_are_not_frames_are_skipped()
    {
        const string raw = """
            Error: outer
                at Shop.A.B()
            --- End of stack trace from previous location ---
            Caused by: inner
                at Shop.C.D()
            """;

        var frames = StackTraceParser.Parse(raw);

        Assert.Equal(["Shop.A.B()", "Shop.C.D()"], frames.Select(f => f.Function));
    }

    [Fact]
    public void A_bare_at_with_nothing_after_it_is_not_a_frame()
    {
        Assert.Empty(StackTraceParser.Parse("   at "));
    }
}
