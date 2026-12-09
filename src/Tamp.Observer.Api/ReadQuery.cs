using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>
/// Query-string validation for the read endpoints (TOBS-146). One rule set, so every read refuses the same mistakes
/// the same way: a 400 validation problem keyed by the parameter at fault, before anything is read. An omitted
/// optional parameter keeps the endpoint's default; only a value that was given and cannot mean anything is refused.
///
/// - A time window must not end before it starts.
/// - A count (limit, hours) must be at least 1. A page size or look-back above the endpoint's documented maximum is
///   served at that maximum, as before.
/// - A bucket count must be within 1..<see cref="MaxBuckets"/>: it sets the shape of the response, so a count the
///   store would silently clamp is refused instead.
/// - A named value (an issue status, a sort, a chart window) must be one the endpoint knows.
/// - A cursor must be one the endpoint handed out.
/// </summary>
public sealed class ReadQuery
{
    /// <summary>The most buckets a series read serves (every store clamps to this).</summary>
    public const int MaxBuckets = 500;

    /// <summary>The OpenTelemetry severity number range a minimum-severity filter is written in.</summary>
    public const int MinSeverityNumber = 1;
    public const int MaxSeverityNumber = 24;

    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public static ReadQuery Check() => new();

    /// <summary>The window [start, end] in Unix nanoseconds: end must not be before start.</summary>
    public ReadQuery Window(long start, long end)
    {
        if (start > end)
            Error("start", "start must not be after end");
        return this;
    }

    /// <summary>A count, when given, is at least 1.</summary>
    public ReadQuery Positive(string name, int? value) =>
        value is { } v && v < 1 ? Error(name, $"{name} must be at least 1") : this;

    /// <summary>A bucket count, when given, is within 1..<see cref="MaxBuckets"/>.</summary>
    public ReadQuery Buckets(int? buckets, string name = "buckets") => Between(name, buckets, 1, MaxBuckets);

    /// <summary>A value, when given, is within [min, max].</summary>
    public ReadQuery Between(string name, int? value, int min, int max) =>
        value is { } v && (v < min || v > max) ? Error(name, $"{name} must be between {min} and {max}") : this;

    /// <summary>A minimum severity, when given, is an OpenTelemetry severity number.</summary>
    public ReadQuery Severity(int? minSeverity) =>
        Between("minSeverity", minSeverity, MinSeverityNumber, MaxSeverityNumber);

    /// <summary>An issue status filter, when given, names a status. <paramref name="status"/> is the parsed value, or
    /// null when none was given (or it was refused).</summary>
    public ReadQuery Status(string? raw, out IssueStatus? status)
    {
        status = null;
        if (string.IsNullOrWhiteSpace(raw))
            return this;
        if (TryParseIssueStatus(raw, out var parsed))
        {
            status = parsed;
            return this;
        }
        return Error("status", "status must be one of: " + string.Join(", ", IssueStatusNames));
    }

    /// <summary>A logs page cursor (TOBS-150), when given, is one <c>/logs</c> returned (or an old time-only one).
    /// <paramref name="before"/> is the position to page from, or null when none was given (or it was refused).</summary>
    public ReadQuery LogPageCursor(string? raw, out LogKey? before)
    {
        before = null;
        if (string.IsNullOrEmpty(raw))
            return this;
        if (LogCursors.TryParsePage(raw, out var key))
        {
            before = key;
            return this;
        }
        return Error("cursor", "cursor is not one this endpoint returned");
    }

    /// <summary>A live-tail cursor (TOBS-150), when given, is one <c>/logs/tail</c> returned.</summary>
    public ReadQuery LogTailCursor(string? raw, out LogReceipt? after)
    {
        after = null;
        if (string.IsNullOrEmpty(raw))
            return this;
        if (LogCursors.TryParseTail(raw, out var at))
        {
            after = at;
            return this;
        }
        return Error("cursor", "cursor is not one this endpoint returned");
    }

    public ReadQuery Error(string name, string message)
    {
        if (!_errors.TryGetValue(name, out var list))
            _errors[name] = list = [];
        list.Add(message);
        return this;
    }

    public ReadQuery Errors(string name, IEnumerable<string> messages)
    {
        foreach (var message in messages)
            Error(name, message);
        return this;
    }

    public bool IsValid => _errors.Count == 0;

    /// <summary>The 400 validation problem naming every refused parameter, or null when the query is valid.</summary>
    public IResult? Problem => IsValid
        ? null
        : Results.ValidationProblem(_errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal));

    private static readonly string[] IssueStatusNames =
        Enum.GetNames<IssueStatus>().Select(n => n.ToLowerInvariant()).ToArray();

    /// <summary>An issue status by name, case-insensitively. A number is not a name: Enum.TryParse would accept
    /// "7" as a status no issue can have.</summary>
    public static bool TryParseIssueStatus(string raw, out IssueStatus status)
    {
        var name = Enum.GetNames<IssueStatus>().FirstOrDefault(n => string.Equals(n, raw.Trim(), StringComparison.OrdinalIgnoreCase));
        status = name is null ? default : Enum.Parse<IssueStatus>(name);
        return name is not null;
    }
}
