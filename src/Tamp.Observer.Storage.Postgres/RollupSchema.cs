using Npgsql;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// DDL and upsert SQL for the materialized time-bucketed rollup (TOBS-25). These are raw SQL tables (not Marten
/// documents) because the on-admit maintenance needs an atomic server-side increment
/// (<c>ON CONFLICT DO UPDATE SET x = x + excluded.x</c>) and element-wise histogram addition, which Marten's
/// document API cannot express. The evaluator (the writer) ensures them at startup, mirroring
/// <c>ClickHouseSchema.EnsureAsync</c>. Lives in the same <c>observer</c> schema as the Marten documents so the
/// DuckDB accelerator can read it over the existing ATTACH.
/// <para>Each rollup table has a <c>_backfill</c> twin (TOBS-74) with the same key and columns, holding what
/// <see cref="PostgresRollupBackfill"/> folded from stored telemetry that the live rollup never counted. The twins
/// are rebuilt from scratch on every backfill run (which is what makes the backfill idempotent), are pruned on the
/// same retention as the live tables, and every rollup read adds a twin's rows to its live table's
/// (<see cref="LiveAndBackfill"/>).</para>
/// <para>Every rollup table is keyed by the event's Environment and Version too (TOBS-161, <c>environment_id</c> and
/// <c>version_id</c>, the all-zero id for unknown), so the rollup reads honour the filter bar's scope. An install from
/// before them gains both columns in place (a constant default, so no table rewrite), and its existing rows read as
/// unknown. Its primary key, which the upserts' conflict target names, is widened by <see cref="EnsureDimensionKeysAsync"/>
/// only by the process that alone writes the table: the evaluator holding its writer lock, before it writes, for the live
/// tables, and the backfill for the twins it rebuilds. Swapped earlier, an older evaluator still writing would find no
/// constraint matching its conflict target.</para>
/// </summary>
public static class RollupSchema
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    public const string SignalTable = "observer_rollup_signal";
    public const string OperationTable = "observer_rollup_operation";
    public const string IssueTable = "observer_rollup_issue";
    public const string SessionTable = "observer_rollup_issue_session";

    /// <summary>The four rollup tables the reads aggregate (and the backfill mirrors).</summary>
    public static readonly string[] RollupTables = [SignalTable, OperationTable, IssueTable, SessionTable];

    /// <summary>The backfill twin of a rollup table (TOBS-74).</summary>
    public static string Backfill(string table) => table + "_backfill";

    /// <summary>A derived table yielding <paramref name="columns"/> of every row of <paramref name="table"/> and of
    /// its backfill twin that match <paramref name="where"/>, for a rollup read to aggregate as one table. The live
    /// rollup and its twin never count the same event, so their rows simply add.</summary>
    /// <param name="withBackfill">False reads the live table alone: the fallback when the twin does not exist yet
    /// (see <see cref="ReadWithBackfillFallbackAsync"/>).</param>
    public static string LiveAndBackfill(string table, string columns, string where, bool withBackfill = true) =>
        $"(SELECT {columns} FROM {Schema}.{table} WHERE {where} "
        + (withBackfill ? $"UNION ALL SELECT {columns} FROM {Schema}.{Backfill(table)} WHERE {where}" : "")
        + ")";

    /// <summary>Run a rollup read that adds the backfill twins. An API upgraded before the evaluator's schema ensure
    /// step has created the twins (TOBS-79) hits undefined_table on the first attempt: the read then runs again over
    /// the live rollup alone, and only if that table is missing too (a fresh install) does it read as empty.
    /// The error is raised while the statement is planned, before any row reaches the caller, so the retry cannot
    /// double count. A read made of several statements wraps each one separately.</summary>
    public static async Task ReadWithBackfillFallbackAsync(Func<bool, Task> read)
    {
        try { await read(true); }
        catch (PostgresException ex) when (ex.SqlState == "42P01")
        {
            try { await read(false); }
            catch (PostgresException ex2) when (ex2.SqlState == "42P01") { }
        }
    }

    /// <summary>The all-zero id the dimension columns default to: unknown (<see cref="Tamp.Observer.Storage.Abstractions.RollupDimensions.Unknown"/>).</summary>
    private const string UnknownId = "'00000000-0000-0000-0000-000000000000'::uuid";

    // The Environment and Version columns every rollup table carries (TOBS-161).
    private const string DimensionColumns = $@"
    environment_id uuid NOT NULL DEFAULT {UnknownId},
    version_id     uuid NOT NULL DEFAULT {UnknownId},";

    /// <summary>The dimension columns, in key order.</summary>
    public static readonly string[] Dimensions = ["environment_id", "version_id"];

    // Added in place on an install from before TOBS-161: a constant default, so existing rows are not rewritten and read
    // as unknown. Each is added only when missing (TOBS-157).
    private static (string Column, string Sql)[] DimensionAlters(string table) =>
        [.. Dimensions.Select(c => (c, $"ALTER TABLE {Schema}.{table} ADD COLUMN IF NOT EXISTS {c} uuid NOT NULL DEFAULT {UnknownId};"))];

    /// <summary>Each rollup table's key: the key it had before TOBS-161, then the Environment and Version. Appended, so
    /// the reads that lead with the project, service and bucket keep using the key's index.</summary>
    public static IReadOnlyList<string> KeyColumns(string table)
    {
        var name = table.EndsWith("_backfill", StringComparison.Ordinal) ? table[..^"_backfill".Length] : table;
        string[] coarse = name switch
        {
            SignalTable => ["project_id", "service_id", "signal", "bucket_start"],
            OperationTable => ["project_id", "service_id", "operation", "bucket_start"],
            IssueTable => ["project_id", "service_id", "fingerprint", "bucket_start"],
            SessionTable => ["project_id", "service_id", "fingerprint", "session_id"],
            _ => throw new ArgumentException($"{table} is not a rollup table", nameof(table)),
        };
        return [.. coarse, .. Dimensions];
    }

    private static string PrimaryKey(string table) => $"PRIMARY KEY ({string.Join(", ", KeyColumns(table))})";

    private static string CreateSignal(string table) => $@"
