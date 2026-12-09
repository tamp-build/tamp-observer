using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-114: an error span and an error log of one exception group into one Issue, whichever attribute and spelling
/// each sender used for the type. Pure unit tests (no containers).
/// </summary>
public sealed class IssueGroupingTests
{
    private static readonly Guid ServiceId = Guid.Parse("6f1d2c3b-0a9e-4d8c-b7a6-5e4f3d2c1b0a");

    [Fact]
    public void A_span_failed_with_error_type_shares_the_fingerprint_of_the_exporter_log_of_its_exception()
    {
        var ex = Thrown(new InvalidOperationException("the cart is empty"));

        // A Blazor Server circuit's event span: Error status and error.type = the full name, no exception recorded.
        var span = Span(("error.type", ex.GetType().FullName!));
        // The circuit's ILogger record as the OTel .NET log exporter writes it: Type.Name and Exception.ToString().
        var log = Log(("exception.type", ex.GetType().Name), ("exception.stacktrace", ex.ToString()),
            ("exception.message", ex.Message));

        var spanKey = IssueGrouping.ForSpan(span);
        var logKey = IssueGrouping.ForLog(log);

        Assert.Equal("System.InvalidOperationException", spanKey.ErrorType);
        Assert.Equal(spanKey, logKey);
        Assert.Equal(spanKey.Fingerprint(ServiceId), logKey.Fingerprint(ServiceId));
        Assert.Equal(IssueFingerprint.Compute(ServiceId, "System.InvalidOperationException"), logKey.Fingerprint(ServiceId));
    }

    [Fact]
    public void A_generic_exception_groups_by_its_open_generic_name_on_spans_and_logs()
    {
        var ex = Thrown(new Failure<string>());
        var open = typeof(Failure<>).FullName!;

        var fromErrorType = IssueGrouping.ForSpan(Span(("error.type", ex.GetType().FullName!)));
        var fromSdkSpan = IssueGrouping.ForSpan(Span(("exception.type", ex.GetType().FullName!)));
        var fromExporterLog = IssueGrouping.ForLog(Log(("exception.type", ex.GetType().Name), ("exception.stacktrace", ex.ToString())));
        var fromConnectorLog = IssueGrouping.ForLog(Log(("exception.type", open), ("exception.stacktrace", ex.ToString())));

        Assert.All([fromErrorType, fromSdkSpan, fromExporterLog, fromConnectorLog], k =>
        {
            Assert.Equal(open, k.ErrorType);
            Assert.Equal(open, k.Title);
            Assert.Equal(open, k.GroupingKey);
        });
    }

    [Theory]
    [InlineData("500")]
    [InlineData("_OTHER")]
    [InlineData("timeout")]
    [InlineData("")]
    public void A_span_whose_error_type_is_not_an_exception_type_groups_by_name_and_status(string errorType)
    {
        var key = IssueGrouping.ForSpan(Span(("error.type", errorType)));

        Assert.Equal(new IssueKey(null, "Event onclick", "Event onclick|boom"), key);
    }

    [Fact]
    public void Exception_type_wins_over_error_type()
    {
        var key = IssueGrouping.ForSpan(Span(("exception.type", "App.CartException"), ("error.type", "System.InvalidOperationException")));

        Assert.Equal("App.CartException", key.ErrorType);
    }

    [Fact]
    public void Untyped_spans_and_logs_group_as_before()
    {
        Assert.Equal(new IssueKey(null, "Event onclick", "Event onclick|boom"), IssueGrouping.ForSpan(Span()));

        var log = Log(("log.category", "db.query"));
        Assert.Equal(new IssueKey(null, LogGrouping.Title(log.Body), LogGrouping.Key(log.Body, "db.query")), IssueGrouping.ForLog(log));
    }

    [Theory]
    [InlineData("payment a1b2c3d4 rejected", "payment 9f8e7d6c rejected")]
    [InlineData("order 1042 failed after 3 tries", "order 77 failed after 12 tries")]
    [InlineData("request 3f2b1c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d timed out", "request 0e1f2a3b-4c5d-4e6f-8a7b-9c8d7e6f5a4b timed out")]
    [InlineData("upstream returned 0x1F at offset 0x40", "upstream returned 0xA0 at offset 0x2")]
    public void Untyped_spans_whose_status_messages_differ_only_by_ids_share_one_Issue(string first, string second)
    {
        var a = IssueGrouping.ForSpan(StatusSpan("POST /api/pay", first));
        var b = IssueGrouping.ForSpan(StatusSpan("POST /api/pay", second));

        Assert.Null(a.ErrorType);
        Assert.Equal(a.GroupingKey, b.GroupingKey);
        Assert.Equal(a.Fingerprint(ServiceId), b.Fingerprint(ServiceId));
        Assert.Equal("POST /api/pay", a.Title);
    }

    [Fact]
    public void Untyped_spans_with_different_status_wording_stay_separate()
    {
        var declined = IssueGrouping.ForSpan(StatusSpan("POST /api/pay", "payment a1b2c3d4 declined"));
        var rejected = IssueGrouping.ForSpan(StatusSpan("POST /api/pay", "payment a1b2c3d4 rejected"));

        Assert.NotEqual(declined.GroupingKey, rejected.GroupingKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_span_without_a_status_message_keeps_its_old_key(string? message)
    {
        Assert.Equal("POST /api/pay|", IssueGrouping.ForSpan(StatusSpan("POST /api/pay", message)).GroupingKey);
    }

    [Theory]
    [InlineData("cache deadbeef miss")]
    [InlineData("facade decade failed")]
    public void Words_made_only_of_hex_letters_are_not_treated_as_ids(string message)
    {
        Assert.Equal(message, LogGrouping.Normalize(message));
    }

    [Fact]
    public void A_log_never_reads_error_type()
    {
        var key = IssueGrouping.ForLog(Log(("error.type", "System.InvalidOperationException")));

        Assert.Null(key.ErrorType);
    }

    private static ParsedSpan Span(params (string Key, string Value)[] attrs) =>
        new("t", "s", null, "Event onclick", 1, 1000, 1100, 2, "boom", attrs.ToDictionary(a => a.Key, a => a.Value));

    private static ParsedSpan StatusSpan(string name, string? statusMessage) =>
        new("t", "s", null, name, 1, 1000, 1100, 2, statusMessage, new Dictionary<string, string>());

    private static ParsedLog Log(params (string Key, string Value)[] attrs) =>
        new(1000, 17, "Error", "Unhandled exception in circuit 'abc123'.", "t", "s", attrs.ToDictionary(a => a.Key, a => a.Value));

    private static Exception Thrown(Exception ex)
    {
        try { throw ex; }
        catch (Exception caught) { return caught; }
    }

    private sealed class Failure<T> : Exception;
}
