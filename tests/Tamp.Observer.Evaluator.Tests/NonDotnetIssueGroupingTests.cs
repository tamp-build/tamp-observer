using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-243: exceptions from the Java, Python, Node.js and Go OTel SDKs group into Issues by type and throw site. The
/// fingerprint holds when only line numbers or the message's ids change (a redeploy of the same bug), differs for a
/// different throw site, and the title says what and where. .NET and browser exceptions keep grouping by type alone,
/// byte for byte. Pure unit tests (no containers).
/// </summary>
public sealed class NonDotnetIssueGroupingTests
{
    private static readonly Guid ServiceId = Guid.Parse("6f1d2c3b-0a9e-4d8c-b7a6-5e4f3d2c1b0a");

    /// <summary>Per language: an occurrence, the same bug after a redeploy (lines moved, other ids in the message), and
    /// the same type thrown from a different site.</summary>
    private static (ExceptionFixture First, ExceptionFixture Redeployed, ExceptionFixture OtherSite) Cases(string language) => language switch
    {
        "java" => (NonDotnetExceptions.Java(), NonDotnetExceptions.Java(shipLine: 93, orderId: "77"), NonDotnetExceptions.Java(otherSite: true)),
        "python" => (NonDotnetExceptions.Python(), NonDotnetExceptions.Python(raiseLine: 52, orderId: "77"), NonDotnetExceptions.Python(otherSite: true)),
        "node" => (NonDotnetExceptions.Node(), NonDotnetExceptions.Node(line: 26, property: "subtotal"), NonDotnetExceptions.Node(otherSite: true)),
        "go" => (NonDotnetExceptions.Go(), NonDotnetExceptions.Go(line: 61, orderId: "77"), NonDotnetExceptions.Go(otherSite: true)),
        _ => throw new ArgumentOutOfRangeException(nameof(language)),
    };

    [Theory]
    [InlineData("java")]
    [InlineData("python")]
    [InlineData("node")]
    [InlineData("go")]
    public void The_same_bug_redeployed_keeps_its_fingerprint(string language)
    {
        var (first, redeployed, _) = Cases(language);
        Assert.NotEqual(first.Stacktrace, redeployed.Stacktrace);
        Assert.NotEqual(first.Message, redeployed.Message);

        Assert.Equal(Fingerprint(SpanKey(first)), Fingerprint(SpanKey(redeployed)));
        Assert.Equal(Fingerprint(LogKey(first)), Fingerprint(LogKey(redeployed)));
    }

    [Theory]
    [InlineData("java")]
    [InlineData("python")]
    [InlineData("node")]
    [InlineData("go")]
    public void A_different_throw_site_is_a_different_issue(string language)
    {
        var (first, _, otherSite) = Cases(language);
        Assert.Equal(first.Type, otherSite.Type);
        Assert.Equal(first.Message, otherSite.Message);

        Assert.NotEqual(Fingerprint(SpanKey(first)), Fingerprint(SpanKey(otherSite)));
    }

    [Theory]
    [InlineData("java")]
    [InlineData("python")]
    [InlineData("node")]
    [InlineData("go")]
    public void A_span_and_a_log_of_one_exception_share_an_issue(string language)
    {
        var (first, _, _) = Cases(language);

        Assert.Equal(SpanKey(first), LogKey(first));
    }

    [Theory]
    [InlineData("java", "java.lang.IllegalStateException in OrderService.ship")]
    [InlineData("python", "orders.service.OrderNotFound in ship")]
    [InlineData("node", "TypeError in computeTotals")]
    public void A_typed_exception_is_titled_by_type_and_throw_site(string language, string title)
    {
        var fixture = language switch
        {
            "java" => NonDotnetExceptions.Java(),
            "python" => NonDotnetExceptions.Python(),
            _ => NonDotnetExceptions.Node(),
        };

        var key = SpanKey(fixture);

        Assert.Equal(fixture.Type, key.ErrorType);
        Assert.Equal(title, key.Title);
    }

    [Fact]
    public void The_keys_name_the_type_and_the_site_without_lines()
    {
        Assert.Equal("java.lang.IllegalStateException|frame:com.example.orders.OrderService.ship", SpanKey(NonDotnetExceptions.Java()).GroupingKey);
        Assert.Equal("orders.service.OrderNotFound|frame:service.py:ship", SpanKey(NonDotnetExceptions.Python()).GroupingKey);
        Assert.Equal("TypeError|frame:totals.js:computeTotals", SpanKey(NonDotnetExceptions.Node()).GroupingKey);
        Assert.Equal("runtime.boundsError|frame:example.com/orders/internal/pricing.Discount", SpanKey(NonDotnetExceptions.GoPanic()).GroupingKey);
    }

    [Fact]
    public void A_go_error_with_a_stack_groups_by_site_and_message_and_is_titled_by_its_message()
    {
        var key = SpanKey(NonDotnetExceptions.Go());

        Assert.Equal("*fmt.wrapError", key.ErrorType);
        Assert.Equal("*fmt.wrapError|frame:example.com/orders/internal/service.(*OrderService).Ship|message:ship order #: load: sql: no rows in result set", key.GroupingKey);
        Assert.Equal("ship order 1042: load: sql: no rows in result set", key.Title);
    }

    [Fact]
    public void Two_go_errors_recorded_at_one_site_stay_apart_by_message()
    {
        var notFound = NonDotnetExceptions.Go();
        var timeout = notFound with { Message = "ship order 1042: load: context deadline exceeded" };

        Assert.NotEqual(Fingerprint(SpanKey(notFound)), Fingerprint(SpanKey(timeout)));
    }

