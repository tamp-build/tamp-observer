using Tamp.Observer.Domain;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// TOBS-243: exception stacks as the Java, Python, Node.js and Go OTel SDKs record them parse into frames with
/// function, file and line, the language's standard library and dependencies are not in-app, and the throw site is the
/// innermost in-app frame of the exception that was recorded, without its line. Fast lane.
/// </summary>
public sealed class ExceptionStackTests
{
    // ---- Java ----

    [Fact]
    public void A_java_trace_parses_every_frame_with_its_file_and_line()
    {
        var stack = ExceptionStack.Parse(NonDotnetExceptions.Java().Stacktrace);

        Assert.Equal(StackFormat.Java, stack.Format);
        Assert.Equal(13, stack.Frames.Count); // "Caused by:" frames included, "... 9 more" is not a frame
        Assert.Equal(("com.example.orders.OrderService.ship", "OrderService.java", 87), Fl(stack.Frames[0]));
        // The JDK module prefix is not part of the function.
        Assert.Equal(("java.util.Optional.map", "Optional.java", 260), Fl(stack.Frames[2]));
        Assert.Equal(("org.postgresql.jdbc.PgConnection.checkClosed", "PgConnection.java", 1013), Fl(stack.Frames[10]));
    }

    [Fact]
    public void Java_library_frames_are_not_in_app()
    {
        var frames = ExceptionStack.Parse(NonDotnetExceptions.Java().Stacktrace).Frames;

        Assert.Equal(
            ["com.example.orders.OrderService.ship", "com.example.orders.OrderController.lambda$ship$0",
             "com.example.orders.OrderController.ship", "com.example.orders.OrderRepository.load",
             "com.example.orders.OrderService.ship"],
            frames.Where(f => f.InApp).Select(f => f.Function));
    }

    [Fact]
    public void The_java_throw_site_is_the_recorded_exception_s_not_its_cause_s()
    {
        var stack = ExceptionStack.Parse(NonDotnetExceptions.Java().Stacktrace);

        Assert.Equal(10, stack.Thrown.Count);
        Assert.Equal(new ThrowSite("com.example.orders.OrderService.ship", "OrderService.ship"), ExceptionStack.ThrowSiteOf(stack));
    }

    [Theory]
    [InlineData("\tat com.example.Main.main(Main.java)", "Main.java", null)]
    [InlineData("\tat java.base/java.lang.Object.wait0(Native Method)", null, null)]
    [InlineData("\tat jdk.internal.reflect.GeneratedMethodAccessor12.invoke(Unknown Source)", null, null)]
    [InlineData("\tat com.example.loader//com.example.Main.main(Main.kt:9)", "Main.kt", 9)]
    public void Java_frames_without_a_line_or_with_a_class_loader_parse(string line, string? file, int? number)
    {
        var frame = Assert.Single(ExceptionStack.Parse("java.lang.Error: x\n" + line).Frames);

        Assert.Equal((file, number), (frame.File, frame.Line));
        Assert.DoesNotContain("/", frame.Function);
    }

    [Fact]
    public void A_java_lambda_s_number_is_not_part_of_the_throw_site()
    {
        var a = ExceptionStack.ThrowSiteOf("java.lang.Error: x\n\tat com.example.Svc.lambda$run$0(Svc.java:4)");
        var b = ExceptionStack.ThrowSiteOf("java.lang.Error: x\n\tat com.example.Svc.lambda$run$3(Svc.java:9)");

        Assert.Equal("com.example.Svc.lambda$run$#", a!.Signature);
        Assert.Equal(a.Signature, b!.Signature);
    }

    // ---- Python ----

    [Fact]
    public void A_python_traceback_parses_every_frame_with_its_file_and_line()
    {
        var stack = ExceptionStack.Parse(NonDotnetExceptions.Python().Stacktrace);

        Assert.Equal(StackFormat.Python, stack.Format);
        Assert.Equal(6, stack.Frames.Count); // source and caret lines are not frames
        Assert.Equal(("ship", "/app/orders/service.py", 35), Fl(stack.Frames[0]));
        Assert.Equal(("wsgi_app", "/usr/local/lib/python3.12/site-packages/flask/app.py", 1473), Fl(stack.Frames[2]));
        Assert.Equal(("ship", "/app/orders/service.py", 37), Fl(stack.Frames[5]));
    }

    [Fact]
    public void The_python_throw_site_is_in_the_last_block_innermost_first()
    {
        var stack = ExceptionStack.Parse(NonDotnetExceptions.Python().Stacktrace);

        // Only the exception that was recorded, not the KeyError it was handling, most recent call first.
        Assert.Equal(["ship", "post", "full_dispatch_request", "wsgi_app"], stack.Thrown.Select(f => f.Function));
        Assert.Equal(new ThrowSite("service.py:ship", "ship"), ExceptionStack.ThrowSiteOf(stack));
    }

