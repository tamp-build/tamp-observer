using System.Text.Json;
using ClickHouse.Client;
using ClickHouse.Client.ADO;
using ClickHouse.Client.Copy;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.ClickHouse;

/// <summary>
/// The ClickHouse implementation of the write contract (ADR 0006) for the telemetry tier. Persists the
/// batch's spans and logs via bulk insert. Entity provisioning (Service/Environment/Version) belongs to
/// the Postgres system of record (ADR 0005 section 7), so the entity lists are intentionally not written
/// here; a composite tiered sink fans entities to Postgres and telemetry to ClickHouse. The Issue fingerprint
/// stamped on error occurrences is written as its own column (TOBS-35) so Issue reads work on this tier.
/// The batch's time-bucketed rollup deltas (TOBS-25) are appended to the ClickHouse rollup tables
/// (<see cref="ClickHouseRollupSchema"/>) after the telemetry, so the tier's series reads are served from the
/// rollup rather than a raw scan. ClickHouse has no multi-table transaction: the telemetry and rollup inserts
/// are separate, each atomic on its own.
/// </summary>
public sealed class ClickHouseEventSink(string connectionString) : IEventSink
{
    private static readonly string[] SpanColumns =
    [
        "id", "project_id", "service_id", "environment_id", "version_id", "trace_id", "span_id",
        "parent_span_id", "name", "kind", "start_unix_nano", "end_unix_nano", "duration_nano",
        "status_code", "status_message", "instance_id", "attributes", "fingerprint", "rolled_up", "receipt_id", "received_at",
    ];

    private static readonly string[] LogColumns =
    [
        "id", "project_id", "service_id", "environment_id", "version_id", "time_unix_nano", "severity_number",
        "severity_text", "body", "trace_id", "span_id", "instance_id", "attributes", "fingerprint", "rolled_up", "receipt_id", "received_at",
    ];

    // Each rollup row with its Environment and Version (TOBS-161).
    private static readonly string[] SignalRollupColumns =
    [
        "project_id", "service_id", "signal", "bucket_start", "event_count", "error_count", "bytes", "lat_hist", "fresh_hist",
        "lat_max", "environment_id", "version_id",
    ];

    private static readonly string[] OperationRollupColumns =
    [
        "project_id", "service_id", "operation", "bucket_start", "count", "error_count", "lat_hist", "lat_max",
        "environment_id", "version_id",
    ];

    private static readonly string[] IssueRollupColumns =
        ["project_id", "service_id", "fingerprint", "bucket_start", "count", "environment_id", "version_id"];

    private static readonly string[] SessionRollupColumns =
        ["project_id", "service_id", "fingerprint", "session_id", "last_seen_nano", "environment_id", "version_id"];

    // Server error codes that pass on their own (TOBS-133): an overloaded, timed-out or restarting server. A write that
    // fails with one is retried without counting against the item; any other server error is the same every time and
    // counts towards quarantine. Codes from ClickHouse's ErrorCodes.cpp.
    private static readonly HashSet<int> TransientServerCodes =
    [
        159, // TIMEOUT_EXCEEDED
        160, // TOO_SLOW
        202, // TOO_MANY_SIMULTANEOUS_QUERIES
        203, // NO_FREE_CONNECTION
        209, // SOCKET_TIMEOUT
        210, // NETWORK_ERROR
        241, // MEMORY_LIMIT_EXCEEDED
        242, // TABLE_IS_READ_ONLY
        252, // TOO_MANY_PARTS
        999, // KEEPER_EXCEPTION
    ];

    /// <summary>True when a ClickHouse server error code says the write may succeed if simply retried.</summary>
    internal static bool IsTransientServerCode(int code) => TransientServerCodes.Contains(code);

    /// <summary>False: this is the telemetry tier itself, written by <see cref="CompositeTieredEventSink"/> after the
    /// system of record commits; on its own it has no system of record to follow (TOBS-211).</summary>
    public bool WritesTelemetryTier => false;

    public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
    {
        try
        {
            await WriteBatchAsync(batch, ct);
        }
        catch (ClickHouseServerException ex) when (IsTransientServerCode(ex.ErrorCode))
        {
            throw new TransientStoreException($"ClickHouse refused the write for now (code {ex.ErrorCode}): {ex.Message}", ex);
        }
    }

    private async Task WriteBatchAsync(AdmittedBatch batch, CancellationToken ct)
    {
        var rollups = batch.Rollups ?? RollupDelta.Empty;
        if (batch.Spans.Count == 0 && batch.Logs.Count == 0 && rollups.IsEmpty)
            return;

        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);

        // A batch that carries rollup deltas has its telemetry counted by the live rollup: flag the rows so the
        // backfill (TOBS-66) never folds them a second time.
        var batchId = batch.BatchId;
        var rolledUp = (byte)(rollups.IsEmpty ? 0 : 1);
        if (batch.Spans.Count > 0)
            await BulkInsert(conn, batchId, ClickHouseSchema.SpansTable, SpanColumns, batch.Spans.Select(s => SpanRow(s, rolledUp)), ct);

        if (batch.Logs.Count > 0)
            await BulkInsert(conn, batchId, ClickHouseSchema.LogsTable, LogColumns, batch.Logs.Select(l => LogRow(l, rolledUp)), ct);