CREATE TABLE IF NOT EXISTS {Schema}.{table} (
    project_id   uuid   NOT NULL,
    service_id   uuid   NOT NULL,{DimensionColumns}
    signal       text   NOT NULL,
    bucket_start bigint NOT NULL,
    event_count  bigint NOT NULL DEFAULT 0,
    error_count  bigint NOT NULL DEFAULT 0,
    bytes        bigint NOT NULL DEFAULT 0,
    lat_hist     bigint[] NOT NULL,
    fresh_hist   bigint[] NOT NULL,
    admit_hist   bigint[],
    admit_max    bigint NOT NULL DEFAULT 0,
    lat_max      bigint NOT NULL DEFAULT 0,
    {PrimaryKey(table)}
);";

    // The raw-bucket wait (received to admitted, TOBS-33) arrived after the table shipped: add it in place on
    // existing installs. admit_hist stays nullable so rows written before it read as "no samples". The
    // instance-wide health reads slice by time alone, which the (project, service, signal, bucket) key cannot serve,
    // so each signal table (the live one and its backfill twin, TOBS-74) gets its own bucket_start index, built
    // separately and concurrently (TOBS-85, see BucketIndexSql). Each column is added only when it is missing, since
    // even ADD COLUMN IF NOT EXISTS takes an ACCESS EXCLUSIVE lock on the table (TOBS-157).
    private static (string Column, string Sql)[] AdmitColumns(string table) =>
    [
        ("admit_hist", $"ALTER TABLE {Schema}.{table} ADD COLUMN IF NOT EXISTS admit_hist bigint[];"),
        ("admit_max", $"ALTER TABLE {Schema}.{table} ADD COLUMN IF NOT EXISTS admit_max bigint NOT NULL DEFAULT 0;"),
    ];

    // The longest duration in lat_hist (TOBS-143), which bounds the percentile read back from it. Added in place on
    // existing installs, only when missing (TOBS-157); rows written before it read 0, "not recorded", which never
    // clamps.
    private static string AddLatMax(string table) =>
        $"ALTER TABLE {Schema}.{table} ADD COLUMN IF NOT EXISTS lat_max bigint NOT NULL DEFAULT 0;";

    /// <summary>Name of the instance-wide bucket_start index on a signal rollup table.</summary>
    public static string BucketIndexName(string table) => table + "_bucket";

    /// <summary>Builds a signal table's bucket index without blocking rollup writes (TOBS-85). CONCURRENTLY cannot run
    /// inside a transaction or a multi-statement batch, so it is always sent as its own statement on a plain
    /// connection.</summary>
    public static string BucketIndexSql(string table) =>
        $"CREATE INDEX CONCURRENTLY IF NOT EXISTS {BucketIndexName(table)} ON {Schema}.{table} (bucket_start)";

    private static string CreateOperation(string table) => $@"
