using Tamp.Observer.Api;
using Tamp.Observer.Tests.Shared;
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

    // TOBS-243: the panel reads the same frames Issue grouping does, for every language the OTel SDKs record.

    [Fact]
    public void A_java_trace_shows_function_file_and_line_with_library_frames_set_apart()
    {
        var frames = StackTraceParser.Parse(NonDotnetExceptions.Java().Stacktrace);

        Assert.Equal(("com.example.orders.OrderService.ship", "OrderService.java", 87, true), (frames[0].Function, frames[0].File, frames[0].Line, frames[0].InApp));
        Assert.Equal(("java.lang.Thread.run", "Thread.java", 1583, false), (frames[9].Function, frames[9].File, frames[9].Line, frames[9].InApp));
    }

    [Fact]
    public void A_python_traceback_shows_function_file_and_line_with_library_frames_set_apart()
    {
        var frames = StackTraceParser.Parse(NonDotnetExceptions.Python().Stacktrace);

        Assert.Equal(("wsgi_app", "app.py", 1473, false), (frames[2].Function, frames[2].File, frames[2].Line, frames[2].InApp));
        Assert.Equal(("ship", "service.py", 37, true), (frames[5].Function, frames[5].File, frames[5].Line, frames[5].InApp));
        Assert.All(frames, f => Assert.Null(f.Column));
    }

    [Fact]
    public void A_go_stack_shows_function_file_and_line_with_library_frames_set_apart()
    {
        var frames = StackTraceParser.Parse(NonDotnetExceptions.Go().Stacktrace);

        Assert.Equal(("go.opentelemetry.io/otel/sdk/trace.recordStackTrace", "span.go", 452, false), (frames[0].Function, frames[0].File, frames[0].Line, frames[0].InApp));
        Assert.Equal(("example.com/orders/internal/service.(*OrderService).Ship", "orders.go", 57, true), (frames[2].Function, frames[2].File, frames[2].Line, frames[2].InApp));
    }

    [Fact]
    public void A_node_stack_is_not_offered_for_source_maps()
    {
        var parsed = StackTraceParser.ParseFrames(NonDotnetExceptions.Node().Stacktrace);

        Assert.Equal(("computeTotals", "totals.js", 18, 27), (parsed[0].View.Function, parsed[0].View.File, parsed[0].View.Line, parsed[0].View.Column));
        Assert.DoesNotContain(parsed, p => p.Minifiable);
    }
}
