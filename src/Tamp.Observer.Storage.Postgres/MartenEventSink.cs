using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The Postgres/Marten implementation of the write contract (ADR 0006). Persists an admitted batch in a
/// single session so entity provisioning and telemetry land atomically (ADR 0004: an event is admitted
/// or not, never half). The batch's receipt is recorded in the admission ledger in that same session
/// (<see cref="AdmissionLedgerSchema"/>, TOBS-134), so the same receipt is never admitted twice.
/// </summary>
public sealed class MartenEventSink(IDocumentStore store) : IEventSink
{
    private readonly IDocumentStore _store = store;

    // The short-number tables (TOBS-65) are plain SQL, so Marten does not create them on first use: the sink ensures
    // them once, the first time a batch needs a number. The evaluator also ensures them at boot.
    private volatile bool _shortIdsReady;

    // The alert outbox (TOBS-128) is plain SQL too, ensured the same way the first time a batch raises an alert.
    private volatile bool _outboxReady;

    // And so is the quarantine payload table (TOBS-133), the first time a batch quarantines a resource.
    private volatile bool _quarantineReady;

    // And the admission ledger (TOBS-134), the first time a batch carries a receipt.
    private volatile bool _ledgerReady;

    /// <summary>False: a single-tier sink, writing the telemetry in the same session as everything else (TOBS-211).</summary>
    public bool WritesTelemetryTier => false;

