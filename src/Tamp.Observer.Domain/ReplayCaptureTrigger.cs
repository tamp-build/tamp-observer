namespace Tamp.Observer.Domain;

/// <summary>
/// The per-session recording flag of server-triggered capture (ADR 0011 section 2). A browser buffers its replay in
/// memory and transmits nothing (section 1) until the server has flagged its session with one of these; the recorder
/// learns of the flag by polling (section 3), and the replay front door refuses every chunk of a session that has none.
/// <para>What sets the flag (the evaluator's anomaly rule over the error stream, with its operator-tunable thresholds)
/// is capture policy that ADR 0012 specifies and that is not built yet, so nothing in the product writes one today and
/// no session uploads. A flag is per (Project, client SessionId): the session id is minted by the browser, so the
/// same id under another project's key is a different session.</para>
/// </summary>
public sealed class ReplayCaptureTrigger
{
    /// <summary>Marten document id.</summary>
    public Guid Id { get; set; }

    /// <summary>The trust-root Project the flagged session belongs to (ADR 0007).</summary>
    public required Guid ProjectId { get; set; }

    /// <summary>The client-minted session UUID (ADR 0010 section 4) the flag is for.</summary>
    public required string SessionId { get; set; }

    /// <summary>When the session was flagged.</summary>
    public DateTimeOffset TriggeredAtUtc { get; set; }

    /// <summary>Why the session was flagged, for whoever reads the record later (the rule that fired).</summary>
    public string? Reason { get; set; }
}
