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
/// Without either, a span groups by name and status message and a log by category and normalized body (TOBS-42).
/// </remarks>
public static class IssueGrouping
{
    /// <summary>The Issue key of an ERROR-status span (after exception event promotion).</summary>
    public static IssueKey ForSpan(ParsedSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        var type = ExceptionType(span.Attributes)
                   ?? ExceptionTypeName.FromErrorType(span.Attributes.GetValueOrDefault(ResourceKeys.ErrorType));
        return new IssueKey(type, type ?? span.Name, type ?? $"{span.Name}|{span.StatusMessage}");
    }

    /// <summary>The Issue key of an error-severity log record.</summary>
    public static IssueKey ForLog(ParsedLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        var type = ExceptionType(log.Attributes);
        // Group by error CLASS: the fingerprint is over the category + the literal-parameterized message, so repeated
        // occurrences collapse into one Issue (TOBS-42). Title keeps a readable sample line.
        return type is not null
            ? new IssueKey(type, type, type)
            : new IssueKey(null, LogGrouping.Title(log.Body),
                LogGrouping.Key(log.Body, log.Attributes.GetValueOrDefault(ResourceKeys.LogCategory)));
    }

    private static string? ExceptionType(IReadOnlyDictionary<string, string> attributes) =>
        ExceptionTypeName.Canonical(
            attributes.GetValueOrDefault(ResourceKeys.ExceptionType),
            attributes.GetValueOrDefault(ResourceKeys.ExceptionStacktrace));
}