CREATE TABLE IF NOT EXISTS {Schema}.{table} (
    project_id   uuid   NOT NULL,
    service_id   uuid   NOT NULL,{DimensionColumns}
    operation    text   NOT NULL,
    bucket_start bigint NOT NULL,
    count        bigint NOT NULL DEFAULT 0,
    error_count  bigint NOT NULL DEFAULT 0,
    lat_hist     bigint[] NOT NULL,
    lat_max      bigint NOT NULL DEFAULT 0,
    {PrimaryKey(table)}
);";

    private static string CreateIssue(string table) => $@"
CREATE TABLE IF NOT EXISTS {Schema}.{table} (
    project_id   uuid   NOT NULL,
    service_id   uuid   NOT NULL,{DimensionColumns}
    fingerprint  text   NOT NULL,
    bucket_start bigint NOT NULL,
    count        bigint NOT NULL DEFAULT 0,
    {PrimaryKey(table)}
);";

    private static string CreateIssueSession(string table) => $@"
CREATE TABLE IF NOT EXISTS {Schema}.{table} (
    project_id     uuid   NOT NULL,
    service_id     uuid   NOT NULL,{DimensionColumns}
    fingerprint    text   NOT NULL,
    session_id     text   NOT NULL,
    last_seen_nano bigint NOT NULL,
    {PrimaryKey(table)}
);";

    private const string HistAddFnName = "observer_hist_add";

    // Element-wise add of two fixed-length (32) bigint[] histograms, order-preserving. Replaced only when the stored
    // body differs (TOBS-157), so a restart does not rewrite the catalog row.
    private static readonly string HistAddFn = $@"
CREATE OR REPLACE FUNCTION {Schema}.{HistAddFnName}(a bigint[], b bigint[]) RETURNS bigint[] AS $$
    SELECT array_agg(COALESCE(a[i], 0) + COALESCE(b[i], 0) ORDER BY i)
    FROM generate_series(1, 32) AS i;
$$ LANGUAGE sql IMMUTABLE;";

    /// <summary>Upsert one signal bucket. Placeholders are '?' for Marten's <c>QueueSqlCommand</c>; parameter
    /// order: project_id, service_id, signal, bucket_start, event_count, error_count, bytes, lat_hist, fresh_hist,
    /// admit_hist, admit_max, lat_max, environment_id, version_id. A NULL stored admit_hist (a pre-TOBS-33 row) adds as
    /// zeros. The conflict target is the key with its Environment and Version (TOBS-161).</summary>
    public const string UpsertSignalSql = @"
INSERT INTO observer.observer_rollup_signal
    (project_id, service_id, signal, bucket_start, event_count, error_count, bytes, lat_hist, fresh_hist, admit_hist, admit_max, lat_max,
     environment_id, version_id)
VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
ON CONFLICT (project_id, service_id, signal, bucket_start, environment_id, version_id) DO UPDATE SET
    event_count = observer_rollup_signal.event_count + excluded.event_count,
    error_count = observer_rollup_signal.error_count + excluded.error_count,
    bytes       = observer_rollup_signal.bytes       + excluded.bytes,
    lat_hist    = observer.observer_hist_add(observer_rollup_signal.lat_hist, excluded.lat_hist),
    fresh_hist  = observer.observer_hist_add(observer_rollup_signal.fresh_hist, excluded.fresh_hist),
    admit_hist  = observer.observer_hist_add(observer_rollup_signal.admit_hist, excluded.admit_hist),
    admit_max   = GREATEST(observer_rollup_signal.admit_max, excluded.admit_max),
    lat_max     = GREATEST(observer_rollup_signal.lat_max, excluded.lat_max);";

    /// <summary>Upsert one operation bucket. Order: project_id, service_id, operation, bucket_start, count,
    /// error_count, lat_hist, lat_max, environment_id, version_id.</summary>
    public const string UpsertOperationSql = @"
INSERT INTO observer.observer_rollup_operation
    (project_id, service_id, operation, bucket_start, count, error_count, lat_hist, lat_max, environment_id, version_id)
VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
ON CONFLICT (project_id, service_id, operation, bucket_start, environment_id, version_id) DO UPDATE SET
    count       = observer_rollup_operation.count       + excluded.count,
    error_count = observer_rollup_operation.error_count + excluded.error_count,
    lat_hist    = observer.observer_hist_add(observer_rollup_operation.lat_hist, excluded.lat_hist),
    lat_max     = GREATEST(observer_rollup_operation.lat_max, excluded.lat_max);";

    /// <summary>Upsert one issue-occurrence bucket. Order: project_id, service_id, fingerprint, bucket_start, count,
    /// environment_id, version_id.</summary>
    public const string UpsertIssueSql = @"