    [Theory]
    [InlineData("/usr/local/lib/python3.12/site-packages/flask/app.py")]
    [InlineData("/usr/lib/python3/dist-packages/requests/api.py")]
    [InlineData("/usr/local/lib/python3.12/json/decoder.py")]
    [InlineData("C:\\Python312\\Lib\\json\\decoder.py")]
    [InlineData("<frozen importlib._bootstrap>")]
    public void Python_library_frames_are_not_in_app(string file)
    {
        var frame = Assert.Single(ExceptionStack.Parse($"  File \"{file}\", line 1, in f").Frames);

        Assert.False(frame.InApp);
    }

    [Fact]
    public void A_python_exception_raised_in_the_standard_library_is_sited_at_the_app_s_call()
    {
        Assert.Equal(new ThrowSite("payload.py:parse_order", "parse_order"),
            ExceptionStack.ThrowSiteOf(NonDotnetExceptions.PythonStdlib().Stacktrace));
    }

    [Fact]
    public void A_python_exception_group_s_site_is_the_group_s_own_frame()
    {
        const string raw = """
              + Exception Group Traceback (most recent call last):
              |   File "/app/orders/batch.py", line 9, in run
              |     raise ExceptionGroup("batch failed", errors)
              | ExceptionGroup: batch failed (1 sub-exception)
              +-+---------------- 1 ----------------
                | Traceback (most recent call last):
                |   File "/app/orders/item.py", line 4, in ship_one
                |     raise ValueError(sku)
                | ValueError: sku-17
                +------------------------------------
            """;

        var stack = ExceptionStack.Parse(raw);

        Assert.Equal(2, stack.Frames.Count);
        Assert.Equal(new ThrowSite("batch.py:run", "run"), ExceptionStack.ThrowSiteOf(stack));
    }

    // ---- Node.js ----

    [Fact]
    public void A_node_stack_parses_with_node_s_own_library_rule()
    {
        var stack = ExceptionStack.Parse(NonDotnetExceptions.Node().Stacktrace);

        Assert.Equal(StackFormat.Node, stack.Format);
        Assert.Equal(("computeTotals", "/app/src/orders/totals.js", 18), Fl(stack.Frames[0]));
        Assert.Equal(27, stack.Frames[0].Column);
        // "async " says how a frame was reached; an app path under "internal/" is still the app's.
        Assert.Contains(stack.Frames, f => f is { Function: "OrderRoutes.ship", InApp: true });
        Assert.Equal(
            ["computeTotals", "OrderService.ship", "OrderRoutes.ship"],
            stack.Frames.Where(f => f.InApp).Select(f => f.Function));
        // "at async Promise.all (index 0)" is shown but is not a code location.
        Assert.Contains(stack.Frames, f => f is { Function: "async Promise.all (index 0)", InApp: false, Script: false });
        Assert.DoesNotContain(stack.Thrown, f => !f.Script);
    }

    [Fact]
    public void The_node_throw_site_is_file_and_function()
    {
        Assert.Equal(new ThrowSite("totals.js:computeTotals", "computeTotals"),
            ExceptionStack.ThrowSiteOf(NonDotnetExceptions.Node().Stacktrace));
    }

    [Fact]
    public void A_node_stack_with_no_app_frame_is_sited_at_its_innermost_frame()
    {
        Assert.Equal(new ThrowSite("node:net:TCPConnectWrap.afterConnect [as oncomplete]", "TCPConnectWrap.afterConnect [as oncomplete]"),
            ExceptionStack.ThrowSiteOf(NonDotnetExceptions.NodeSystemError().Stacktrace));
    }

    // ---- Go ----

    [Fact]
    public void A_go_goroutine_dump_parses_function_file_and_line()
    {
        var stack = ExceptionStack.Parse(NonDotnetExceptions.Go().Stacktrace);

        Assert.Equal(StackFormat.Go, stack.Format);
        Assert.Equal(7, stack.Frames.Count);
        Assert.Equal(("example.com/orders/internal/service.(*OrderService).Ship", "/src/internal/service/orders.go", 57), Fl(stack.Frames[2]));
        Assert.Equal(("created by net/http.(*Server).Serve", "/usr/local/go/src/net/http/server.go", 3360), Fl(stack.Frames[6]));
    }

    [Fact]
    public void Go_sdk_standard_library_and_module_cache_frames_are_not_in_app()
    {
        var frames = ExceptionStack.Parse(NonDotnetExceptions.Go().Stacktrace).Frames;

        Assert.Equal(
            ["example.com/orders/internal/service.(*OrderService).Ship", "example.com/orders/internal/api.(*Handler).ship"],
            frames.Where(f => f.InApp).Select(f => f.Function));
    }

    [Fact]
    public void The_go_throw_site_skips_the_sdk_s_own_frames()
    {
        Assert.Equal(new ThrowSite("example.com/orders/internal/service.(*OrderService).Ship", "service.(*OrderService).Ship"),
            ExceptionStack.ThrowSiteOf(NonDotnetExceptions.Go().Stacktrace));
    }

