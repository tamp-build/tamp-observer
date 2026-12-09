namespace Tamp.Observer.Domain;

/// <summary>
/// A rejected event in durable, queryable custody (ADR 0004 section 5). Quarantine is distinct from
/// the transient raw bucket: raw is flow, quarantine is custody. Rejected events sit here with a
/// reason, inspectable, which is the only debugging surface for an air-gapped site you cannot
/// interrogate live.
/// <para>
/// A record covers either a whole raw item (it could not be parsed, held no resource, or the raw bucket gave up on it
/// after repeated failures) or one resource of an item whose other resources were admitted (TOBS-133): the collector
/// batches requests from different senders into one item, so each resource is judged on its own.
/// <see cref="ResourceIndex"/> tells the two apart. The quarantined bytes themselves (the whole item, or a standalone
/// OTLP payload holding just the rejected resource) are kept apart from the record, under the same id, for replay.
/// </para>
/// </summary>
public class QuarantinedEvent
{
    /// <summary>Marten document identity.</summary>
    public Guid Id { get; set; }

    /// <summary>The receipt id from the raw envelope that landed this event.</summary>
    public required string ReceiptId { get; set; }

    /// <summary>When the collector received it (from the envelope).</summary>
    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>When the evaluator quarantined it.</summary>
    public DateTimeOffset QuarantinedAt { get; set; }

    /// <summary>Signal type (traces / metrics / logs).</summary>
    public required string Signal { get; set; }

    /// <summary>Front-door / transport source (from the envelope).</summary>
    public string? Source { get; set; }

    /// <summary>Why it was rejected (e.g. unknown project, no resource).</summary>
    public required string Reason { get; set; }

    /// <summary>The project key the event claimed, if any (for triage).</summary>
    public string? ClaimedProjectKey { get; set; }

    /// <summary>The <c>service.name</c> the rejected resource claimed, if any (for triage). Null for a whole item.</summary>
    public string? ClaimedServiceName { get; set; }

    /// <summary>Size of the payload that was rejected: the whole item, or the standalone payload of the rejected
    /// resource.</summary>
    public int PayloadBytes { get; set; }

    /// <summary>The position of the rejected resource in the raw item (TOBS-133), or null when the whole item was
    /// quarantined.</summary>
    public int? ResourceIndex { get; set; }

    /// <summary>The spans, log records and metric points in the rejected payload; 0 when they could not be counted
    /// (an item that does not parse).</summary>
    public int RecordCount { get; set; }
}
