using System.Text.Json;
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
        "project_id", "service_id", "environment_id", "version_id", "trace_id", "span_id",
        "parent_span_id", "name", "kind", "start_unix_nano", "end_unix_nano", "duration_nano",
        "status_code", "status_message", "instance_id", "attributes", "fingerprint", "rolled_up", "receipt_id", "received_at",
    ];

    private static readonly string[] LogColumns =
    [
        "project_id", "service_id", "environment_id", "version_id", "time_unix_nano", "severity_number",
        "severity_text", "body", "trace_id", "span_id", "instance_id", "attributes", "fingerprint", "rolled_up", "receipt_id", "received_at",
    ];

    private static readonly string[] SignalRollupColumns =
    [
        "project_id", "service_id", "signal", "bucket_start", "event_count", "error_count", "bytes", "lat_hist", "fresh_hist",
    ];

    private static readonly string[] OperationRollupColumns =
    [
        "project_id", "service_id", "operation", "bucket_start", "count", "error_count", "lat_hist",
    ];

    private static readonly string[] IssueRollupColumns = ["project_id", "service_id", "fingerprint", "bucket_start", "count"];

    private static readonly string[] SessionRollupColumns =
        ["project_id", "service_id", "fingerprint", "session_id", "last_seen_nano"];

    public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
    {
        var rollups = batch.Rollups ?? RollupDelta.Empty;
        if (batch.Spans.Count == 0 && batch.Logs.Count == 0 && rollups.IsEmpty)
            return;

        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);

        // A batch that carries rollup deltas has its telemetry counted by the live rollup: flag the rows so the
        // backfill (TOBS-66) never folds them a second time.
        var rolledUp = (byte)(rollups.IsEmpty ? 0 : 1);
        if (batch.Spans.Count > 0)
            await BulkInsert(conn, ClickHouseSchema.SpansTable, SpanColumns, batch.Spans.Select(s => SpanRow(s, rolledUp)), ct);

        if (batch.Logs.Count > 0)
            await BulkInsert(conn, ClickHouseSchema.LogsTable, LogColumns, batch.Logs.Select(l => LogRow(l, rolledUp)), ct);

        // The rollup lands after the telemetry it summarizes. Signal and operation rows go into Null-engine
        // input tables; their materialized views turn them into sumForEach states.
        if (rollups.Signals.Count > 0)
            await BulkInsert(conn, ClickHouseRollupSchema.SignalInput, SignalRollupColumns, rollups.Signals.Select(r => new object?[]
            {
                r.ProjectId, r.ServiceId, r.Signal, r.BucketStart, r.EventCount, r.ErrorCount, r.Bytes, r.LatHist, r.FreshHist,
            }), ct);
        if (rollups.Operations.Count > 0)
            await BulkInsert(conn, ClickHouseRollupSchema.OperationInput, OperationRollupColumns, rollups.Operations.Select(o => new object?[]
            {
                o.ProjectId, o.ServiceId, o.Operation, o.BucketStart, o.Count, o.ErrorCount, o.LatHist,
            }), ct);
        if (rollups.Issues.Count > 0)
            await BulkInsert(conn, ClickHouseRollupSchema.IssueTable, IssueRollupColumns, rollups.Issues.Select(i => new object?[]
            {
                i.ProjectId, i.ServiceId, i.Fingerprint, i.BucketStart, i.Count,
            }), ct);
        if (rollups.Sessions.Count > 0)
            await BulkInsert(conn, ClickHouseRollupSchema.SessionTable, SessionRollupColumns, rollups.Sessions.Select(se => new object?[]
            {
                se.ProjectId, se.ServiceId, se.Fingerprint, se.SessionId, se.LastSeenNano,
            }), ct);
    }

    private static async Task BulkInsert(
        ClickHouseConnection conn, string table, string[] columns, IEnumerable<object?[]> rows, CancellationToken ct)
    {
        using var bulk = new ClickHouseBulkCopy(conn)
        {
            DestinationTableName = table,
            ColumnNames = columns,
            BatchSize = 100_000,
        };
        await bulk.InitAsync();
        await bulk.WriteToServerAsync(rows, ct);
    }

    private static object?[] SpanRow(IngestedSpan s, byte rolledUp) =>
    [
        s.ProjectId, s.ServiceId, (object?)s.EnvironmentId, s.VersionId, s.TraceId, s.SpanId,
        (object?)s.ParentSpanId, s.Name, s.Kind, s.StartUnixNano, s.EndUnixNano, s.DurationNano,
        s.StatusCode, (object?)s.StatusMessage, s.InstanceId, Json(s.Attributes), (object?)s.Fingerprint, rolledUp,
        s.ReceiptId, s.ReceivedAt.UtcDateTime,
    ];

    private static object?[] LogRow(IngestedLog l, byte rolledUp) =>
    [
        l.ProjectId, l.ServiceId, (object?)l.EnvironmentId, l.VersionId, l.TimeUnixNano, l.SeverityNumber,
        (object?)l.SeverityText, (object?)l.Body, (object?)l.TraceId, (object?)l.SpanId, l.InstanceId,
        Json(l.Attributes), (object?)l.Fingerprint, rolledUp, l.ReceiptId, l.ReceivedAt.UtcDateTime,
    ];

    private static string Json(Dictionary<string, string> attrs) => JsonSerializer.Serialize(attrs);
}
