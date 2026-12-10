using System.Globalization;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// The credential scan (<see cref="CredentialScan"/>, TOBS-213) applied to the records the admit path stores: a log
/// record's body, a span's name and status message (TOBS-227), the string attribute values of spans, log records and
/// metric points, and the resource's string attribute values (TOBS-227). Applied before anything reads a record, after
/// exception event promotion, so an Issue's title and grouping key are built from the masked text too and a
/// credential in an error message, a status message or a span name never reaches an Issue.
/// </summary>
/// <remarks>
/// <para>A value under a sensitive key is not scanned: <see cref="AttributeRedaction.Redact"/> replaces it whole as it
/// is stored. A resource value under an identity key (<see cref="ResourceKeys.IsIdentity"/>) is not scanned either:
/// the Project, Service, Environment, Version and instance are resolved from it, and masking it would change which
/// entity the telemetry lands on.</para>
/// <para>A record that had anything masked carries <see cref="ResourceKeys.MaskedValues"/>, the number of substrings
/// masked, and one with a value longer than the scan's cap carries <see cref="ResourceKeys.UnscannedChars"/>, as a
/// record with unstorable characters carries <see cref="ResourceKeys.SanitizedChars"/>. A resource has no record of
/// its own, so what was masked in its attributes is counted on every record under it, as its sanitized characters
/// are. With the scan off every record is returned as it is.</para>
/// <para>A span's exception events are read only by <see cref="ExceptionEventPromotion"/>, which runs first and copies
/// the chosen event's values onto the span's attributes, where they are scanned and counted. The events themselves are
/// never stored; they are scanned too, so no reader after this point sees their raw text, but not counted, so a
/// promoted value is not counted twice. The admit path parses no other span event and no span link.</para>
/// </remarks>
public static class CredentialMasking
{
    /// <summary>The resource with its non-identity string attribute values scanned and every span, log record and
    /// metric point under it scanned, each stamped with its own and the resource's counts; the same resource when the
    /// scan is off. <see cref="ParsedResource.Block"/>, the bytes as sent, is kept.</summary>
    public static ParsedResource Apply(CredentialScan scan, ParsedResource resource)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(resource);
        if (!scan.Enabled)
            return resource;
        int masked = 0, unscanned = 0;
        var attributes = Scanned(scan, resource.Attributes.All, ref masked, ref unscanned, skipIdentity: true);
        return resource with
        {
            Attributes = attributes is null ? resource.Attributes : new ResourceAttributes(attributes),
            Spans = [.. resource.Spans.Select(s => Apply(scan, s, masked, unscanned))],
            Logs = [.. resource.Logs.Select(l => Apply(scan, l, masked, unscanned))],
            Metrics = [.. resource.Metrics.Select(mp => Apply(scan, mp, masked, unscanned))],
        };
    }

    /// <summary>The span with its name, status message, string attribute values and exception event values scanned;
    /// the same span when nothing changed.</summary>
    public static ParsedSpan Apply(CredentialScan scan, ParsedSpan span) => Apply(scan, span, 0, 0);

    /// <summary>The log record with its body and string attribute values scanned; the same record when nothing
    /// changed.</summary>
    public static ParsedLog Apply(CredentialScan scan, ParsedLog log) => Apply(scan, log, 0, 0);

    /// <summary>The metric point with its string attribute values scanned; the same point when nothing changed.</summary>
    public static ParsedMetricPoint Apply(CredentialScan scan, ParsedMetricPoint point) => Apply(scan, point, 0, 0);

    // Each record starts from its resource's counts, so a record whose own strings held nothing is still stamped when
    // its resource's did.
    private static ParsedSpan Apply(CredentialScan scan, ParsedSpan span, int masked, int unscanned)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(span);
        if (!scan.Enabled)
            return span;
        var events = ScannedEvents(scan, span.ExceptionEvents);
        var name = scan.Mask(span.Name, ref masked, ref unscanned);
        var statusMessage = span.StatusMessage is null ? null : scan.Mask(span.StatusMessage, ref masked, ref unscanned);
        var attributes = Scanned(scan, span.Attributes, ref masked, ref unscanned);
        return masked == 0 && unscanned == 0 && events is null
            ? span
            : span with
            {
                Name = name,
                StatusMessage = statusMessage,
                Attributes = masked == 0 && unscanned == 0
                    ? span.Attributes
                    : Stamped(span.Attributes, attributes, masked, unscanned),
                ExceptionEvents = events ?? span.ExceptionEvents,
            };
    }

    private static ParsedLog Apply(CredentialScan scan, ParsedLog log, int masked, int unscanned)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(log);
        if (!scan.Enabled)
            return log;
        var body = log.Body is null ? null : scan.Mask(log.Body, ref masked, ref unscanned);
        var attributes = Scanned(scan, log.Attributes, ref masked, ref unscanned);
        return masked == 0 && unscanned == 0
            ? log
            : log with { Body = body, Attributes = Stamped(log.Attributes, attributes, masked, unscanned) };
    }

    private static ParsedMetricPoint Apply(CredentialScan scan, ParsedMetricPoint point, int masked, int unscanned)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(point);
        if (!scan.Enabled)
            return point;
        var attributes = Scanned(scan, point.Attributes, ref masked, ref unscanned);
        return masked == 0 && unscanned == 0
            ? point
            : point with { Attributes = Stamped(point.Attributes, attributes, masked, unscanned) };
    }

    // The exception events with their values scanned, or null when none changed. Not counted: see the remarks.
    private static List<IReadOnlyDictionary<string, string>>? ScannedEvents(
        CredentialScan scan, IReadOnlyList<IReadOnlyDictionary<string, string>>? events)
    {
        if (events is null)
            return null;
        List<IReadOnlyDictionary<string, string>>? copy = null;
        int masked = 0, unscanned = 0;
        for (var i = 0; i < events.Count; i++)
        {
            if (Scanned(scan, events[i], ref masked, ref unscanned) is not { } changed)
                continue;
            copy ??= [.. events];
            copy[i] = changed;
        }
        return copy;
    }

    // A copy of the attributes with each changed value replaced, or null when none changed.
    private static Dictionary<string, string>? Scanned(
        CredentialScan scan, IReadOnlyDictionary<string, string> attributes, ref int masked, ref int unscanned,
        bool skipIdentity = false)
    {
        Dictionary<string, string>? copy = null;
        foreach (var (key, value) in attributes)
        {
            if (AttributeRedaction.IsSensitive(key) || (skipIdentity && ResourceKeys.IsIdentity(key)))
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