    [Fact]
    public void A_recovered_go_panic_is_sited_where_it_panicked_not_in_the_handler()
    {
        Assert.Equal(new ThrowSite("example.com/orders/internal/pricing.Discount", "pricing.Discount"),
            ExceptionStack.ThrowSiteOf(NonDotnetExceptions.GoPanic().Stacktrace));
    }

    [Fact]
    public void A_go_closure_s_number_is_not_part_of_the_throw_site()
    {
        var a = ExceptionStack.ThrowSiteOf("goroutine 1 [running]:\nmain.run.func1()\n\t/app/main.go:9 +0x1d\n");
        var b = ExceptionStack.ThrowSiteOf("goroutine 1 [running]:\nmain.run.func2()\n\t/app/main.go:12 +0x1d\n");

        Assert.Equal(new ThrowSite("main.run.func#", "main.run.func1"), a);
        Assert.Equal(a!.Signature, b!.Signature);
    }

    [Fact]
    public void Trimpath_and_vendored_go_dependencies_are_not_in_app()
    {
        const string raw = "goroutine 1 [running]:\n" +
                           "github.com/lib/pq.(*conn).query(...)\n\tgithub.com/lib/pq@v1.10.9/conn.go:12 +0x1\n" +
                           "github.com/acme/kit.Do(...)\n\t/app/vendor/github.com/acme/kit/do.go:3 +0x1\n" +
                           "github.com/example/orders/store.(*Repo).Save(...)\n\tgithub.com/example/orders/store/repo.go:40 +0x1\n";

        Assert.Equal([false, false, true], ExceptionStack.Parse(raw).Frames.Select(f => f.InApp));
    }

    // ---- what keeps grouping by type alone ----

    [Fact]
    public void A_dotnet_stack_has_no_throw_site()
    {
        const string raw =
            "System.InvalidOperationException: boom\r\n" +
            "   at Shop.Orders.OrderService.Place(Order o) in /src/Shop/Orders/OrderService.cs:line 42\r\n" +
            "   at Shop.Worker.Run()\r\n";

        var stack = ExceptionStack.Parse(raw);

        Assert.Equal(StackFormat.DotNet, stack.Format);
        Assert.Equal(2, stack.Frames.Count);
        Assert.Null(ExceptionStack.ThrowSiteOf(stack));
    }

    [Fact]
    public void A_browser_stack_has_no_throw_site()
    {
        const string raw = "TypeError: x is undefined\n    at renderCart (https://shop.example/assets/app.3f2a.js:120:15)";

        Assert.Equal(StackFormat.Browser, ExceptionStack.Parse(raw).Format);
        Assert.Null(ExceptionStack.ThrowSiteOf(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Traceback (most recent call last):\nValueError: x")]
    [InlineData("just a message")]
    public void A_stack_without_frames_has_no_throw_site(string? raw) => Assert.Null(ExceptionStack.ThrowSiteOf(raw));

    // ---- bounded input: the evaluator parses whatever a sender puts in exception.stacktrace ----

    [Fact]
    public void An_over_long_line_is_skipped_rather_than_matched()
    {
        var hostile = "   at " + string.Concat(Enumerable.Repeat("a in b ", 200_000)) + ":line 1";

        Assert.Empty(ExceptionStack.Parse(hostile).Frames);
        Assert.Null(ExceptionStack.ThrowSiteOf(hostile));
    }

    [Fact]
    public void An_over_long_python_traceback_is_read_from_its_tail_where_the_recorded_exception_is()
    {
        var raw = "Traceback (most recent call last):\n" +
                  string.Concat(Enumerable.Repeat("  File \"/app/orders/loop.py\", line 3, in step\n    step(n - 1)\n", 3000)) +
                  "RecursionError: maximum recursion depth exceeded\n\n" +
                  "During handling of the above exception, another exception occurred:\n\n" +
                  "Traceback (most recent call last):\n" +
                  "  File \"/app/orders/batch.py\", line 8, in run\n    raise BatchFailed()\n" +
                  "orders.batch.BatchFailed\n";
        Assert.True(raw.Length > ExceptionStack.MaxParsedLength);

        Assert.Equal(new ThrowSite("batch.py:run", "run"), ExceptionStack.ThrowSiteOf(raw));
    }

    [Fact]
    public void Go_error_types_are_recognized_and_no_other_language_s_are()
    {
        Assert.True(ExceptionTypeName.IsGoErrorType("*errors.errorString"));
        Assert.True(ExceptionTypeName.IsGoErrorType("*fmt.wrapError"));
        Assert.True(ExceptionTypeName.IsGoErrorType("example.com/orders/internal/store.NotFoundError"));
        Assert.All(
            ["System.InvalidOperationException", "java.lang.IllegalStateException", "orders.service.OrderNotFound", "TypeError", "ECONNREFUSED", "App.Failure`1"],
            t => Assert.False(ExceptionTypeName.IsGoErrorType(t)));
    }

    private static (string Function, string? File, int? Line) Fl(StackFrameInfo f) => (f.Function, f.File, f.Line);
}