        // The rollup lands after the telemetry it summarizes. Signal and operation rows go into Null-engine
        // input tables; their materialized views turn them into sumForEach states.
        if (rollups.Signals.Count > 0)
            await BulkInsert(conn, batchId, ClickHouseRollupSchema.SignalInput, SignalRollupColumns, rollups.Signals.Select(r => new object?[]
            {
                r.ProjectId, r.ServiceId, r.Signal, r.BucketStart, r.EventCount, r.ErrorCount, r.Bytes, r.LatHist, r.FreshHist,
                r.LatMaxNano, r.EnvironmentId, r.VersionId,
            }), ct);
        if (rollups.Operations.Count > 0)
            await BulkInsert(conn, batchId, ClickHouseRollupSchema.OperationInput, OperationRollupColumns, rollups.Operations.Select(o => new object?[]
            {
                o.ProjectId, o.ServiceId, o.Operation, o.BucketStart, o.Count, o.ErrorCount, o.LatHist, o.LatMaxNano,
                o.EnvironmentId, o.VersionId,
            }), ct);
        if (rollups.Issues.Count > 0)
            await BulkInsert(conn, batchId, ClickHouseRollupSchema.IssueTable, IssueRollupColumns, rollups.Issues.Select(i => new object?[]
            {
                i.ProjectId, i.ServiceId, i.Fingerprint, i.BucketStart, i.Count, i.EnvironmentId, i.VersionId,
            }), ct);
        if (rollups.Sessions.Count > 0)
            await BulkInsert(conn, batchId, ClickHouseRollupSchema.SessionTable, SessionRollupColumns, rollups.Sessions.Select(se => new object?[]
            {
                se.ProjectId, se.ServiceId, se.Fingerprint, se.SessionId, se.LastSeenNano, se.EnvironmentId, se.VersionId,
            }), ct);
    }

    private const int InsertBlockRows = 100_000;

    /// <summary>The deduplication token of one insert block (TOBS-85): the batch id, the destination table and the
    /// block's position. Deterministic for a given batch, so a spool retry re-sends identical tokens and ClickHouse
    /// drops the blocks that already landed; distinct per table and per block, so one batch's own inserts never
    /// collide with each other.</summary>
    internal static string DedupToken(string batchId, string table, int block) => $"{batchId}:{table}:{block}";

    // ClickHouse has no multi-table transaction, so the spans, logs and rollup inserts are separate. A failure
    // part-way followed by a spool retry would re-insert what already landed. With a batch id, every insert block
    // carries a deterministic insert_deduplication_token and the tables keep a deduplication window
    // (ClickHouseSchema.DedupWindow), so the retry only adds the blocks that did not land. Rollup inputs reach their
    // tables through materialized views, hence deduplicate_blocks_in_dependent_materialized_views. Chosen over a
    // staging table or a write-ahead marker because it needs no extra state or round trips. Without a batch id (a
    // caller that has none) behavior is unchanged: no token, no deduplication.
    private static async Task BulkInsert(
        ClickHouseConnection conn, string? batchId, string table, string[] columns, IEnumerable<object?[]> rows, CancellationToken ct)
    {
        var block = 0;
        foreach (var chunk in rows.Chunk(InsertBlockRows))
        {
            if (batchId is not null)
            {
                conn.CustomSettings["insert_deduplication_token"] = DedupToken(batchId, table, block);
                conn.CustomSettings["deduplicate_blocks_in_dependent_materialized_views"] = 1;
            }
            using var bulk = new ClickHouseBulkCopy(conn)
            {
                DestinationTableName = table,
                ColumnNames = columns,
                BatchSize = InsertBlockRows,
            };
            await bulk.InitAsync();
            await bulk.WriteToServerAsync(chunk, ct);
            block++;
        }
    }

    // A span or log is given its document id here when it has none, as Marten gives one on store (TOBS-143): this tier
    // is the only store a telemetry row reaches under the tiered sink, and a read must hand back the id it was written
    // with. The id is set on the object itself, so a batch written to both tiers (the parity suites) carries one id.
    private static Guid IdOf(Guid id, Action<Guid> assign)
    {
        if (id != Guid.Empty)
            return id;
        var created = Guid.CreateVersion7();
        assign(created);
        return created;
    }

    private static object?[] SpanRow(IngestedSpan s, byte rolledUp) =>
    [
        IdOf(s.Id, id => s.Id = id), s.ProjectId, s.ServiceId, (object?)s.EnvironmentId, s.VersionId, s.TraceId, s.SpanId,
        (object?)s.ParentSpanId, s.Name, s.Kind, s.StartUnixNano, s.EndUnixNano, s.DurationNano,
        s.StatusCode, (object?)s.StatusMessage, s.InstanceId, Json(s.Attributes), (object?)s.Fingerprint, rolledUp,
        s.ReceiptId, s.ReceivedAt.UtcDateTime,
    ];

    private static object?[] LogRow(IngestedLog l, byte rolledUp) =>
    [
        IdOf(l.Id, id => l.Id = id), l.ProjectId, l.ServiceId, (object?)l.EnvironmentId, l.VersionId, l.TimeUnixNano, l.SeverityNumber,
        (object?)l.SeverityText, (object?)l.Body, (object?)l.TraceId, (object?)l.SpanId, l.InstanceId,
        Json(l.Attributes), (object?)l.Fingerprint, rolledUp, l.ReceiptId, l.ReceivedAt.UtcDateTime,
    ];

    private static string Json(Dictionary<string, string> attrs) => JsonSerializer.Serialize(attrs);
}
