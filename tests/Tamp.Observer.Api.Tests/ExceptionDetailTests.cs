using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Tests.Shared;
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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void An_anonymous_Java_class_with_no_type_reads_as_the_binary_name_its_stack_trace_states(int classNumber)
    {
        var java = NonDotnetExceptions.JavaAnonymous(classNumber);
        Assert.Null(java.Type);

        var detail = new ExceptionDetail(java.Type, java.Message, java.Stacktrace);

        Assert.Equal($"com.example.orders.OrderService${classNumber}", detail.Type);
        Assert.Equal(java.Stacktrace, detail.Stacktrace);
    }

    [Fact]
    public void A_recorded_Java_type_is_shown_as_recorded_not_as_the_stack_names_it()
    {
        var nested = NonDotnetExceptions.JavaNested();

        Assert.Equal("com.example.orders.OrderService.ShipmentRejected", new ExceptionDetail(nested.Type, nested.Message, nested.Stacktrace).Type);
    }

    [Fact]
    public void A_typeless_exception_from_any_other_stack_stays_typeless()
    {
        foreach (var fixture in new[]
                 {
                     NonDotnetExceptions.Python(), NonDotnetExceptions.Node(), NonDotnetExceptions.Go(),
                     NonDotnetExceptions.GoPanic(),
                 })
            Assert.Null(new ExceptionDetail(null, fixture.Message, fixture.Stacktrace).Type);
        Assert.Null(new ExceptionDetail(null, "m", "com.example.orders.OrderService$1: not a stack").Type);
    }

    // ---- a Go crash dump collected as a log body (TOBS-248) ----

    [Fact]
    public void A_go_panic_log_with_no_exception_attributes_reads_its_type_message_and_stack_from_the_body()
    {
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        var body = NonDotnetExceptions.GoCrashIndexOutOfRange(goRun: true);

        var detail = ExceptionDetail.Of(null, null, null, body, service, version);

        Assert.Equal("runtime.boundsError", detail.Type);
        Assert.Equal("runtime error: index out of range [5] with length 3", detail.Message);
        Assert.Equal(GoCrash.Parse(body)!.Stacktrace, detail.Stacktrace);
        Assert.StartsWith("goroutine 34 [running]:\n", detail.Stacktrace);
        Assert.Equal((service, version), (detail.ServiceId, detail.VersionId));
    }

    [Fact]
    public void A_go_fatal_error_log_reads_as_its_class_and_message_with_the_frame_addresses_removed()
    {
        var detail = ExceptionDetail.Of(null, null, null, NonDotnetExceptions.GoFatalStackOverflow(), null, null);

        Assert.Equal("fatal error: stack overflow", detail.Type);
        Assert.Equal("stack overflow", detail.Message);
        Assert.StartsWith("goroutine 1 gp=0xc0000021c0 m=0 mp=0x5c3a20 [running]:\n", detail.Stacktrace);
        Assert.DoesNotContain(" fp=", detail.Stacktrace, StringComparison.Ordinal);
    }

    [Fact]
    public void Any_recorded_exception_attribute_wins_over_the_body()
    {
        var body = NonDotnetExceptions.GoCrashPanicString();

        Assert.Equal(new ExceptionDetail(null, "order 1042 has no line items", null),
            ExceptionDetail.Of(null, "order 1042 has no line items", null, body));
        Assert.Equal(new ExceptionDetail("*errors.errorString", null, null),
            ExceptionDetail.Of("*errors.errorString", null, null, body));
        Assert.Equal(new ExceptionDetail(null, null, "goroutine 1 [running]:\nmain.main()\n\t/src/main.go:9 +0x2b\n"),
            ExceptionDetail.Of(null, null, "goroutine 1 [running]:\nmain.main()\n\t/src/main.go:9 +0x2b\n", body));
    }

    [Fact]
    public void A_span_or_a_log_whose_body_is_not_a_crash_keeps_its_attributes_as_stored()
    {
        Assert.Equal(new ExceptionDetail(null, null, null), ExceptionDetail.Of(null, null, null, null));
        Assert.Equal(new ExceptionDetail(null, null, null), ExceptionDetail.Of(null, null, null, NonDotnetExceptions.GoPanicProse));
        Assert.Equal(new ExceptionDetail(null, null, null), ExceptionDetail.Of(null, null, null, "fatal error: concurrent map writes"));
        Assert.Equal(new ExceptionDetail("App.Errors.BoomException", "it broke", ExporterStack),
            ExceptionDetail.Of("BoomException", "it broke", ExporterStack, "request failed"));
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
