using Tamp.Observer.Domain;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// TOBS-247: an unrecovered Go panic as the runtime writes it to stderr, read from a log body for its type, message and
/// panicking goroutine's stack; and anything that is not the whole shape, prose mentioning a panic included, read as
/// nothing. Fast lane.
/// </summary>
public sealed class GoCrashTests
{
    [Fact]
    public void An_index_out_of_range_is_a_bounds_error_sited_where_it_panicked()
    {
        var crash = GoCrash.Parse(NonDotnetExceptions.GoCrashIndexOutOfRange(goRun: true));

        Assert.NotNull(crash);
        Assert.Equal("runtime.boundsError", crash.Type);
        Assert.Equal("runtime error: index out of range [5] with length 3", crash.Message);
        Assert.Null(crash.GroupingMessage);
        Assert.StartsWith("goroutine 34 [running]:\n", crash.Stacktrace);
        Assert.DoesNotContain("exit status", crash.Stacktrace);
        Assert.Equal(new ThrowSite("example.com/orders/internal/pricing.Discount", "pricing.Discount"), ExceptionStack.ThrowSiteOf(crash.Stacktrace));
    }

    [Fact]
    public void A_nil_dereference_is_a_runtime_error_string()
    {
        var crash = GoCrash.Parse(NonDotnetExceptions.GoCrashNilDereference());

        Assert.NotNull(crash);
        Assert.Equal("runtime.errorString", crash.Type);
        Assert.Equal("runtime error: invalid memory address or nil pointer dereference", crash.Message);
        Assert.Equal("store.(*Cache).Get", ExceptionStack.ThrowSiteOf(crash.Stacktrace)!.Function);
    }

