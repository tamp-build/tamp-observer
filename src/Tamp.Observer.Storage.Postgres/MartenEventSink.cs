using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The Postgres/Marten implementation of the write contract (ADR 0006). Persists an admitted batch in a
/// single session so entity provisioning and telemetry land atomically (ADR 0004: an event is admitted
/// or not, never half).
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

    public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
    {
        if (batch.IsEmpty)
            return;

        await using var session = _store.LightweightSession();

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
                    r.AdmitHist ?? LatencyHistogram.Empty(), r.AdmitMaxNano, r.LatMaxNano);
            foreach (var o in rollups.Operations)
                session.QueueSqlCommand(RollupSchema.UpsertOperationSql,
                    o.ProjectId, o.ServiceId, o.Operation, o.BucketStart, o.Count, o.ErrorCount, o.LatHist, o.LatMaxNano);
            foreach (var i in rollups.Issues)
                session.QueueSqlCommand(RollupSchema.UpsertIssueSql,
                    i.ProjectId, i.ServiceId, i.Fingerprint, i.BucketStart, i.Count);
            foreach (var se in rollups.Sessions)
                session.QueueSqlCommand(RollupSchema.UpsertSessionSql,
                    se.ProjectId, se.ServiceId, se.Fingerprint, se.SessionId, se.LastSeenNano);
        }

        try
        {
            await session.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (MartenWriteConflicts.IsWriteConflict(ex))
        {
            // One transaction, so nothing in the batch landed: the caller re-projects on top of the newer Issue.
            throw new IssueWriteConflictException(
                "An Issue changed after the evaluator read it; the batch was not written.", ex);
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