    [Theory]
    [InlineData("payment a1b2c3d4 declined", "payment 9f8e7d6c declined", true)]
    [InlineData("payment a1b2c3d4 declined", "inventory exhausted for sku 77", false)]
    public void A_go_error_without_a_stack_groups_by_type_and_message(string first, string second, bool same)
    {
        var a = SpanKey(NonDotnetExceptions.GoNoStack(first));
        var b = SpanKey(NonDotnetExceptions.GoNoStack(second));

        Assert.Equal("*errors.errorString", a.ErrorType);
        Assert.Equal(first, a.Title);
        Assert.Equal(same, a.Fingerprint(ServiceId) == b.Fingerprint(ServiceId));
    }

    [Fact]
    public void A_recovered_go_panic_is_titled_by_type_and_where_it_panicked()
    {
        var first = SpanKey(NonDotnetExceptions.GoPanic());
        var redeployed = SpanKey(NonDotnetExceptions.GoPanic(line: 48, index: 9));

        Assert.Equal("runtime.boundsError in pricing.Discount", first.Title);
        Assert.Equal(first, redeployed with { Title = first.Title });
    }

    [Fact]
    public void A_python_exception_raised_in_the_standard_library_groups_by_the_app_s_call()
    {
        var first = SpanKey(NonDotnetExceptions.PythonStdlib());
        var redeployed = SpanKey(NonDotnetExceptions.PythonStdlib(callLine: 15, column: "9"));

        Assert.Equal("json.decoder.JSONDecodeError in parse_order", first.Title);
        Assert.Equal(first.GroupingKey, redeployed.GroupingKey);
    }

    [Fact]
    public void A_node_system_error_groups_by_its_code_and_innermost_frame()
    {
        var first = SpanKey(NonDotnetExceptions.NodeSystemError());
        var other = SpanKey(NonDotnetExceptions.NodeSystemError("10.0.0.9:6379"));

        Assert.Equal("ECONNREFUSED", first.ErrorType);
        Assert.Equal(first, other);
    }

    // ---- unchanged ----

    [Fact]
    public void A_dotnet_exception_keeps_its_type_only_fingerprint_byte_for_byte()
    {
        var ex = Thrown(new InvalidOperationException("the cart is empty"));
        var expected = new IssueKey("System.InvalidOperationException", "System.InvalidOperationException", "System.InvalidOperationException");

        var span = IssueGrouping.ForSpan(Span(("exception.type", ex.GetType().FullName!), ("exception.message", ex.Message),
            ("exception.stacktrace", ex.ToString())));
        var log = IssueGrouping.ForLog(Log(("exception.type", ex.GetType().Name), ("exception.message", ex.Message),
            ("exception.stacktrace", ex.ToString())));

        Assert.Equal(expected, span);
        Assert.Equal(expected, log);
        // The value stored on every existing Issue of this type in this Service, pinned as a literal.
        Assert.Equal("a2e160bc493588cbbac0bd1de3b44d22", span.Fingerprint(ServiceId));
    }

    [Fact]
    public void A_dotnet_stack_without_line_info_still_groups_by_type_alone()
    {
        const string stack = "Shop.CartException: empty\n   at Shop.Cart.Checkout()\n   at Shop.Api.Program.Main(String[] args)";

        Assert.Equal(new IssueKey("Shop.CartException", "Shop.CartException", "Shop.CartException"),
            IssueGrouping.ForSpan(Span(("exception.type", "Shop.CartException"), ("exception.stacktrace", stack))));
    }

    [Fact]
    public void A_browser_exception_keeps_its_type_only_fingerprint()
    {
        const string stack = "TypeError: x is undefined\n    at renderCart (https://shop.example/assets/app.3f2a.js:120:15)";

        var key = IssueGrouping.ForSpan(Span(("exception.type", "TypeError"), ("exception.message", "x is undefined"), ("exception.stacktrace", stack)));

        Assert.Equal(new IssueKey("TypeError", "TypeError", "TypeError"), key);
        Assert.Equal("83f0aac29620025092ffc1d371ee03c8", key.Fingerprint(ServiceId));
    }

    private static string Fingerprint(IssueKey key) => key.Fingerprint(ServiceId);

    private static IssueKey SpanKey(ExceptionFixture f) => IssueGrouping.ForSpan(Span(Attributes(f)));

    private static IssueKey LogKey(ExceptionFixture f) => IssueGrouping.ForLog(Log(Attributes(f)));

    private static (string, string)[] Attributes(ExceptionFixture f)
    {
        var attrs = new List<(string, string)> { ("exception.type", f.Type), ("exception.message", f.Message) };
        if (f.Stacktrace is not null)
            attrs.Add(("exception.stacktrace", f.Stacktrace));
        return [.. attrs];
    }

    private static ParsedSpan Span(params (string Key, string Value)[] attrs) =>
        new("t", "s", null, "POST /orders/ship", 1, 1000, 1100, 2, null, attrs.ToDictionary(a => a.Key, a => a.Value));

    private static ParsedLog Log(params (string Key, string Value)[] attrs) =>
        new(1000, 17, "Error", "request failed", "t", "s", attrs.ToDictionary(a => a.Key, a => a.Value));

    private static Exception Thrown(Exception ex)
    {
        try { throw ex; }
        catch (Exception caught) { return caught; }
    }
}
