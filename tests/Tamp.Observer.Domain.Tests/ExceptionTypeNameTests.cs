using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// TOBS-114: every spelling of one exception class reduces to one grouping name, and an OTel <c>error.type</c> counts
/// as an exception type only when it is one. Fast lane.
/// </summary>
public sealed class ExceptionTypeNameTests
{
    private const string CoreLib = "System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e";

    [Theory]
    [InlineData("System.InvalidOperationException", "System.InvalidOperationException")]
    [InlineData("App.Outer+Inner", "App.Outer+Inner")]
    [InlineData("App.Outer`1+Inner", "App.Outer`1+Inner")]
    [InlineData("App.Failure`1", "App.Failure`1")]
    [InlineData("App.Failure`1[[System.String, " + CoreLib + "]]", "App.Failure`1")]
    [InlineData("App.Failure`1[System.String]", "App.Failure`1")]
    [InlineData("java.net.UnknownHostException", "java.net.UnknownHostException")]
    public void An_error_type_that_names_an_exception_type_is_that_type(string errorType, string expected) =>
        Assert.Equal(expected, ExceptionTypeName.FromErrorType(errorType));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("500")]
    [InlineData("404")]
    [InlineData("_OTHER")]
    [InlineData("timeout")]
    [InlineData("name_resolution_error")]
    [InlineData("server_certificate_invalid")]
    [InlineData("InvalidOperationException")]
    [InlineData("System.Invalid Operation")]
    [InlineData("System.InvalidOperationException ")]
    [InlineData("tls.handshake.failed")]
    [InlineData("1.2.3")]
    [InlineData("App.Failure[[System.String]]")]
    [InlineData(".InvalidOperationException")]
    [InlineData("System.")]
    public void Other_error_types_are_not_exception_types(string? errorType) =>
        Assert.Null(ExceptionTypeName.FromErrorType(errorType));

    [Fact]
    public void The_real_full_name_of_a_generic_exception_reads_as_its_open_generic_name()
    {
        var fullName = typeof(Failure<string>).FullName!;
        Assert.Contains("[[", fullName);

        Assert.Equal(typeof(Failure<>).FullName, ExceptionTypeName.FromErrorType(fullName));
        Assert.Equal(typeof(Failure<>).FullName, ExceptionTypeName.Canonical(fullName, null));
    }

    [Theory]
    [InlineData("System.Collections.Generic.List`1[[System.Int32, " + CoreLib + "]]", "System.Collections.Generic.List`1")]
    [InlineData("App.Failure`2[[System.String, " + CoreLib + "],[System.Collections.Generic.List`1[[System.Int32, " + CoreLib + "]], " + CoreLib + "]]", "App.Failure`2")]
    [InlineData("App.Failure`1[System.String]", "App.Failure`1")]
    [InlineData("App.Failure`1", "App.Failure`1")]
    [InlineData("App.Failure[[System.String]]", "App.Failure[[System.String]]")]
    [InlineData("App.Failure`1[[System.String]", "App.Failure`1[[System.String]")]
    [InlineData("TypeError", "TypeError")]
    [InlineData("", "")]
    public void Open_generic_strips_only_a_closed_generics_arguments(string type, string expected) =>
        Assert.Equal(expected, ExceptionTypeName.OpenGeneric(type));

    [Fact]
    public void A_short_name_takes_the_full_name_its_stack_trace_states()
    {
        // What the OTel .NET log exporter sends: Type.Name, and Exception.ToString() as the stack trace.
        var ex = Thrown(new InvalidOperationException("the cart is empty"));
        Assert.Equal("System.InvalidOperationException", ExceptionTypeName.Canonical(ex.GetType().Name, ex.ToString()));
    }

    [Fact]
    public void A_short_generic_or_nested_name_takes_the_full_open_generic_name()
    {
        var generic = Thrown(new Failure<string>());
        Assert.Equal(typeof(Failure<>).FullName, ExceptionTypeName.Canonical(generic.GetType().Name, generic.ToString()));

        var nested = Thrown(new Nested.Inner());
        Assert.Equal(typeof(Nested.Inner).FullName, ExceptionTypeName.Canonical(nested.GetType().Name, nested.ToString()));
    }

    [Theory]
    [InlineData("TypeError", "TypeError: x is undefined\n    at render (app.js:10:5)")]
    [InlineData("ValueError", "Traceback (most recent call last):\n  File \"app.py\", line 3")]
    [InlineData("TimeoutException", "System.InvalidOperationException: not the same type")]
    [InlineData("InvalidOperationException", null)]
    [InlineData("InvalidOperationException", "")]
    [InlineData("InvalidOperationException", "InvalidOperationException: no namespace")]
    [InlineData("", "System.InvalidOperationException: empty type")]
    public void A_short_name_is_kept_when_the_stack_trace_does_not_name_it(string type, string? stack) =>
        Assert.Equal(type, ExceptionTypeName.Canonical(type, stack));

    [Fact]
    public void A_full_name_is_never_replaced_by_the_stack_trace()
    {
        Assert.Equal("App.TimeoutException",
            ExceptionTypeName.Canonical("App.TimeoutException", "System.TimeoutException: elsewhere"));
        Assert.Null(ExceptionTypeName.Canonical(null, "System.TimeoutException: no type"));
    }

    [Fact]
    public void A_span_and_a_log_of_one_exception_share_a_name_however_each_sender_spells_it()
    {
        foreach (var ex in new Exception[] { Thrown(new InvalidOperationException("x")), Thrown(new Failure<int>()), Thrown(new Nested.Inner()) })
        {
            var type = ex.GetType();
            var connector = (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName;
            var names = new[]
            {
                ExceptionTypeName.FromErrorType(type.FullName),                 // a framework's error.type on a span
                ExceptionTypeName.Canonical(type.FullName, null),               // OTel Activity.AddException
                ExceptionTypeName.Canonical(type.ToString(), null),             // Type.ToString() spelling
                ExceptionTypeName.Canonical(type.Name, ex.ToString()),          // the OTel .NET log exporter
                ExceptionTypeName.Canonical(connector, ex.ToString()),          // the tamp connector
            };
            Assert.All(names, n => Assert.Equal(connector, n));
        }
    }

    private static Exception Thrown(Exception ex)
    {
        try { throw ex; }
        catch (Exception caught) { return caught; }
    }

    private sealed class Failure<T> : Exception;

    [Fact]
    public void An_overlong_or_pathological_value_is_not_a_type_name()
    {
        var longName = "App." + new string('A', ExceptionTypeName.MaxTypeNameLength);
        var pathological = string.Concat(Enumerable.Repeat("a.", 200)) + "!";

        Assert.Null(ExceptionTypeName.FromErrorType(longName));
        Assert.Null(ExceptionTypeName.FromErrorType(pathological));
        Assert.Equal("App.Ok", ExceptionTypeName.FromErrorType("App.Ok"));
    }

    [Theory]
    [InlineData("java.lang.IllegalStateException", "java.lang.IllegalStateException")]
    [InlineData("com.example.Outer.Inner", "com.example.Outer.Inner")]           // getCanonicalName
    [InlineData("com.example.Outer$Inner", "com.example.Outer.Inner")]           // getName
    [InlineData("com.example.Outer$Middle$Inner", "com.example.Outer.Middle.Inner")]
    [InlineData("com.example.Outer$1", "com.example.Outer$#")]                   // anonymous
    [InlineData("com.example.Outer$12", "com.example.Outer$#")]
    [InlineData("com.example.Outer$1Rejected", "com.example.Outer$#Rejected")]   // local
    [InlineData("com.example.Outer$1$Inner", "com.example.Outer$#.Inner")]       // nested in an anonymous class
    [InlineData("com.example.Proxy$$Generated$$5f2a", "com.example.Proxy$$Generated$$5f2a")]
    [InlineData("com.example.Holder$", "com.example.Holder$")]                   // a Scala object
    public void A_java_type_is_keyed_in_canonical_form_with_class_numbers_normalized(string type, string expected) =>
        Assert.Equal(expected, ExceptionTypeName.JavaGroupingName(type));

    [Fact]
    public void An_overlong_java_type_is_keyed_as_sent()
    {
        var longName = "com.example.Outer$" + new string('A', ExceptionTypeName.MaxTypeNameLength);

        Assert.Equal(longName, ExceptionTypeName.JavaGroupingName(longName));
    }

    [Theory]
    [InlineData("com.example.Outer$1: order 1042 has no carrier\n\tat com.example.Outer.ship(Outer.java:87)", "com.example.Outer$1")]
    [InlineData("com.example.Outer$Inner\n\tat com.example.Outer.ship(Outer.java:87)", "com.example.Outer$Inner")] // no message
    [InlineData("order 1042 has no carrier\n\tat com.example.Outer.ship(Outer.java:87)", null)]                       // a custom toString()
    [InlineData(null, null)]
    public void A_java_stack_names_its_class_on_its_first_line(string? stacktrace, string? expected) =>
        Assert.Equal(expected, ExceptionTypeName.FromJavaStackTrace(stacktrace));

    private static class Nested
    {
        public sealed class Inner : Exception;
    }
}
