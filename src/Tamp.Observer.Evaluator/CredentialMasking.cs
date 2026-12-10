using System.Globalization;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// The credential scan (<see cref="CredentialScan"/>, TOBS-213) applied to the records the admit path stores: a log
/// record's body and the string attribute values of spans, log records and metric points. Applied before anything
/// reads a record, after exception event promotion, so an Issue's title and grouping key are built from the masked
/// text too and a credential in an error message never reaches an Issue.
/// </summary>
/// <remarks>
/// A value under a sensitive key is not scanned: <see cref="AttributeRedaction.Redact"/> replaces it whole as it is
/// stored. A record that had anything masked carries <see cref="ResourceKeys.MaskedValues"/>, the number of substrings
/// masked, and one with a value longer than the scan's cap carries <see cref="ResourceKeys.UnscannedChars"/>, as a
/// record with unstorable characters carries <see cref="ResourceKeys.SanitizedChars"/>. With the scan off every record
/// is returned as it is.
/// </remarks>
public static class CredentialMasking
{
    /// <summary>The span with its string attribute values scanned; the same span when nothing changed.</summary>
    public static ParsedSpan Apply(CredentialScan scan, ParsedSpan span)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(span);
        if (!scan.Enabled)
            return span;
        int masked = 0, unscanned = 0;
        var attributes = Scanned(scan, span.Attributes, ref masked, ref unscanned);
        return masked == 0 && unscanned == 0
            ? span
            : span with { Attributes = Stamped(span.Attributes, attributes, masked, unscanned) };
    }

    /// <summary>The log record with its body and string attribute values scanned; the same record when nothing
    /// changed.</summary>
    public static ParsedLog Apply(CredentialScan scan, ParsedLog log)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(log);
        if (!scan.Enabled)
            return log;
        int masked = 0, unscanned = 0;
        var body = log.Body is null ? null : scan.Mask(log.Body, ref masked, ref unscanned);
        var attributes = Scanned(scan, log.Attributes, ref masked, ref unscanned);
        return masked == 0 && unscanned == 0
            ? log
            : log with { Body = body, Attributes = Stamped(log.Attributes, attributes, masked, unscanned) };
    }

    /// <summary>The metric point with its string attribute values scanned; the same point when nothing changed.</summary>
    public static ParsedMetricPoint Apply(CredentialScan scan, ParsedMetricPoint point)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(point);
        if (!scan.Enabled)
            return point;
        int masked = 0, unscanned = 0;
        var attributes = Scanned(scan, point.Attributes, ref masked, ref unscanned);
        return masked == 0 && unscanned == 0
            ? point
            : point with { Attributes = Stamped(point.Attributes, attributes, masked, unscanned) };
    }

    // A copy of the attributes with each changed value replaced, or null when none changed.
    private static Dictionary<string, string>? Scanned(
        CredentialScan scan, IReadOnlyDictionary<string, string> attributes, ref int masked, ref int unscanned)
    {
        Dictionary<string, string>? copy = null;
        foreach (var (key, value) in attributes)
        {
            if (AttributeRedaction.IsSensitive(key))
                continue;
            var after = scan.Mask(value, ref masked, ref unscanned);
            if (!ReferenceEquals(after, value))
                (copy ??= new Dictionary<string, string>(attributes, StringComparer.Ordinal))[key] = after;
        }
        return copy;
    }

    private static Dictionary<string, string> Stamped(
        IReadOnlyDictionary<string, string> original, Dictionary<string, string>? copy, int masked, int unscanned)
    {
        copy ??= new Dictionary<string, string>(original, StringComparer.Ordinal);
        if (masked > 0)
            copy[ResourceKeys.MaskedValues] = masked.ToString(CultureInfo.InvariantCulture);
        if (unscanned > 0)
            copy[ResourceKeys.UnscannedChars] = unscanned.ToString(CultureInfo.InvariantCulture);
        return copy;
    }
}
