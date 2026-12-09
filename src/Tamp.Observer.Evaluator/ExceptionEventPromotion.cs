namespace Tamp.Observer.Evaluator;

/// <summary>
/// Promotes a span's OTel <c>exception</c> event into the span's own <c>exception.*</c> attributes on admit (TOBS-91,
/// ADR 0015 section 6). The OTel convention records an exception as a span event (<c>Activity.AddException</c>, every
/// SDK's <c>recordException</c>, the tamp .NET connector), while fingerprinting, the Issue projection, the stored span
/// and every tier's exception reads look at span attributes. Copying the event's three keys onto the span before
/// anything reads it makes the event form and the attribute form of the same exception indistinguishable from that
/// point on: same fingerprint, same Issue, same stored attributes, and no read path or storage schema changes.
/// </summary>
/// <remarks>
/// <para>Attributes already on the span always win. If the span carries any of <c>exception.type</c>,
/// <c>exception.message</c> or <c>exception.stacktrace</c>, nothing is promoted, so a sender that sets the attributes
/// today sees no change, and an event's stack is never stitched onto a different exception's type.</para>
/// <para>The LAST exception event wins. SDKs append an event at the moment an exception is recorded, so the list is in
/// recording order; when a span records several (a retry that failed and then failed again, a handled exception
/// followed by the one that ended the request), the last is usually the one that escaped and set the span's Error
/// status. List order is used rather than event timestamps, which a caller may supply explicitly.</para>
/// <para>An event that names neither a type nor a message does not identify an exception (OTel requires at least one)
/// and is skipped.</para>
/// </remarks>
public static class ExceptionEventPromotion
{
    private static readonly string[] PromotedKeys =
        [ResourceKeys.ExceptionType, ResourceKeys.ExceptionMessage, ResourceKeys.ExceptionStacktrace];

    /// <summary>The span with its chosen exception event's attributes promoted, or the same span when there is
    /// nothing to promote.</summary>
    public static ParsedSpan Promote(ParsedSpan span)
    {
        if (span.ExceptionEvents is not { Count: > 0 } events)
            return span;
        foreach (var key in PromotedKeys)
            if (span.Attributes.ContainsKey(key))
                return span;

        var chosen = LastIdentifyingEvent(events);
        if (chosen is null)
            return span;

        var attributes = new Dictionary<string, string>(span.Attributes, StringComparer.Ordinal);
        foreach (var key in PromotedKeys)
            if (chosen.TryGetValue(key, out var value))
                attributes[key] = value;
        return span with { Attributes = attributes };
    }

    private static IReadOnlyDictionary<string, string>? LastIdentifyingEvent(IReadOnlyList<IReadOnlyDictionary<string, string>> events)
    {
        for (var i = events.Count - 1; i >= 0; i--)
        {
            var e = events[i];
            if (!string.IsNullOrEmpty(e.GetValueOrDefault(ResourceKeys.ExceptionType))
                || !string.IsNullOrEmpty(e.GetValueOrDefault(ResourceKeys.ExceptionMessage)))
                return e;
        }
        return null;
    }
}
