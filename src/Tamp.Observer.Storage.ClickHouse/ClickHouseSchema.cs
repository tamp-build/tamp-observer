using ClickHouse.Client.ADO;

namespace Tamp.Observer.Storage.ClickHouse;

/// <summary>
/// DDL for the ClickHouse telemetry tier (ADR 0005 opt-in top tier). ClickHouse holds the high-volume
/// span/log events for fast columnar aggregation; the entity catalog and raw bucket stay in the Postgres
/// system of record (ADR 0005 section 7, Postgres-canonical). Tables are flat, matching the superset
/// write model (ADR 0006). Retention (TOBS-24) is native MergeTree TTL on <c>received_at</c>, when the collector received
/// the row, never the agent's own clock (TOBS-137, ADR 0008: agent clocks are untrusted). It is applied on both
/// create and (for already-created tables) an ALTER MODIFY TTL so a changed window takes effect.
/// The Issue fingerprint (ADR 0015, TOBS-35) is a first-class column with a bloom-filter skip index, so the
/// Issue correlation walk and per-Issue series are query-ready on this tier as they are on Postgres; tables
/// created before it existed are upgraded in place by an idempotent ADD COLUMN / ADD INDEX.
/// <c>rolled_up</c> (TOBS-66) is 1 on rows whose contribution the live rollup already holds (the sink sets it when
/// the batch carried rollup deltas) and 0 on everything older, which is exactly the set the rollup backfill folds.
/// <c>id</c> (TOBS-143) is the document id the other tiers carry, so a span or log read back from this tier is the
/// same object; rows stored before it existed read the empty id.
/// </summary>
public static class ClickHouseSchema
{
    public const string SpansTable = "observer_spans";
    public const string LogsTable = "observer_logs";

    /// <summary>Number of recent insert blocks each MergeTree table remembers for deduplication (TOBS-85). A
    /// non-replicated MergeTree table defaults to 0 (no deduplication), so the sink's
    /// <c>insert_deduplication_token</c> would be ignored without it.</summary>
    public const int DedupWindow = 1000;

    /// <summary>Enable block deduplication on an existing or new table (idempotent).</summary>
    public static string EnableDedup(string table) =>
        $"ALTER TABLE {table} MODIFY SETTING non_replicated_deduplication_window = {DedupWindow}";

    private static string CreateSpans(int retentionDays) => $@"
CREATE TABLE IF NOT EXISTS {SpansTable} (
    id UUID,
    project_id UUID,
    service_id UUID,
    environment_id Nullable(UUID),
    version_id UUID,
    trace_id String,
    span_id String,
    parent_span_id Nullable(String),
    name String,
    kind Int32,
    start_unix_nano Int64,
    end_unix_nano Int64,
    duration_nano Int64,
    status_code Int32,
    status_message Nullable(String),
    instance_id String,
    attributes String,
    fingerprint Nullable(String),
    rolled_up UInt8 DEFAULT 0,
    receipt_id String,
    received_at DateTime64(9, 'UTC'),
    INDEX idx_fingerprint fingerprint TYPE bloom_filter GRANULARITY 4
) ENGINE = MergeTree ORDER BY (project_id, service_id, start_unix_nano)
  TTL toDateTime(received_at) + INTERVAL {retentionDays} DAY";

    private static string CreateLogs(int retentionDays) => $@"
CREATE TABLE IF NOT EXISTS {LogsTable} (
    id UUID,
    project_id UUID,
    service_id UUID,
    environment_id Nullable(UUID),
    version_id UUID,
    time_unix_nano Int64,
    severity_number Int32,
    severity_text Nullable(String),
    body Nullable(String),
    trace_id Nullable(String),
    span_id Nullable(String),
    instance_id String,
    attributes String,
    fingerprint Nullable(String),
    rolled_up UInt8 DEFAULT 0,
    receipt_id String,
    received_at DateTime64(9, 'UTC'),
    INDEX idx_fingerprint fingerprint TYPE bloom_filter GRANULARITY 4,
    INDEX idx_received_at received_at TYPE minmax GRANULARITY 1
) ENGINE = MergeTree ORDER BY (project_id, service_id, time_unix_nano)
  TTL toDateTime(received_at) + INTERVAL {retentionDays} DAY";

    private static string AddFingerprint(string table) =>
        $"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS fingerprint Nullable(String) AFTER attributes";

    private static string AddRolledUp(string table) =>
        $"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS rolled_up UInt8 DEFAULT 0 AFTER fingerprint";

    // FIRST keeps the column order identical to a freshly created table.
    private static string AddId(string table) =>
        $"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS id UUID FIRST";

    // Live tail reads logs in received order (TOBS-150). Rows land in received order, so each new part spans a short
    // stretch of received_at, and a poll's lower bound skips every part and granule wholly before it. Parts written
    // before the index existed carry none and are read in full until a merge rewrites them.
    private const string AddReceivedAtIndex =
        $"ALTER TABLE {LogsTable} ADD INDEX IF NOT EXISTS idx_received_at received_at TYPE minmax GRANULARITY 1";

    private static string AddFingerprintIndex(string table) =>
        $"ALTER TABLE {table} ADD INDEX IF NOT EXISTS idx_fingerprint fingerprint TYPE bloom_filter GRANULARITY 4";

    /// <summary>Create the telemetry tables if they do not exist, and apply the retention TTL (TOBS-24). The
    /// ALTER MODIFY TTL ensures an existing table (created before TTL, or with a different window) adopts the
    /// configured retention. Also ensures the materialized rollup (TOBS-25, <see cref="ClickHouseRollupSchema"/>)
    /// under its own, longer, <paramref name="rollupRetentionDays"/>.</summary>
    public static async Task EnsureAsync(
        string connectionString, int retentionDays = 30,
        int rollupRetentionDays = ClickHouseRollupSchema.DefaultRetentionDays, CancellationToken ct = default)
    {
        var days = retentionDays > 0 ? retentionDays : 30;
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        var statements = new[]
        {
            CreateSpans(days),
            CreateLogs(days),
            $"ALTER TABLE {SpansTable} MODIFY TTL toDateTime(received_at) + INTERVAL {days} DAY",
            $"ALTER TABLE {LogsTable} MODIFY TTL toDateTime(received_at) + INTERVAL {days} DAY",
            // TOBS-35: upgrade tables created before the fingerprint column existed. AFTER attributes keeps the
            // column order identical to a freshly created table.
            AddFingerprint(SpansTable),
            AddFingerprint(LogsTable),
            AddFingerprintIndex(SpansTable),
            AddFingerprintIndex(LogsTable),
            // TOBS-66: rows from before the live rollup read as 0 (not rolled up), which is what the backfill folds.
            AddRolledUp(SpansTable),
            AddRolledUp(LogsTable),
            // TOBS-143: the document id, which tables created before it existed read as the empty id.
            AddId(SpansTable),
            AddId(LogsTable),
            // TOBS-150: live tail's received-order bound.
            AddReceivedAtIndex,
            // TOBS-85: let a retried insert (same deduplication token) be dropped instead of duplicated.
            EnableDedup(SpansTable),
            EnableDedup(LogsTable),
        };
        foreach (var ddl in statements)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = ddl;
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await ClickHouseRollupSchema.EnsureAsync(connectionString, rollupRetentionDays, ct);
    }
}