    [Fact]
    public void A_string_and_an_error_panic_are_both_panics_grouped_by_message()
    {
        var text = GoCrash.Parse(NonDotnetExceptions.GoCrashPanicString());
        var error = GoCrash.Parse(NonDotnetExceptions.GoCrashPanicError());

        Assert.Equal(GoCrash.PanicType, text!.Type);
        Assert.Equal("order 1042 has no line items", text.GroupingMessage);
        Assert.Equal("importer.mustParse", ExceptionStack.ThrowSiteOf(text.Stacktrace)!.Function);
        Assert.Equal(GoCrash.PanicType, error!.Type);
        Assert.Equal("load config \"/etc/orders/config.yaml\": open /etc/orders/config.yaml: no such file or directory", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_chained_panic_is_typed_by_its_oldest_panic_and_sited_below_the_panic_frame(bool repanicked)
    {
        var crash = GoCrash.Parse(NonDotnetExceptions.GoCrashChained(repanicked));

        Assert.NotNull(crash);
        Assert.Equal("runtime.boundsError", crash.Type);
        Assert.Equal("runtime error: index out of range [5] with length 3", crash.Message); // marker removed
        Assert.Equal("example.com/orders/internal/pricing.Discount", ExceptionStack.ThrowSiteOf(crash.Stacktrace)!.Signature);
    }

    [Theory]
    [InlineData("runtime error: slice bounds out of range [:7] with capacity 4", "runtime.boundsError")]
    [InlineData("runtime error: index out of range [-1]", "runtime.boundsError")]
    [InlineData("runtime error: cannot convert slice with length 2 to array or pointer to array with length 4", "runtime.boundsError")]
    [InlineData("runtime error: integer divide by zero", "runtime.errorString")]
    [InlineData("runtime error: hash of unhashable type []string", "runtime.errorString")]
    [InlineData("interface conversion: interface {} is string, not int", "*runtime.TypeAssertionError")]
    [InlineData("assignment to entry in nil map", "runtime.plainError")]
    [InlineData("close of closed channel", "runtime.plainError")]
    [InlineData("value method main.T.String called using nil *T pointer", "runtime.plainError")]
    [InlineData("main.Code(5)", GoCrash.PanicType)]
    [InlineData("index out of range", GoCrash.PanicType)]
    public void A_runtime_error_message_names_its_runtime_type(string value, string type)
    {
        Assert.Equal(type, GoCrash.TypeOf(value));
    }

    [Fact]
    public void A_type_assertion_error_groups_by_message_as_a_recovered_one_does()
    {
        var crash = GoCrash.Parse("panic: interface conversion: interface {} is string, not int\n\ngoroutine 1 [running]:\nmain.main()\n\t/src/main.go:9 +0x2b\n");

        Assert.Equal("interface conversion: interface {} is string, not int", crash!.GroupingMessage);
    }

    [Fact]
    public void A_multi_line_value_is_joined_without_its_indent()
    {
        var crash = GoCrash.Parse("panic: first line\n\tsecond line [recovered]\n\tpanic: again\n\ngoroutine 1 [running]:\nmain.main()\n\t/src/main.go:9 +0x2b\n");

        Assert.Equal("first line\nsecond line", crash!.Message);
    }

    [Fact]
    public void A_dump_without_a_traceback_qualifies_by_its_signal_or_exit_status()
    {
        var signal = GoCrash.Parse("panic: runtime error: invalid memory address or nil pointer dereference\n[signal SIGSEGV: segmentation violation code=0x1 addr=0x0 pc=0x48f4c6]\n");
        var exit = GoCrash.Parse("panic: order 1042 has no line items\nexit status 2\n");

        Assert.Equal("runtime.errorString", signal!.Type);
        Assert.Null(signal.Stacktrace);
        Assert.Equal(GoCrash.PanicType, exit!.Type);
    }

    [Fact]
    public void A_gotraceback_system_dump_has_its_frame_suffixes_removed()
    {
        var crash = GoCrash.Parse(
            "panic: order 1042 has no line items\n\n" +
            "goroutine 1 gp=0xc000002380 m=0 mp=0x5c3a20 [running]:\n" +
            "panic({0x4a1b20?, 0x4e7c30?})\n" +
            "\t/usr/local/go/src/runtime/panic.go:806 +0x168 fp=0xc000067f20 sp=0xc000067e70 pc=0x46d8e8\n" +
            "example.com/orders/internal/importer.mustParse(...)\n" +
            "\t/src/internal/importer/parse.go:52 fp=0xc000067f50 sp=0xc000067f20 pc=0x4a2c75\n");

        Assert.Equal("\t/src/internal/importer/parse.go:52", crash!.Stacktrace!.Split('\n')[4]);
        Assert.Equal("importer.mustParse", ExceptionStack.ThrowSiteOf(crash.Stacktrace)!.Function);
    }

    [Fact]
    public void Crlf_line_endings_and_leading_newlines_are_read()
    {
        var body = "\r\n" + NonDotnetExceptions.GoCrashNilDereference().Replace("\n", "\r\n");

        Assert.Equal("runtime.errorString", GoCrash.Parse(body)!.Type);
    }

    [Theory]
    [InlineData(NonDotnetExceptions.GoPanicProse)]
    [InlineData("panic: disk almost full, shedding load")] // one line, nothing else of the shape
    [InlineData("panic: disk almost full\nretrying in 5s")]
    [InlineData("level=error msg=\"handler failed\"\npanic: order 1042 has no line items\n\ngoroutine 1 [running]:\nmain.main()\n\t/src/main.go:9 +0x2b\n")]
    [InlineData("panic: order 1042 has no line items\n\ngoroutine 1 [running]:\nthe importer stopped\n")]
    [InlineData("panic: order 1042 has no line items\n\ngoroutine 1 [running]:\n")] // a header with no frames
    [InlineData("panic: order 1042 has no line items\nexit status 2\nrestarting")]
    [InlineData("panic: \nexit status 2\n")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_but_the_whole_shape_is_not_a_crash(string? body)
    {
        Assert.Null(GoCrash.Parse(body));
    }
}
