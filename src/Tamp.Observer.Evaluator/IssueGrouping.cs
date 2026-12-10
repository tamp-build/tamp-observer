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
/// <para>A Java type is keyed in canonical form, so a nested exception's span (<c>Outer.Inner</c>) and its log from an
/// appender that writes the binary name (<c>Outer$Inner</c>) share an Issue; and an anonymous or local Java exception,
/// which the SDK records with no <c>exception.type</c>, is typed by the class its stack trace's first line names
/// (TOBS-245). The Issue's type and title keep the name as recorded.</para>
/// <para>An error log with no <c>exception.*</c> attribute whose body is a Go runtime crash dump (<see cref="GoCrash"/>)
/// is keyed as a Go exception of the type, message and stack the dump gives, a panic (TOBS-247) or a fatal error
/// (TOBS-248).</para>
/// </remarks>
public static class IssueGrouping
{
    /// <summary>The Issue key of an ERROR-status span (after exception event promotion).</summary>
    public static IssueKey ForSpan(ParsedSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        var stack = Stack(span.Attributes);
        var type = ExceptionType(span.Attributes)
                   ?? ExceptionTypeName.FromErrorType(span.Attributes.GetValueOrDefault(ResourceKeys.ErrorType))
                   ?? JavaStackType(stack, span.Attributes);
        return type is not null
            ? Typed(type, stack, GoErrorMessage(type, span.Attributes))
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
        var stack = Stack(log.Attributes);
        var type = ExceptionType(log.Attributes) ?? JavaStackType(stack, log.Attributes);
        if (type is not null)
            return Typed(type, stack, GoErrorMessage(type, log.Attributes));
        // A Go program's crash collected from its stderr carries no exception.* attributes, only the runtime's
        // "panic: ..." or "fatal error: ..." dump as its body, which is read for a type, message and stack (TOBS-247,
        // TOBS-248).
        if (!HasExceptionAttributes(log.Attributes) && GoCrash.Parse(log.Body) is { } crash)
            return Typed(crash.Type, ExceptionStack.Parse(crash.Stacktrace), crash.GroupingMessage);
        // Group by error CLASS: the fingerprint is over the category + the literal-parameterized message, so repeated
        // occurrences collapse into one Issue (TOBS-42). Title keeps a readable sample line.
        return new IssueKey(null, LogGrouping.Title(log.Body),
            LogGrouping.Key(log.Body, log.Attributes.GetValueOrDefault(ResourceKeys.LogCategory)));
    }

    private static bool HasExceptionAttributes(IReadOnlyDictionary<string, string> attributes) =>
        attributes.ContainsKey(ResourceKeys.ExceptionType)
        || attributes.ContainsKey(ResourceKeys.ExceptionMessage)
        || attributes.ContainsKey(ResourceKeys.ExceptionStacktrace);

    // A Go error type rarely names the error, so its message is part of the key (TOBS-243).
    private static string? GoErrorMessage(string type, IReadOnlyDictionary<string, string> attributes) =>
        ExceptionTypeName.IsGoErrorType(type) ? attributes.GetValueOrDefault(ResourceKeys.ExceptionMessage) : null;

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
    /// A type from a Java stack is keyed by <see cref="ExceptionTypeName.JavaGroupingName"/> (TOBS-245); the Issue's
    /// type and title keep <paramref name="type"/> as recorded. <paramref name="message"/> is the message the key
    /// groups by, null for any exception but a Go error or a Go crash's <see cref="GoCrash.PanicType"/> or
    /// <see cref="GoCrash.FatalErrorType"/>.
    /// </summary>
    private static IssueKey Typed(string type, ParsedStack stack, string? message)
    {
        var site = ExceptionStack.ThrowSiteOf(stack);
        var byMessage = !string.IsNullOrWhiteSpace(message);
        var keyType = stack.Format == StackFormat.Java ? ExceptionTypeName.JavaGroupingName(type) : type;
        if (site is null && !byMessage)
            return new IssueKey(type, type, keyType);

        var key = keyType;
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

    private static ParsedStack Stack(IReadOnlyDictionary<string, string> attributes) =>
        ExceptionStack.Parse(attributes.GetValueOrDefault(ResourceKeys.ExceptionStacktrace));

    // The Java SDK sets no exception.type for an anonymous or local class, which has no canonical name, but its stack
    // trace still starts with the class's binary name (TOBS-245). Only a Java stack is read this way: a typeless .NET,
    // browser, Python, Node.js or Go exception keeps its span-name or log-body key.
    private static string? JavaStackType(ParsedStack stack, IReadOnlyDictionary<string, string> attributes) =>
        stack.Format == StackFormat.Java
            ? ExceptionTypeName.FromJavaStackTrace(attributes.GetValueOrDefault(ResourceKeys.ExceptionStacktrace))
            : null;

    private static string? ExceptionType(IReadOnlyDictionary<string, string> attributes) =>
        ExceptionTypeName.Canonical(
            attributes.GetValueOrDefault(ResourceKeys.ExceptionType),
            attributes.GetValueOrDefault(ResourceKeys.ExceptionStacktrace));
}
