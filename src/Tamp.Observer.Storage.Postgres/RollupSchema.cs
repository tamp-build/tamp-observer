using Npgsql;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// DDL and upsert SQL for the materialized time-bucketed rollup (TOBS-25). These are raw SQL tables (not Marten
/// documents) because the on-admit maintenance needs an atomic server-side increment
/// (<c>ON CONFLICT DO UPDATE SET x = x + excluded.x</c>) and element-wise histogram addition, which Marten's
/// document API cannot express. The evaluator (the writer) ensures them at startup, mirroring
/// <c>ClickHouseSchema.EnsureAsync</c>. Lives in the same <c>observer</c> schema as the Marten documents so the
/// DuckDB accelerator can read it over the existing ATTACH.
/// </summary>
public static class RollupSchema
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    private static readonly string CreateSignal = $@"
CREATE SCHEMA IF NOT EXISTS {Schema};
CREATE TABLE IF NOT EXISTS {Schema}.observer_rollup_signal (
    project_id   uuid   NOT NULL,
    service_id   uuid   NOT NULL,
    signal       text   NOT NULL,
    bucket_start bigint NOT NULL,
    event_count  bigint NOT NULL DEFAULT 0,
    error_count  bigint NOT NULL DEFAULT 0,
    bytes        bigint NOT NULL DEFAULT 0,
    lat_hist     bigint[] NOT NULL,
    fresh_hist   bigint[] NOT NULL,
    admit_hist   bigint[],
    admit_max    bigint NOT NULL DEFAULT 0,
    PRIMARY KEY (project_id, service_id, signal, bucket_start)
);";

    // The raw-bucket wait (received to admitted, TOBS-33) arrived after the table shipped: add it in place on
    // existing installs. admit_hist stays nullable so rows written before it read as "no samples". The
    // instance-wide health reads slice by time alone, which the (project, service, signal, bucket) key cannot serve,
    // so they get their own bucket_start index.
    private static readonly string AddAdmitColumns = $@"
ALTER TABLE {Schema}.observer_rollup_signal ADD COLUMN IF NOT EXISTS admit_hist bigint[];
ALTER TABLE {Schema}.observer_rollup_signal ADD COLUMN IF NOT EXISTS admit_max bigint NOT NULL DEFAULT 0;";

    /// <summary>Name of the instance-wide bucket_start index on the signal rollup.</summary>
    public const string BucketIndexName = "observer_rollup_signal_bucket";

    /// <summary>Builds the bucket index without blocking rollup writes (TOBS-85). CONCURRENTLY cannot run inside a
    /// transaction or a multi-statement batch, so it is always sent as its own statement on a plain connection.</summary>
    public static readonly string CreateBucketIndexSql =
        $"CREATE INDEX CONCURRENTLY IF NOT EXISTS {BucketIndexName} ON {Schema}.observer_rollup_signal (bucket_start)";

    private static readonly string CreateOperation = $@"
CREATE TABLE IF NOT EXISTS {Schema}.observer_rollup_operation (
    project_id   uuid   NOT NULL,
    service_id   uuid   NOT NULL,
    operation    text   NOT NULL,
    bucket_start bigint NOT NULL,
    count        bigint NOT NULL DEFAULT 0,
    error_count  bigint NOT NULL DEFAULT 0,
    lat_hist     bigint[] NOT NULL,
    PRIMARY KEY (project_id, service_id, operation, bucket_start)
);";

    private static readonly string CreateIssue = $@"
CREATE TABLE IF NOT EXISTS {Schema}.observer_rollup_issue (
    project_id   uuid   NOT NULL,
    service_id   uuid   NOT NULL,
    fingerprint  text   NOT NULL,
    bucket_start bigint NOT NULL,
    count        bigint NOT NULL DEFAULT 0,
    PRIMARY KEY (project_id, service_id, fingerprint, bucket_start)
);";

    private static readonly string CreateIssueSession = $@"
CREATE TABLE IF NOT EXISTS {Schema}.observer_rollup_issue_session (
    project_id     uuid   NOT NULL,
    service_id     uuid   NOT NULL,
    fingerprint    text   NOT NULL,
    session_id     text   NOT NULL,
    last_seen_nano bigint NOT NULL,
    PRIMARY KEY (project_id, service_id, fingerprint, session_id)
);";

    // Element-wise add of two fixed-length (32) bigint[] histograms, order-preserving.
    private static readonly string HistAddFn = $@"
CREATE OR REPLACE FUNCTION {Schema}.observer_hist_add(a bigint[], b bigint[]) RETURNS bigint[] AS $$
    SELECT array_agg(COALESCE(a[i], 0) + COALESCE(b[i], 0) ORDER BY i)
    FROM generate_series(1, 32) AS i;
$$ LANGUAGE sql IMMUTABLE;";

    /// <summary>Upsert one signal bucket. Placeholders are '?' for Marten's <c>QueueSqlCommand</c>; parameter
    /// order: project_id, service_id, signal, bucket_start, event_count, error_count, bytes, lat_hist, fresh_hist,
    /// admit_hist, admit_max. A NULL stored admit_hist (a pre-TOBS-33 row) adds as zeros.</summary>
    public const string UpsertSignalSql = @"
INSERT INTO observer.observer_rollup_signal
    (project_id, service_id, signal, bucket_start, event_count, error_count, bytes, lat_hist, fresh_hist, admit_hist, admit_max)
VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
ON CONFLICT (project_id, service_id, signal, bucket_start) DO UPDATE SET
    event_count = observer_rollup_signal.event_count + excluded.event_count,
    error_count = observer_rollup_signal.error_count + excluded.error_count,
    bytes       = observer_rollup_signal.bytes       + excluded.bytes,
    lat_hist    = observer.observer_hist_add(observer_rollup_signal.lat_hist, excluded.lat_hist),
    fresh_hist  = observer.observer_hist_add(observer_rollup_signal.fresh_hist, excluded.fresh_hist),
    admit_hist  = observer.observer_hist_add(observer_rollup_signal.admit_hist, excluded.admit_hist),
    admit_max   = GREATEST(observer_rollup_signal.admit_max, excluded.admit_max);";

    /// <summary>Upsert one operation bucket. Order: project_id, service_id, operation, bucket_start, count,
    /// error_count, lat_hist.</summary>
    public const string UpsertOperationSql = @"
INSERT INTO observer.observer_rollup_operation
    (project_id, service_id, operation, bucket_start, count, error_count, lat_hist)
VALUES (?, ?, ?, ?, ?, ?, ?)
ON CONFLICT (project_id, service_id, operation, bucket_start) DO UPDATE SET
    count       = observer_rollup_operation.count       + excluded.count,
    error_count = observer_rollup_operation.error_count + excluded.error_count,
    lat_hist    = observer.observer_hist_add(observer_rollup_operation.lat_hist, excluded.lat_hist);";

    /// <summary>Upsert one issue-occurrence bucket. Order: project_id, service_id, fingerprint, bucket_start, count.</summary>
    public const string UpsertIssueSql = @"
INSERT INTO observer.observer_rollup_issue (project_id, service_id, fingerprint, bucket_start, count)
VALUES (?, ?, ?, ?, ?)
ON CONFLICT (project_id, service_id, fingerprint, bucket_start) DO UPDATE SET
    count = observer_rollup_issue.count + excluded.count;";

    /// <summary>Record a distinct (fingerprint, session). Order: project_id, service_id, fingerprint, session_id,
    /// last_seen_nano. Keeps the latest time the pair was seen.</summary>
    public const string UpsertSessionSql = @"
INSERT INTO observer.observer_rollup_issue_session (project_id, service_id, fingerprint, session_id, last_seen_nano)
VALUES (?, ?, ?, ?, ?)
ON CONFLICT (project_id, service_id, fingerprint, session_id) DO UPDATE SET
    last_seen_nano = GREATEST(observer_rollup_issue_session.last_seen_nano, excluded.last_seen_nano);";

    /// <summary>Delete rollup rows older than @cutoff (bucket_start, or last_seen_nano for the session set).
    /// TOBS-25 retention: the rollup is bounded even though raw span/log retention (TOBS-24) is not built yet.</summary>
    public static readonly string[] PruneSql =
    [
        "DELETE FROM observer.observer_rollup_signal WHERE bucket_start < @cutoff",
        "DELETE FROM observer.observer_rollup_operation WHERE bucket_start < @cutoff",
        "DELETE FROM observer.observer_rollup_issue WHERE bucket_start < @cutoff",
        "DELETE FROM observer.observer_rollup_issue_session WHERE last_seen_nano < @cutoff",
    ];

    /// <summary>Delete rollup rows older than the cutoff (Unix nanos). Returns total rows removed.</summary>
    public static async Task<int> PruneAsync(string connectionString, long cutoffNano, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        var removed = 0;
        foreach (var sql in PruneSql)
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("cutoff", cutoffNano);
            removed += await cmd.ExecuteNonQueryAsync(ct);
        }
        return removed;
    }

    /// <summary>Create the rollup schema objects if they do not exist (idempotent).</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        foreach (var ddl in new[] { CreateSignal, AddAdmitColumns, CreateOperation, CreateIssue, CreateIssueSession, HistAddFn })
        {
            await using var cmd = new NpgsqlCommand(ddl, conn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await EnsureIndexConcurrentlyAsync(conn, BucketIndexName, CreateBucketIndexSql, ct);
    }

    /// <summary>Create an index with CREATE INDEX CONCURRENTLY IF NOT EXISTS, as its own statement (TOBS-85). An
    /// interrupted concurrent build leaves an INVALID index that IF NOT EXISTS then skips forever, so an invalid one
    /// (pg_index.indisvalid false) is dropped, also concurrently, and rebuilt. The connection must not be inside a
    /// transaction.</summary>
    public static async Task EnsureIndexConcurrentlyAsync(
        NpgsqlConnection conn, string indexName, string createSql, CancellationToken ct = default)
    {
        const string invalidSql = @"
SELECT EXISTS (
    SELECT 1 FROM pg_index i
    JOIN pg_class c ON c.oid = i.indexrelid
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = @schema AND c.relname = @name AND NOT i.indisvalid)";
        await using (var check = new NpgsqlCommand(invalidSql, conn))
        {
            check.Parameters.AddWithValue("schema", Schema);
            check.Parameters.AddWithValue("name", indexName);
            if ((bool)(await check.ExecuteScalarAsync(ct))!)
            {
                await using var drop = new NpgsqlCommand($"DROP INDEX CONCURRENTLY IF EXISTS {Schema}.{indexName}", conn);
                await drop.ExecuteNonQueryAsync(ct);
            }
        }

        await using var create = new NpgsqlCommand(createSql, conn);
        await create.ExecuteNonQueryAsync(ct);
    }
}
