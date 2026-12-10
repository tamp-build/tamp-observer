using Tamp.Observer.Domain;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// TOBS-247: an unrecovered Go panic as the runtime writes it to stderr, read from a log body for its type, message and
/// panicking goroutine's stack; and anything that is not the whole shape, prose mentioning a panic included, read as
/// nothing. TOBS-248: the runtime's fatal errors the same way, typed by message class. Fast lane.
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

    [Fact]
    public void A_deep_panic_stack_with_elided_frames_is_read()
    {
        var crash = GoCrash.Parse(
            "panic: order 1042 has no line items\n\n" +
            "goroutine 1 [running]:\n" +
            "example.com/orders/internal/importer.walk(0xc000014090)\n\t/src/internal/importer/walk.go:12 +0x1b4\n" +
            "...1204 frames elided...\n" +
            "main.main()\n\t/src/cmd/importer/main.go:18 +0x45\n");

        Assert.Equal("importer.walk", ExceptionStack.ThrowSiteOf(crash!.Stacktrace)!.Function);
        Assert.Contains("...1204 frames elided...\n", crash.Stacktrace, StringComparison.Ordinal);
    }

    // ---- fatal errors (TOBS-248) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_deadlock_is_typed_by_its_class_and_sited_in_the_first_goroutine(bool goRun)
    {
        var crash = GoCrash.Parse(NonDotnetExceptions.GoFatalDeadlock(goRun: goRun));

        Assert.NotNull(crash);
        Assert.Equal("fatal error: deadlock", crash.Type);
        Assert.Equal("all goroutines are asleep - deadlock!", crash.Message);
        Assert.Null(crash.GroupingMessage);
        Assert.StartsWith("goroutine 1 [chan receive]:\n", crash.Stacktrace);
        Assert.DoesNotContain("goroutine 18", crash.Stacktrace, StringComparison.Ordinal);
        Assert.Equal(new ThrowSite("example.com/orders/internal/importer.(*Pipeline).Wait", "importer.(*Pipeline).Wait"),
            ExceptionStack.ThrowSiteOf(crash.Stacktrace));
    }

    [Theory]
    [InlineData("concurrent map writes")]
    [InlineData("concurrent map read and map write")]
    [InlineData("concurrent map iteration and map write")]
    public void A_concurrent_map_access_is_one_class_sited_past_the_runtime_s_frame(string message)
    {
        var crash = GoCrash.Parse(NonDotnetExceptions.GoFatalConcurrentMapWrites(message: message));

        Assert.Equal("fatal error: concurrent map access", crash!.Type);
        Assert.Equal(message, crash.Message);
        Assert.Null(crash.GroupingMessage);
        Assert.Equal("cache.(*Prices).Put", ExceptionStack.ThrowSiteOf(crash.Stacktrace)!.Function);
    }

    [Fact]
    public void A_stack_overflow_reads_past_its_diagnostics_and_runtime_stack_to_the_overflowing_goroutine()
    {
        var crash = GoCrash.Parse(NonDotnetExceptions.GoFatalStackOverflow());

        Assert.NotNull(crash);
        Assert.Equal("fatal error: stack overflow", crash.Type);
        Assert.Equal("stack overflow", crash.Message);
        Assert.StartsWith("goroutine 1 gp=0xc0000021c0 m=0 mp=0x5c3a20 [running]:\n", crash.Stacktrace);
        Assert.DoesNotContain(" fp=", crash.Stacktrace, StringComparison.Ordinal);
        Assert.DoesNotContain("goroutine 2 ", crash.Stacktrace, StringComparison.Ordinal);
        Assert.Equal("catalog.(*Node).depth", ExceptionStack.ThrowSiteOf(crash.Stacktrace)!.Function);
    }

    [Fact]
    public void An_out_of_memory_throw_is_sited_in_the_app_frame_below_the_allocator()
    {
        var crash = GoCrash.Parse(NonDotnetExceptions.GoFatalOutOfMemory());

        Assert.Equal("fatal error: out of memory", crash!.Type);
        Assert.Equal("out of memory", crash.Message);
        Assert.Equal("export.(*Writer).buffer", ExceptionStack.ThrowSiteOf(crash.Stacktrace)!.Function);
    }

    [Fact]
    public void An_unlock_of_an_unlocked_mutex_is_sited_in_the_caller_of_unlock()
    {
        var crash = GoCrash.Parse(NonDotnetExceptions.GoFatalUnlockOfUnlockedMutex());

        Assert.Equal("fatal error: unlock of unlocked mutex", crash!.Type);
        Assert.Equal("sync: unlock of unlocked mutex", crash.Message);
        Assert.Equal("ledger.(*Book).Close", ExceptionStack.ThrowSiteOf(crash.Stacktrace)!.Function);
    }

    [Theory]
    [InlineData("all goroutines are asleep - deadlock!", "fatal error: deadlock")]
    [InlineData("no goroutines (main called runtime.Goexit) - deadlock!", "fatal error: deadlock")]
    [InlineData("concurrent map writes", "fatal error: concurrent map access")]
    [InlineData("concurrent map clone and map write", "fatal error: concurrent map access")]
    [InlineData("small map with no empty slot (concurrent map writes?)", "fatal error: concurrent map access")]
    [InlineData("out of memory", "fatal error: out of memory")]
    [InlineData("runtime: out of memory", "fatal error: out of memory")]
    [InlineData("runtime: cannot allocate memory", "fatal error: out of memory")]
    [InlineData("out of memory allocating heap arena map", "fatal error: out of memory")]
    [InlineData("stack overflow", "fatal error: stack overflow")]
    [InlineData("unexpected signal during runtime execution", "fatal error: unexpected signal")]
    [InlineData("sync: unlock of unlocked mutex", "fatal error: unlock of unlocked mutex")]
    [InlineData("sync: RUnlock of unlocked RWMutex", "fatal error: unlock of unlocked mutex")]
    [InlineData("sync: Unlock of unlocked RWMutex", "fatal error: unlock of unlocked mutex")]
    [InlineData("checkptr: pointer arithmetic result points to invalid allocation", GoCrash.FatalErrorType)]
    [InlineData("go of nil func value", GoCrash.FatalErrorType)]
    [InlineData("Stack overflow", GoCrash.FatalErrorType)]
    public void A_fatal_error_message_names_its_class(string message, string type)
    {
        Assert.Equal(type, GoCrash.TypeOfFatal(message));
    }

    [Fact]
    public void An_unclassified_fatal_error_groups_by_its_message()
    {
        var crash = GoCrash.Parse("fatal error: go of nil func value\n\ngoroutine 1 [running]:\nmain.main()\n\t/src/main.go:9 +0x2b\nexit status 2\n");

        Assert.Equal(GoCrash.FatalErrorType, crash!.Type);
        Assert.Equal("go of nil func value", crash.GroupingMessage);
    }

    [Fact]
    public void An_unexpected_signal_qualifies_by_its_signal_line_and_a_fatal_with_no_traceback_by_its_exit_status()
    {
        var signal = GoCrash.Parse(
            "fatal error: unexpected signal during runtime execution\n" +
            "[signal SIGSEGV: segmentation violation code=0x1 addr=0x0 pc=0x45e2a1]\n\n" +
            "goroutine 1 gp=0xc000002380 m=0 mp=0x5c3a20 [syscall]:\n" +
            "runtime.cgocall(0x4a1b20, 0xc000067f20)\n\t/usr/local/go/src/runtime/cgocall.go:167 +0x4b fp=0xc000067ef8 sp=0xc000067ec0 pc=0x40c38b\n" +
            "example.com/orders/internal/codec._Cfunc_decode(0x0)\n\t_cgo_gotypes.go:61 +0x47 fp=0xc000067f20 sp=0xc000067ef8 pc=0x4a1a27\n");
        var exit = GoCrash.Parse("fatal error: all goroutines are asleep - deadlock!\nexit status 2\n");

        Assert.Equal("fatal error: unexpected signal", signal!.Type);
        Assert.Equal("codec._Cfunc_decode", ExceptionStack.ThrowSiteOf(signal.Stacktrace)!.Function);
        Assert.Equal("fatal error: deadlock", exit!.Type);
        Assert.Null(exit.Stacktrace);
    }

    [Fact]
    public void A_throw_with_only_a_runtime_stack_is_sited_by_it()
    {
        var crash = GoCrash.Parse(
            "fatal error: runtime: cannot allocate memory\n\n" +
            "runtime stack:\n" +
            "runtime.throw({0x4b8d0c?, 0x0?})\n\t/usr/local/go/src/runtime/panic.go:1094 +0x48 fp=0x7ffd2c1e57f0 sp=0x7ffd2c1e57c0 pc=0x46964d\n" +
            "runtime.persistentalloc1(0x4000, 0x0, 0x5c4f28)\n\t/usr/local/go/src/runtime/malloc.go:1969 +0x2a5 fp=0x7ffd2c1e5850 sp=0x7ffd2c1e57f0 pc=0x41a2c5\n");

        Assert.Equal("fatal error: out of memory", crash!.Type);
        Assert.StartsWith("runtime stack:\n", crash.Stacktrace);
        Assert.Equal("runtime.throw", ExceptionStack.ThrowSiteOf(crash.Stacktrace)!.Function);
    }

    [Fact]
    public void A_multi_line_fatal_message_is_joined_without_its_indent()
    {
        var crash = GoCrash.Parse("fatal error: first line\n\tsecond line\nexit status 2\n");

        Assert.Equal("first line\nsecond line", crash!.Message);
    }

    [Theory]
    [InlineData("fatal error: all goroutines are asleep - deadlock!")] // GOTRACEBACK=none: one line, nothing else
    [InlineData("fatal error: concurrent map writes\nretrying in 5s")]
    [InlineData("runtime: goroutine stack exceeds 1000000000-byte limit\nfatal error: stack overflow")]
    [InlineData("runtime: goroutine stack exceeds 1000000000-byte limit\n\ngoroutine 1 [running]:\nmain.main()\n\t/src/main.go:9 +0x2b\n")]
    [InlineData("runtime: started\nlevel=info msg=ready\nfatal error: stack overflow\nexit status 2\n")]
    [InlineData("level=error msg=\"worker died\"\nfatal error: concurrent map writes\n\ngoroutine 1 [running]:\nmain.main()\n\t/src/main.go:9 +0x2b\n")]
    [InlineData("fatal error: stack overflow\n\nruntime stack:\nnot a frame\n")]
    [InlineData("fatal error: \nexit status 2\n")]
    [InlineData("the importer hit a fatal error: disk full")]
    public void Anything_but_the_whole_fatal_error_shape_is_not_a_crash(string body)
    {
        Assert.Null(GoCrash.Parse(body));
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
