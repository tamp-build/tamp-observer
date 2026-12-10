namespace Tamp.Observer.Storage.Abstractions;

/// <summary>What the admission ledger holds for one raw-bucket receipt (TOBS-134).</summary>
public enum AdmissionState
{
    /// <summary>Not in the ledger: never admitted, or admitted longer ago than the ledger's keep window.</summary>
    None = 0,

    /// <summary>Admitted completely. A redelivery of it is acknowledged and nothing else.</summary>
    Admitted,

    /// <summary>The system of record committed it, and a separate telemetry tier write was to follow that has not been
    /// confirmed. A redelivery writes the telemetry again (the tier deduplicates a write that did land) and never the
    /// system-of-record projection.</summary>
    TelemetryPending,
}

/// <summary>
/// The processed-receipt ledger (TOBS-134): which raw-bucket receipts have been admitted. A receipt is written to it in
/// the same system-of-record transaction as the admission itself (the sink does that, from
/// <see cref="AdmittedBatch.BatchId"/>), so the ledger holds a receipt exactly when its projection committed. The
/// evaluator looks receipts up before projecting, so an item the raw bucket delivers again (after a crash between the
/// commit and the acknowledgement, or a failed acknowledgement) is not admitted twice.
/// </summary>
public interface IAdmissionLedger
{
    /// <summary>The ledger's state of each of <paramref name="receiptIds"/> it holds. A receipt it does not hold is
    /// absent from the result (<see cref="AdmissionState.None"/>).</summary>
    Task<IReadOnlyDictionary<string, AdmissionState>> FindAsync(IReadOnlyCollection<string> receiptIds, CancellationToken ct = default);

    /// <summary>Record that the telemetry tier write of <paramref name="receiptId"/> landed, so a later redelivery of it
    /// writes nothing at all.</summary>
    Task TelemetryWrittenAsync(string receiptId, CancellationToken ct = default);

    /// <summary>Record that the telemetry tier write <paramref name="receiptId"/> owed will never be made (TOBS-206):
    /// its telemetry was quarantined with its bytes instead, because the tier gave up on it or the evaluator now runs
    /// without the tier. The receipt then reads as <see cref="AdmissionState.Admitted"/>, so a later redelivery is
    /// acknowledged and nothing else, and it no longer counts as owing.</summary>
    Task TelemetryAbandonedAsync(string receiptId, CancellationToken ct = default);
}

/// <summary>
/// The system-of-record write found the batch's receipt already in the admission ledger (TOBS-134), so nothing was
/// written. The item was admitted before; the caller treats it as a redelivery.
/// </summary>
public sealed class BatchAlreadyAdmittedException(string batchId, Exception? inner = null)
    : Exception($"Receipt '{batchId}' was already admitted; the batch was not written again.", inner)
{
    /// <summary>The receipt the ledger already held.</summary>
    public string BatchId { get; } = batchId;
}