INSERT INTO observer.observer_rollup_issue (project_id, service_id, fingerprint, bucket_start, count, environment_id, version_id)
VALUES (?, ?, ?, ?, ?, ?, ?)
ON CONFLICT (project_id, service_id, fingerprint, bucket_start, environment_id, version_id) DO UPDATE SET
    count = observer_rollup_issue.count + excluded.count;";

    /// <summary>Record a distinct (fingerprint, session) per Environment and Version. Order: project_id, service_id,
    /// fingerprint, session_id, last_seen_nano, environment_id, version_id. Keeps the latest time the pair was seen.</summary>
    public const string UpsertSessionSql = @"
INSERT INTO observer.observer_rollup_issue_session (project_id, service_id, fingerprint, session_id, last_seen_nano, environment_id, version_id)
VALUES (?, ?, ?, ?, ?, ?, ?)
ON CONFLICT (project_id, service_id, fingerprint, session_id, environment_id, version_id) DO UPDATE SET
    last_seen_nano = GREATEST(observer_rollup_issue_session.last_seen_nano, excluded.last_seen_nano);";

    /// <summary>Delete rollup rows older than @cutoff (bucket_start, or last_seen_nano for the session set), from
    /// the live tables and their backfill twins alike. TOBS-25 retention: the rollup is bounded even though raw
    /// span/log retention (TOBS-24) is not built yet.</summary>
    public static readonly string[] PruneSql = RollupTables
        .SelectMany(t => new[] { t, Backfill(t) })
        .Select(t => $"DELETE FROM {Schema}.{t} WHERE {(t.StartsWith(SessionTable, StringComparison.Ordinal) ? "last_seen_nano" : "bucket_start")} < @cutoff")
        .ToArray();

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

    // Serializes this DDL between processes (TOBS-152): two concurrent CREATE ... IF NOT EXISTS can collide on the
    // catalog, and two CREATE OR REPLACE FUNCTION on the same function fail with "tuple concurrently updated". A
    // session lock, since CREATE INDEX CONCURRENTLY cannot run inside a transaction.
    private const long DdlLockKey = 0x746F62735F727531; // "tobs_ru1"

    /// <summary>Create the rollup schema objects, backfill twins included, where they do not exist (idempotent, safe
    /// to race). On an up-to-date database it only reads the catalog (TOBS-157).</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = await SessionAdvisoryLock.OpenUnpooledAsync(connectionString, ct);
        await SessionAdvisoryLock.AcquireAsync(conn, DdlLockKey, ct);
        try
        {
            await EnsureLockedAsync(conn, ct);
        }
        finally
        {
            await SessionAdvisoryLock.ReleaseAsync(conn, DdlLockKey);
        }
    }

    private static async Task EnsureLockedAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        var plan = (await SchemaCatalog.ReadAsync(conn, null, ct)).Plan().EnsureSchema();
        // The live tables, then their backfill twins (TOBS-74): same key and columns, rebuilt by every backfill run.
        foreach (var backfill in new[] { false, true })
        {
            string Name(string table) => backfill ? Backfill(table) : table;
            var signal = Name(SignalTable);
            var operation = Name(OperationTable);
            plan.Table(signal, CreateSignal(signal));
            foreach (var (column, sql) in AdmitColumns(signal))
                plan.Column(signal, column, sql);
            plan.Column(signal, "lat_max", AddLatMax(signal))
                .Table(operation, CreateOperation(operation))
                .Column(operation, "lat_max", AddLatMax(operation))
                .Table(Name(IssueTable), CreateIssue(Name(IssueTable)))
                .Table(Name(SessionTable), CreateIssueSession(Name(SessionTable)));
            // The Environment and Version (TOBS-161), added in place to a table from before them.
            foreach (var table in RollupTables.Select(Name))
            foreach (var (column, sql) in DimensionAlters(table))
                plan.Column(table, column, sql);
        }
        plan.Function(HistAddFnName, HistAddFn);

        // One statement at a time, outside a transaction, as before: the index builds below cannot run in one.
        foreach (var ddl in plan.Statements)
        {
            await using var cmd = new NpgsqlCommand(ddl, conn);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        foreach (var table in new[] { SignalTable, Backfill(SignalTable) })
            await EnsureIndexConcurrentlyAsync(conn, BucketIndexName(table), BucketIndexSql(table), ct);
    }

    /// <summary>The unique index a rollup table's widened key is built as before it becomes the primary key (TOBS-161).</summary>
    public static string DimensionKeyIndexName(string table) => table + "_dims";

    /// <summary>
    /// Widen each rollup table's primary key to take the Environment and Version (TOBS-161) where it does not yet: the
    /// key is built as a unique index concurrently (so rollup writes go on during the build), then swapped in for the old
    /// primary key in one short catalog-only ALTER. Every existing row has the unknown Environment and Version, so the
    /// old key's uniqueness carries over. A table created since already has the widened key and is left alone, as is
    /// every table on an up-to-date database (one catalog read). Must run after <see cref="EnsureAsync"/>, and only from
    /// the process that alone writes the tables it widens: the conflict target of an older writer's upserts no longer
    /// matches any constraint once the key is swapped. <paramref name="liveTables"/> false widens the backfill twins
    /// only (the backfill, which alone rebuilds them).
    /// </summary>
    public static async Task EnsureDimensionKeysAsync(string connectionString, bool liveTables = true, CancellationToken ct = default)
    {
        await using var conn = await SessionAdvisoryLock.OpenUnpooledAsync(connectionString, ct);
        await SessionAdvisoryLock.AcquireAsync(conn, DdlLockKey, ct);
        try
        {
            var tables = RollupTables.Select(Backfill);
            if (liveTables)
                tables = RollupTables.Concat(tables);
            foreach (var table in tables)
                await EnsureDimensionKeyAsync(conn, table, ct);
        }
        finally
        {
            await SessionAdvisoryLock.ReleaseAsync(conn, DdlLockKey);
        }
    }

    private static async Task EnsureDimensionKeyAsync(NpgsqlConnection conn, string table, CancellationToken ct)
    {
        // The primary key's name and columns, or nothing when the table has none (it always does) or does not exist.
        const string keySql = @"
SELECT c.conname, array_agg(a.attname::text ORDER BY k.ord)
FROM pg_constraint c
JOIN pg_class t ON t.oid = c.conrelid
JOIN pg_namespace n ON n.oid = t.relnamespace
CROSS JOIN LATERAL unnest(c.conkey) WITH ORDINALITY AS k(attnum, ord)
JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
WHERE n.nspname = @schema AND t.relname = @table AND c.contype = 'p'
GROUP BY c.conname";
        string? keyName = null;
        string[] columns = [];
        await using (var cmd = new NpgsqlCommand(keySql, conn))
        {
            cmd.Parameters.AddWithValue("schema", Schema);
            cmd.Parameters.AddWithValue("table", table);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
                (keyName, columns) = (reader.GetString(0), reader.GetFieldValue<string[]>(1));
        }
        var wanted = KeyColumns(table);
        if (keyName is null || columns.SequenceEqual(wanted, StringComparer.Ordinal))
            return;

        var index = DimensionKeyIndexName(table);
        await EnsureIndexConcurrentlyAsync(conn, index,
            $"CREATE UNIQUE INDEX CONCURRENTLY IF NOT EXISTS {index} ON {Schema}.{table} ({string.Join(", ", wanted)})", ct);
        await using var swap = new NpgsqlCommand(
            $"ALTER TABLE {Schema}.{table} DROP CONSTRAINT {keyName}, ADD CONSTRAINT {keyName} PRIMARY KEY USING INDEX {index}", conn);
        await swap.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Create an index with CREATE INDEX CONCURRENTLY IF NOT EXISTS, as its own statement (TOBS-85). An
    /// interrupted concurrent build leaves an INVALID index that IF NOT EXISTS then skips forever, so an invalid one
    /// (pg_index.indisvalid false) is dropped, also concurrently, and rebuilt. A valid one is left alone without
    /// sending the CREATE at all (TOBS-157): even with IF NOT EXISTS it takes a SHARE UPDATE EXCLUSIVE lock on the
    /// table before it finds the index. The connection must not be inside a transaction.</summary>
    public static async Task EnsureIndexConcurrentlyAsync(
        NpgsqlConnection conn, string indexName, string createSql, CancellationToken ct = default)
    {
        // Null when the index does not exist, else whether it is valid.
        const string stateSql = @"
SELECT i.indisvalid FROM pg_index i
JOIN pg_class c ON c.oid = i.indexrelid
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = @schema AND c.relname = @name";
        await using (var check = new NpgsqlCommand(stateSql, conn))
        {
            check.Parameters.AddWithValue("schema", Schema);
            check.Parameters.AddWithValue("name", indexName);
            switch (await check.ExecuteScalarAsync(ct))
            {
                case true:
                    return;
                case false:
                    await using (var drop = new NpgsqlCommand($"DROP INDEX CONCURRENTLY IF EXISTS {Schema}.{indexName}", conn))
                        await drop.ExecuteNonQueryAsync(ct);
                    break;
            }
        }

        await using var create = new NpgsqlCommand(createSql, conn);
        await create.ExecuteNonQueryAsync(ct);
    }
}
