using ClickHouse.Client.ADO;
using Tamp.Observer.Domain;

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
/// same object. Rows stored before it existed read the empty id until the ensure backfills them (TOBS-159,
/// <see cref="BackfillIdsAsync"/>) with an id derived from the row itself; a minmax skip index on it keeps the check
/// for such rows cheap on every later ensure.
/// </summary>
public static class ClickHouseSchema
{
    public const string SpansTable = "observer_spans";
    public const string LogsTable = "observer_logs";

    /// <summary>Number of recent insert blocks each MergeTree table remembers for deduplication (TOBS-85). A
    /// non-replicated MergeTree table defaults to 0 (no deduplication), so the sink's
    /// <c>insert_deduplication_token</c> would be ignored without it.</summary>
    public const int DedupWindow = 1000;

    internal const string DedupSetting = "non_replicated_deduplication_window";

    /// <summary>Enable block deduplication on a table created before it was part of the table's definition.</summary>
    internal static SchemaStep EnableDedup(string table) =>
        SchemaStep.Setting(table, DedupSetting, DedupWindow.ToString(System.Globalization.CultureInfo.InvariantCulture));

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
    INDEX idx_fingerprint fingerprint TYPE bloom_filter GRANULARITY 4,
    INDEX idx_id id TYPE minmax GRANULARITY 1,
    INDEX idx_received_at received_at TYPE minmax GRANULARITY 1
) ENGINE = MergeTree ORDER BY (project_id, service_id, start_unix_nano)
  TTL {Retention(retentionDays)}
  SETTINGS {DedupSetting} = {DedupWindow}";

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
    INDEX idx_id id TYPE minmax GRANULARITY 1,
    INDEX idx_received_at received_at TYPE minmax GRANULARITY 1
) ENGINE = MergeTree ORDER BY (project_id, service_id, time_unix_nano)
  TTL {Retention(retentionDays)}
  SETTINGS {DedupSetting} = {DedupWindow}";

    private static string Retention(int days) => $"toDateTime(received_at) + INTERVAL {days} DAY";

    // TOBS-159: the empty id is the smallest UUID, so a granule whose minimum id is above it holds no row to backfill,
    // and the check for such rows reads only this index wherever it has been built.
    private const string IdIndex = "idx_id";

    private const string EmptyId = "toUUID('00000000-0000-0000-0000-000000000000')";

    /// <summary>The id a row stored without one is given (TOBS-159): a UUID from the MD5 of the fields that identify
    /// the event and its delivery, each separated by a NUL so no two field lists hash the same text. A span is its
    /// trace and span id, start and the receipt it arrived in; a log has no id of its own in OTLP, so every field it
    /// carries goes in. Deterministic, so a mutation re-run on any part writes the same id, and two rows given the same
    /// id are the same event delivered twice, which the dedup window (TOBS-85) also treats as one.</summary>
    internal static string DerivedIdSql(string table) => table == SpansTable
        ? DerivedId("'span'", "toString(project_id)", "toString(service_id)", "trace_id", "span_id",
            "toString(start_unix_nano)", "toString(end_unix_nano)", "name", "receipt_id", "toString(received_at)")
        : DerivedId("'log'", "toString(project_id)", "toString(service_id)", "ifNull(trace_id, '')", "ifNull(span_id, '')",
            "toString(time_unix_nano)", "toString(severity_number)", "ifNull(severity_text, '')", "ifNull(body, '')",
            "attributes", "instance_id", "receipt_id", "toString(received_at)");

    private static string DerivedId(params string[] fields) =>
        $"reinterpretAsUUID(MD5(concatWithSeparator(char(0), {string.Join(", ", fields)})))";

    // The tables, their retention, and the columns added after tables could already exist: everything but the skip
    // indexes, which come after the id backfill.
    private static IEnumerable<SchemaStep> TableSteps(int days)
    {
        yield return SchemaStep.Create(SpansTable, CreateSpans(days));
        yield return SchemaStep.Create(LogsTable, CreateLogs(days));
        foreach (var table in new[] { SpansTable, LogsTable })
        {
            // A changed retention window reaches a table created under the previous one (TOBS-24).
            yield return SchemaStep.Ttl(table, Retention(days));
            // TOBS-35, TOBS-66, TOBS-143: columns tables created before them lack. AFTER and FIRST keep the column
            // order identical to a freshly created table. rolled_up reads 0 (not rolled up) on older rows, which is
            // what the backfill folds; id reads the empty id until BackfillIdsAsync gives it one.
            yield return SchemaStep.AddColumn(table, "fingerprint",
                $"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS fingerprint Nullable(String) AFTER attributes");
            yield return SchemaStep.AddColumn(table, "rolled_up",
                $"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS rolled_up UInt8 DEFAULT 0 AFTER fingerprint");
            yield return SchemaStep.AddColumn(table, "id", $"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS id UUID FIRST");
            // TOBS-85: let a retried insert (same deduplication token) be dropped instead of duplicated.
            yield return EnableDedup(table);
        }
    }

    // Skip indexes added after tables could already hold data, each built for the older parts once when it is added
    // (SchemaStep.AddIndex). After the id backfill, so the id index is built over the ids it wrote.
    private static IEnumerable<SchemaStep> IndexSteps()
    {
        foreach (var table in new[] { SpansTable, LogsTable })
        {
            yield return SchemaStep.AddIndex(table, "idx_fingerprint", "fingerprint TYPE bloom_filter GRANULARITY 4");
            yield return SchemaStep.AddIndex(table, IdIndex, "id TYPE minmax GRANULARITY 1");
            // A min/max skip index on received_at. Rows land in received order, so each new part spans a short stretch
            // of received_at, and a read bounded by received time skips every part and granule wholly outside it: live
            // tail's received-order poll on logs (TOBS-150) and the received bound of a chart-time window on spans and
            // logs (TOBS-156, see ReceivedBoundSql). Parts written before the index existed carry none, so it is
            // materialized for them once, as it is added (TOBS-159): until then each such read took them in full.
            yield return SchemaStep.AddIndex(table, "idx_received_at", "received_at TYPE minmax GRANULARITY 1");
        }
    }

    /// <summary>
    /// A raw row's chart time (TOBS-156) as a ClickHouse expression over <paramref name="timeColumn"/> (the row's own
    /// event time) and <c>received_at</c>: exactly <see cref="ClockSkewTolerance.ChartTime(long, long)"/>, with the
    /// received time truncated to milliseconds as <see cref="ClockSkewTolerance.ReceivedNano"/> truncates it. The
    /// rollup buckets every event at this time, so the reads that scan raw rows in place of the rollup, and the
    /// rollup backfill, key on it too.
    /// </summary>
    public static string ChartTimeSql(string timeColumn, ClockSkewTolerance skew)
    {
        const string received = "(intDiv(toUnixTimestamp64Nano(received_at), 1000000) * 1000000)";
        return $"if({received} <= 0 OR ({timeColumn} >= {received} - {skew.PastNano} AND {timeColumn} <= {received} + {skew.FutureNano}), "
            + $"{timeColumn}, {received})";
    }

    /// <summary>
    /// A bound on <c>received_at</c> that every row charted in a window meets, over the <c>{rfrom:Int64}</c> and
    /// <c>{rto:Int64}</c> parameters <see cref="ReceivedBound"/> computes: an event charted at its own time was
    /// received at most <see cref="ClockSkewTolerance.Future"/> before and <see cref="ClockSkewTolerance.Past"/> after
    /// it, and one charted at its received time was received in the window. A row with no received time charts at its
    /// own time and is always let through. Not needed for correctness (the chart-time predicate decides), but it lets
    /// the received_at skip index narrow a chart-time read that the event-time sort key cannot.
    /// </summary>
    public const string ReceivedBoundSql =
        "(received_at < fromUnixTimestamp64Nano(toInt64(1000000), 'UTC') "
        + "OR (received_at >= fromUnixTimestamp64Nano({rfrom:Int64}, 'UTC') AND received_at < fromUnixTimestamp64Nano({rto:Int64}, 'UTC')))";

    /// <summary>The <see cref="ReceivedBoundSql"/> parameters for a chart-time window [start, end), widened by a
    /// millisecond for the truncated received time and saturated so no bound overflows.</summary>
    public static (long From, long To) ReceivedBound(long start, long end, ClockSkewTolerance skew)
    {
        const long slack = 1_000_000;
        var from = start < long.MinValue + skew.FutureNano + slack ? 0 : Math.Max(0, start - skew.FutureNano - slack);
        var to = end > long.MaxValue - skew.PastNano - slack ? long.MaxValue : end + skew.PastNano + slack;
        return (from, to);
    }

    /// <summary>Create the telemetry tables if they do not exist, and apply the retention TTL (TOBS-24) when a table
    /// does not carry it, so an existing table (created before TTL, or with a different window) adopts the configured
    /// retention. Also ensures the materialized rollup (TOBS-25, <see cref="ClickHouseRollupSchema"/>) under its own,
    /// longer, <paramref name="rollupRetentionDays"/>, extended by the past bound of <paramref name="clockSkew"/>
    /// (TOBS-156; null: the default). Catalog-first (TOBS-159): DDL is sent only for what is missing or different, so
    /// an ensure on an up-to-date database sends none. <paramref name="soleWriter"/> is true only for the evaluator
    /// holding the writer lock, before it writes: nothing else can then be inserting, so a rollup view the server will
    /// not alter in place may be dropped and recreated (TOBS-171, <see cref="ClickHouseRollupSchema.EnsureAsync"/>).</summary>
    public static async Task EnsureAsync(
        string connectionString, int retentionDays = 30,
        int rollupRetentionDays = ClickHouseRollupSchema.DefaultRetentionDays, ClockSkewTolerance? clockSkew = null,
        bool soleWriter = false, CancellationToken ct = default) =>
        await ApplyAsync(connectionString, retentionDays, rollupRetentionDays, clockSkew, soleWriter, ct);

    /// <summary><see cref="EnsureAsync"/>, returning the DDL and mutations it sent. <paramref name="alterInPlace"/>
    /// false stands in for a server that refuses to alter a view's query (tests).</summary>
    internal static async Task<IReadOnlyList<string>> ApplyAsync(
        string connectionString, int retentionDays = 30,
        int rollupRetentionDays = ClickHouseRollupSchema.DefaultRetentionDays, ClockSkewTolerance? clockSkew = null,
        bool soleWriter = false, CancellationToken ct = default, bool alterInPlace = true)
    {
        var days = retentionDays > 0 ? retentionDays : 30;
        var sent = new List<string>();
        await using (var conn = new ClickHouseConnection(connectionString))
        {
            await conn.OpenAsync(ct);
            sent.AddRange(await SchemaStep.ApplyAsync(conn, TableSteps(days), ct));
            foreach (var table in new[] { SpansTable, LogsTable })
                if (await BackfillIdsAsync(conn, table, ct) is { } update)
                    sent.Add(update);
            sent.AddRange(await SchemaStep.ApplyAsync(conn, IndexSteps(), ct));
        }
        sent.AddRange(await ClickHouseRollupSchema.ApplyAsync(connectionString, rollupRetentionDays, clockSkew, soleWriter, ct, alterInPlace));
        return sent;
    }

    /// <summary>Give every row of <paramref name="table"/> still holding the empty id the one derived from its own
    /// fields (<see cref="DerivedIdSql"/>, TOBS-159). Rows stored before the id column existed read the empty id, so
    /// ties among them paged by time alone and a link to one could not name it. Issued as one mutation, which runs in
    /// the background, is durable once accepted and rewrites only the parts holding such rows; it is skipped when
    /// there is none, which the id index answers without reading the column, or when an earlier ensure's is still
    /// running. Idempotent: a row it has given an id no longer matches.</summary>
    private static async Task<string?> BackfillIdsAsync(ClickHouseConnection conn, string table, CancellationToken ct)
    {
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT count() FROM (SELECT 1 FROM {table} WHERE id = {EmptyId} LIMIT 1)";
            if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) == 0)
                return null;
        }
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $@"
SELECT count() FROM system.mutations
WHERE database = currentDatabase() AND table = '{table}' AND NOT is_done AND position(command, 'UPDATE id =') > 0";
            if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) > 0)
                return null;
        }
        var update = $"ALTER TABLE {table} UPDATE id = {DerivedIdSql(table)} WHERE id = {EmptyId}";
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = update;
            await cmd.ExecuteNonQueryAsync(ct);
        }
        return update;
    }
}
