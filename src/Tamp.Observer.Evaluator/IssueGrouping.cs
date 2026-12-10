using Tamp.Observer.Domain;

namespace Tamp.Observer.Evaluator;

/// <summary>Which Issue an error occurrence belongs to: the exception type (null when unknown), the title a new Issue
/// takes, and the grouping key its fingerprint is computed over (ADR 0015).</summary>
public readonly record struct IssueKey(string? ErrorType, string Title, string GroupingKey)
{
    /// <summary>The Issue fingerprint this key gives within <paramref name="serviceId"/>.</summary>
    public string Fingerprint(Guid serviceId) => IssueFingerprint.Compute(serviceId, GroupingKey);
}

/// <summary>
/// Groups ERROR-status spans and error-severity logs into Issues (ADR 0015). One place, so the fingerprint stamped on
/// an occurrence and the Issue it is projected into can never disagree, and so a span and a log of one exception
/// reduce to the same key (TOBS-114).
/// </summary>
/// <remarks>
/// An exception is grouped by its type, spelled one way whatever the sender (<see cref="ExceptionTypeName"/>): the
/// <c>exception.type</c> attribute when present, else, on a span, an <c>error.type</c> that names an exception type.
/// Without either, a span groups by name and normalized status message (TOBS-144) and a log by category and
/// normalized body (TOBS-42).
/// <para>A typed exception from a Java, Python, Go or Node.js sender also groups by its throw site, the innermost
/// in-app frame of its <c>exception.stacktrace</c> without the line (<see cref="ExceptionStack.ThrowSiteOf(string?)"/>),
/// and a Go error, whose type rarely names the error (<see cref="ExceptionTypeName.IsGoErrorType"/>), by its
/// normalized message too (TOBS-243). A .NET or browser exception groups by type alone, as before: every existing .NET
/// fingerprint is unchanged.</para>
/// </remarks>
public static class IssueGrouping
{
    /// <summary>The Issue key of an ERROR-status span (after exception event promotion).</summary>
    public static IssueKey ForSpan(ParsedSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        var type = ExceptionType(span.Attributes)
                   ?? ExceptionTypeName.FromErrorType(span.Attributes.GetValueOrDefault(ResourceKeys.ErrorType));
        return type is not null
            ? Typed(type, span.Attributes)
            : new IssueKey(null, span.Name, $"{span.Name}|{StatusKey(span.StatusMessage)}");
    }

    /// <summary>
    /// A span's status message with its volatile literals parameterized the way a log body is (TOBS-144), so a
    /// message carrying a request or payment id does not mint one Issue per occurrence. An empty message stays empty,
    /// which keeps the key of a span that failed without one unchanged.
    /// </summary>
    internal static string StatusKey(string? statusMessage) =>
        string.IsNullOrWhiteSpace(statusMessage) ? string.Empty : LogGrouping.Normalize(statusMessage);

    /// <summary>The Issue key of an error-severity log record.</summary>
    public static IssueKey ForLog(ParsedLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        var type = ExceptionType(log.Attributes);
        // Group by error CLASS: the fingerprint is over the category + the literal-parameterized message, so repeated
        // occurrences collapse into one Issue (TOBS-42). Title keeps a readable sample line.
        return type is not null
            ? Typed(type, log.Attributes)
            : new IssueKey(null, LogGrouping.Title(log.Body),
                LogGrouping.Key(log.Body, log.Attributes.GetValueOrDefault(ResourceKeys.LogCategory)));
    }

    /// <summary>The longest Issue title built from a type and a throw site.</summary>
    internal const int MaxTitleLength = 200;

    /// <summary>
    /// The key of an exception of <paramref name="type"/>. The type alone, as it always was, unless the stack is a
    /// Java, Python, Go or Node.js one with a throw site, or the type is a Go error type with a message:
    /// <list type="bullet">
    /// <item>key <c>type|frame:site</c>, title <c>type in function</c>, when there is a throw site;</item>
    /// <item><c>|message:normalized message</c> appended for a Go error, titled by the message's first line, since
    /// one Go error type covers every <c>errors.New</c> and one recording site often covers every error a service
    /// returns.</item>
    /// </list>
    /// </summary>
    private static IssueKey Typed(string type, IReadOnlyDictionary<string, string> attributes)
    {
        var site = ExceptionStack.ThrowSiteOf(attributes.GetValueOrDefault(ResourceKeys.ExceptionStacktrace));
        var message = ExceptionTypeName.IsGoErrorType(type) ? attributes.GetValueOrDefault(ResourceKeys.ExceptionMessage) : null;
        var byMessage = !string.IsNullOrWhiteSpace(message);
        if (site is null && !byMessage)
            return new IssueKey(type, type, type);

        var key = type;
        if (site is not null)
            key += "|frame:" + site.Signature;
        if (byMessage)
            key += "|message:" + LogGrouping.Normalize(message);
        var title = byMessage ? LogGrouping.Title(FirstLine(message!)) : $"{type} in {site!.Function}";
        return new IssueKey(type, title.Length <= MaxTitleLength ? title : title[..MaxTitleLength], key);
    }

    private static string FirstLine(string text)
    {
        var trimmed = text.Trim();
        var eol = trimmed.IndexOfAny(['\r', '\n']);
        return eol > 0 ? trimmed[..eol] : trimmed;
    }

    private static string? ExceptionType(IReadOnlyDictionary<string, string> attributes) =>
        ExceptionTypeName.Canonical(
            attributes.GetValueOrDefault(ResourceKeys.ExceptionType),
            attributes.GetValueOrDefault(ResourceKeys.ExceptionStacktrace));
}