    public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
    {
        // A redelivery whose system-of-record part already committed (TOBS-134): everything this sink writes is
        // already here, and writing the rollup or the Issues again would count them twice.
        if (batch.TelemetryOnly)
            return;
        var receipt = batch.BatchId is { Length: > 0 } id ? id : null;
        // A batch whose only content is the telemetry that follows on another tier still records its receipt.
        if (batch.IsEmpty && !(batch.TelemetryFollows && receipt is not null))
            return;

        await using var session = _store.LightweightSession();

        // The receipt goes in the admission ledger in this same transaction (TOBS-134), so the ledger holds it exactly
        // when the rest of the batch committed. A receipt already there fails the whole transaction: nothing of a
        // second admission lands, and the caller is told so.
        if (receipt is not null)
        {
            await EnsureLedgerAsync(ct);
            AdmissionLedgerSchema.Enqueue(session, receipt, batch.TelemetryFollows);
        }

        // Number new Issues (and restore the number of any Issue whose copy is missing) inside this batch's
        // transaction, so a number commits with its Issue or not at all (TOBS-65, see IssueShortIds).
        if (batch.Issues.Any(i => i.ShortId is null))
        {
            await EnsureShortIdsAsync(ct);
            await IssueShortIds.AssignAsync(session, batch.Issues, ct);
        }

        foreach (var service in batch.NewServices) session.Store(service);
        foreach (var environment in batch.NewEnvironments) session.Store(environment);
        foreach (var version in batch.NewVersions) session.Store(version);
        foreach (var span in batch.Spans) session.Store(span);
        foreach (var log in batch.Logs) session.Store(log);
        if (batch.Metrics is not null)
            foreach (var metric in batch.Metrics) session.Store(metric);
        // Issues are upserts (new or updated projections). An Issue the projection read from the store is written
        // only on top of the version it read (TOBS-73), so a status change saved in between fails this batch
        // rather than being overwritten with the stale status. One with no known version must be new: under optimistic
        // concurrency Marten inserts it, and refuses it as a conflict if it already exists.
        foreach (var issue in batch.Issues)
        {
            if (batch.IssueVersions is not null && batch.IssueVersions.TryGetValue(issue.Id, out var version))
                session.UpdateExpectedVersion(issue, version);
            else
                session.Store(issue);
        }

        // Alerts raised on this batch's Issues go to the outbox in the same transaction (TOBS-128): an alert exists
        // exactly when its Issue change committed, and the delivery worker sends it later, off the ingest path. Built
        // after the numbering above, so a new Issue's alert carries its short number (TOBS-98).
        if (batch.Alerts is { Count: > 0 } alerts)
        {
            await EnsureOutboxAsync(ct);
            AlertOutbox.Enqueue(session, alerts, batch.Issues);
        }

        // Resources of the same raw item that were rejected (TOBS-133) commit with the admitted part, so the item's
        // whole outcome lands together. Their ids come from the receipt, so a retried write keeps one of each.
        if (batch.Quarantined is { Count: > 0 } quarantined)
        {
            await EnsureQuarantineAsync(ct);
            QuarantinePayloads.Enqueue(session, quarantined);
        }

        // Time-bucketed rollup (TOBS-25): fold the per-bucket deltas into the rollup table in the SAME
        // transaction as the documents, so a rollup bucket never drifts from the events that produced it.
        if (batch.Rollups is { IsEmpty: false } rollups)
        {
            foreach (var r in rollups.Signals)
                session.QueueSqlCommand(RollupSchema.UpsertSignalSql,
                    r.ProjectId, r.ServiceId, r.Signal, r.BucketStart,
                    r.EventCount, r.ErrorCount, r.Bytes, r.LatHist, r.FreshHist,
                    r.AdmitHist ?? LatencyHistogram.Empty(), r.AdmitMaxNano, r.LatMaxNano, r.EnvironmentId, r.VersionId);
            foreach (var o in rollups.Operations)
                session.QueueSqlCommand(RollupSchema.UpsertOperationSql,
                    o.ProjectId, o.ServiceId, o.Operation, o.BucketStart, o.Count, o.ErrorCount, o.LatHist, o.LatMaxNano,
                    o.EnvironmentId, o.VersionId);
            foreach (var i in rollups.Issues)
                session.QueueSqlCommand(RollupSchema.UpsertIssueSql,
                    i.ProjectId, i.ServiceId, i.Fingerprint, i.BucketStart, i.Count, i.EnvironmentId, i.VersionId);
            foreach (var se in rollups.Sessions)
                session.QueueSqlCommand(RollupSchema.UpsertSessionSql,
                    se.ProjectId, se.ServiceId, se.Fingerprint, se.SessionId, se.LastSeenNano, se.EnvironmentId, se.VersionId);
        }

        try
        {
            await session.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (receipt is not null && AdmissionLedgerSchema.IsDuplicate(ex))
        {
            throw new BatchAlreadyAdmittedException(receipt, ex);
        }
        catch (Exception ex) when (EntityProvisionConflicts.IsLostRace(ex))
        {
            // Another writer created one of this batch's new entities first (TOBS-236). One transaction, so nothing
            // landed: the caller resolves again, finds that entity, and re-projects on it.
            throw new EntityProvisionConflictException(
                "A Service, Environment or Version in the batch was created by another writer; the batch was not written.", ex);
        }
        catch (Exception ex) when (MartenWriteConflicts.IsWriteConflict(ex))
        {
            // One transaction, so nothing in the batch landed: the caller re-projects on top of the newer Issue, or, when
            // another writer created a new Issue for the same fingerprint first (TOBS-238), on that Issue.
            throw new IssueWriteConflictException(
                "An Issue changed, or was created by another writer, after the evaluator read it; the batch was not written.", ex);
        }
    }

    private async Task EnsureOutboxAsync(CancellationToken ct)
    {
        if (_outboxReady)
            return;
        await using var conn = _store.Storage.Database.CreateConnection();
        await conn.OpenAsync(ct);
        await AlertOutboxSchema.EnsureAsync(conn, ct);
        _outboxReady = true;
    }

    private async Task EnsureLedgerAsync(CancellationToken ct)
    {
        if (_ledgerReady)
            return;
        await using var conn = _store.Storage.Database.CreateConnection();
        await conn.OpenAsync(ct);
        await AdmissionLedgerSchema.EnsureAsync(conn, ct);
        _ledgerReady = true;
    }

    private async Task EnsureQuarantineAsync(CancellationToken ct)
    {
        if (_quarantineReady)
            return;
        await using var conn = _store.Storage.Database.CreateConnection();
        await conn.OpenAsync(ct);
        await QuarantinePayloadSchema.EnsureAsync(conn, ct);
        _quarantineReady = true;
    }

    private async Task EnsureShortIdsAsync(CancellationToken ct)
    {
        if (_shortIdsReady)
            return;
        await using var conn = _store.Storage.Database.CreateConnection();
        await conn.OpenAsync(ct);
        await IssueShortIds.EnsureAsync(conn, ct);
        _shortIdsReady = true;
    }
}
