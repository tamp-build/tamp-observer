using ClickHouse.Client.ADO;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.ClickHouse;

/// <summary>
/// DDL for the materialized time-bucketed rollup on the ClickHouse tier (TOBS-25 stage 5). The tables hold the
/// same four rollups as the Postgres floor (<c>RollupSchema</c>), keyed the same way, and are fed the same
/// <c>RollupDelta</c> rows the evaluator's <c>RollupAccumulator</c> builds on admit, so a rollup read agrees with
/// the Postgres floor on the same input by construction. What differs is how the increment is applied: Postgres
/// upserts with <c>ON CONFLICT DO UPDATE</c>; ClickHouse appends and lets the merge engine fold rows sharing a key.
/// <list type="bullet">
/// <item>Signal and operation rollups carry 32-slot latency (and freshness) histograms, which no Summing engine
/// adds element-wise. They are <c>AggregatingMergeTree</c> tables holding <c>sumForEach</c> states, fed by a
/// materialized view from a <c>Null</c>-engine input table: the sink bulk-inserts plain rows into the input,
/// the view turns them into states, and nothing is stored twice.</item>
/// <item>The issue rollup is a plain counter: <c>SummingMergeTree</c>, inserted directly.</item>
/// <item>The issue-session set keeps the latest time a (fingerprint, session) was seen: a
/// <c>ReplacingMergeTree</c> versioned by <c>last_seen_nano</c>, which is the Postgres <c>GREATEST</c> upsert.</item>
/// </list>
/// Merges are eventual, so every read re-aggregates (<c>sum</c>, <c>sumForEachMerge</c>, <c>max</c>); it never
/// relies on a merge having happened. Retention is native TTL on the bucket (or last-seen) time, which is the chart
/// time (TOBS-156), plus the past clock-skew tolerance so it is measured from when the events were received.
/// <para>The signal and operation rollups also keep <c>lat_max</c>, the longest duration in <c>lat_hist</c>
/// (TOBS-143), a <c>max</c> that merges as the histogram does and bounds the percentile read from it. Installs that
/// predate it gain the column in place and have their materialized views rewritten to fill it
/// (<see cref="EnsureAsync"/>); their earlier rows read 0, "not recorded". The rewrite is an in-place
/// <c>MODIFY QUERY</c>, which swaps the view atomically, so an insert running beside it is never lost (TOBS-171).</para>
/// <para>Each rollup has a <c>_backfill</c> twin (TOBS-66) holding what <see cref="ClickHouseRollupBackfill"/>
/// folded from telemetry stored before the live rollup existed. The twins are plain MergeTree tables with plain
/// arrays, rebuilt from scratch on every backfill run (which is what makes the backfill idempotent), and every
/// rollup read adds the twin's rows to the live table's.</para>
/// <para>Every rollup table is keyed by the event's Environment and Version too (TOBS-161, <c>environment_id</c> and
/// <c>version_id</c>, the all-zero UUID for unknown), at the end of its sorting key, so the merge engines never fold rows
/// of different Environments or Versions together and the rollup reads honour the filter bar's scope. An install from
/// before them gains both columns and the widened sorting key in one metadata-only ALTER per table (a sorting key may
/// only grow by columns added in the same statement), and its existing rows read as unknown. The views are then
/// rewritten to carry them, as for <c>lat_max</c>: in place, or by the sole writer only.</para>
/// </summary>
public static class ClickHouseRollupSchema
{
    public const string SignalTable = "observer_rollup_signal";
    public const string SignalInput = "observer_rollup_signal_in";
    public const string OperationTable = "observer_rollup_operation";
    public const string OperationInput = "observer_rollup_operation_in";
    public const string IssueTable = "observer_rollup_issue";
    public const string SessionTable = "observer_rollup_issue_session";

    /// <summary>The backfill twin of a rollup table (TOBS-66).</summary>
    public static string Backfill(string table) => table + "_backfill";

    /// <summary>The four rollup tables the reads aggregate (and the backfill mirrors).</summary>
    public static readonly string[] RollupTables = [SignalTable, OperationTable, IssueTable, SessionTable];

    /// <summary>The default rollup retention in days, matching the evaluator's <c>OBSERVER_ROLLUP_RETENTION_DAYS</c>
    /// default: aggregates outlive the raw events (30 days) so long-range series stay drawable.</summary>
    public const int DefaultRetentionDays = 90;

    // Rows are bucketed by chart time (TOBS-156), never more than the past clock-skew tolerance before the events in
    // them were received, so the TTL allows that on top of the window: every row lives at least the rollup retention
    // after its events were received, as the raw tables' received_at TTL measures it, and as the Postgres floor's
    // prune does (RetentionPolicy.RollupCutoffNano).
    private static string Ttl(string nanoColumn, int days, long skewSeconds) =>
        $"toDateTime(intDiv({nanoColumn}, 1000000000)) + INTERVAL {days} DAY + INTERVAL {skewSeconds} SECOND";

    private const string SignalView = SignalTable + "_mv";
    private const string OperationView = OperationTable + "_mv";

    // What the views select from their input tables into the aggregating tables. lat_max (TOBS-143) merges by max; the
    // Environment and Version (TOBS-161) are keyed.
    private const string SignalViewQuery = $@"
SELECT project_id, service_id, signal, bucket_start, environment_id, version_id,
       sum(event_count) AS event_count, sum(error_count) AS error_count, sum(bytes) AS bytes,
       sumForEachState(lat_hist) AS lat_hist, sumForEachState(fresh_hist) AS fresh_hist, max(lat_max) AS lat_max
FROM {SignalInput}
GROUP BY project_id, service_id, signal, bucket_start, environment_id, version_id";

    private const string OperationViewQuery = $@"
SELECT project_id, service_id, operation, bucket_start, environment_id, version_id,
       sum(count) AS count, sum(error_count) AS error_count, sumForEachState(lat_hist) AS lat_hist, max(lat_max) AS lat_max
FROM {OperationInput}
GROUP BY project_id, service_id, operation, bucket_start, environment_id, version_id";

    // The Environment and Version columns (TOBS-161). A UUID column defaults to the all-zero UUID: unknown.
    private const string DimensionColumns = @"
    environment_id UUID,
    version_id UUID,";

    /// <summary>Each rollup table's sorting key: the key it had before TOBS-161, then the Environment and Version.</summary>
    internal static string SortingKey(string table)
    {
        var name = table.EndsWith("_backfill", StringComparison.Ordinal) ? table[..^"_backfill".Length] : table;
        var coarse = name switch
        {
            SignalTable => "project_id, signal, service_id, bucket_start",
            OperationTable => "project_id, service_id, operation, bucket_start",
            IssueTable => "project_id, fingerprint, service_id, bucket_start",
            SessionTable => "project_id, fingerprint, service_id, session_id",
            _ => throw new ArgumentException($"{table} is not a rollup table", nameof(table)),
        };
        return $"({coarse}, environment_id, version_id)";
    }

    // TOBS-161: the dimensions added in place to a table from before them, with its sorting key widened in the same
    // metadata-only ALTER (the only way a sorting key may grow). Null-engine inputs have no sorting key.
    private static SchemaStep AddDimensions(string table, bool sorted = true) =>
        SchemaStep.AddColumn(table, "environment_id",
            $"ALTER TABLE {table} ADD COLUMN environment_id UUID, ADD COLUMN version_id UUID"
            + (sorted ? $", MODIFY ORDER BY {SortingKey(table)}" : ""));

    // TOBS-143: the latency maximum, added in place to an aggregating table and its input on an install that predates
    // it. The view is rewritten after the steps run (ApplyAsync), once both columns exist.
    private static IEnumerable<SchemaStep> AddLatMax(string table, string input) =>
    [
        SchemaStep.AddColumn(table, "lat_max", $"ALTER TABLE {table} ADD COLUMN IF NOT EXISTS lat_max SimpleAggregateFunction(max, Int64) DEFAULT 0"),
        SchemaStep.AddColumn(input, "lat_max", $"ALTER TABLE {input} ADD COLUMN IF NOT EXISTS lat_max Int64 DEFAULT 0"),
    ];

    // Catalog-first (TOBS-159): each step is sent only when its table, column, setting or TTL is missing or different.
    private static IEnumerable<SchemaStep> Steps(int days, ClockSkewTolerance skew)
    {
        string Ttl(string nanoColumn, int d) => ClickHouseRollupSchema.Ttl(nanoColumn, d, (long)skew.Past.TotalSeconds);

        // Signal rollup: (project, signal, service, bucket) -> counts, bytes, latency + freshness histograms.
        yield return SchemaStep.Create(SignalTable, $@"
CREATE TABLE IF NOT EXISTS {SignalTable} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    signal LowCardinality(String),
    bucket_start Int64,
    event_count SimpleAggregateFunction(sum, Int64),
    error_count SimpleAggregateFunction(sum, Int64),
    bytes SimpleAggregateFunction(sum, Int64),
    lat_hist AggregateFunction(sumForEach, Array(Int64)),
    fresh_hist AggregateFunction(sumForEach, Array(Int64)),
    lat_max SimpleAggregateFunction(max, Int64) DEFAULT 0
) ENGINE = AggregatingMergeTree ORDER BY {SortingKey(SignalTable)}
  TTL {Ttl("bucket_start", days)}
  SETTINGS {ClickHouseSchema.DedupSetting} = {ClickHouseSchema.DedupWindow}");
        yield return SchemaStep.Create(SignalInput, $@"
CREATE TABLE IF NOT EXISTS {SignalInput} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    signal String,
    bucket_start Int64,
    event_count Int64,
    error_count Int64,
    bytes Int64,
    lat_hist Array(Int64),
    fresh_hist Array(Int64),
    lat_max Int64 DEFAULT 0
) ENGINE = Null");
        foreach (var ddl in AddLatMax(SignalTable, SignalInput))
            yield return ddl;
        yield return AddDimensions(SignalTable);
        yield return AddDimensions(SignalInput, sorted: false);
        yield return SchemaStep.Create(SignalView, $"CREATE MATERIALIZED VIEW IF NOT EXISTS {SignalView} TO {SignalTable} AS {SignalViewQuery}");

        // Operation rollup: (project, service, operation, bucket) -> calls, errors, latency histogram.
        yield return SchemaStep.Create(OperationTable, $@"
CREATE TABLE IF NOT EXISTS {OperationTable} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    operation String,
    bucket_start Int64,
    count SimpleAggregateFunction(sum, Int64),
    error_count SimpleAggregateFunction(sum, Int64),
    lat_hist AggregateFunction(sumForEach, Array(Int64)),
    lat_max SimpleAggregateFunction(max, Int64) DEFAULT 0
) ENGINE = AggregatingMergeTree ORDER BY {SortingKey(OperationTable)}
  TTL {Ttl("bucket_start", days)}
  SETTINGS {ClickHouseSchema.DedupSetting} = {ClickHouseSchema.DedupWindow}");
        yield return SchemaStep.Create(OperationInput, $@"
CREATE TABLE IF NOT EXISTS {OperationInput} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    operation String,
    bucket_start Int64,
    count Int64,
    error_count Int64,
    lat_hist Array(Int64),
    lat_max Int64 DEFAULT 0
) ENGINE = Null");
        foreach (var ddl in AddLatMax(OperationTable, OperationInput))
            yield return ddl;
        yield return AddDimensions(OperationTable);
        yield return AddDimensions(OperationInput, sorted: false);
        yield return SchemaStep.Create(OperationView, $"CREATE MATERIALIZED VIEW IF NOT EXISTS {OperationView} TO {OperationTable} AS {OperationViewQuery}");

        // Issue occurrence rollup: (project, fingerprint, service, bucket) -> count.
        yield return SchemaStep.Create(IssueTable, $@"
CREATE TABLE IF NOT EXISTS {IssueTable} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    fingerprint String,
    bucket_start Int64,
    count Int64
) ENGINE = SummingMergeTree(count) ORDER BY {SortingKey(IssueTable)}
  TTL {Ttl("bucket_start", days)}
  SETTINGS {ClickHouseSchema.DedupSetting} = {ClickHouseSchema.DedupWindow}");
        yield return AddDimensions(IssueTable);

        // Issue-session dedup set: (project, fingerprint, service, session) -> latest time seen.
        yield return SchemaStep.Create(SessionTable, $@"
CREATE TABLE IF NOT EXISTS {SessionTable} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    fingerprint String,
    session_id String,
    last_seen_nano Int64
) ENGINE = ReplacingMergeTree(last_seen_nano) ORDER BY {SortingKey(SessionTable)}
  TTL {Ttl("last_seen_nano", days)}
  SETTINGS {ClickHouseSchema.DedupSetting} = {ClickHouseSchema.DedupWindow}");
        yield return AddDimensions(SessionTable);

        // Backfill twins (TOBS-66): same keys, plain values, written once per backfill run.
        yield return SchemaStep.Create(Backfill(SignalTable), $@"
CREATE TABLE IF NOT EXISTS {Backfill(SignalTable)} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    signal LowCardinality(String),
    bucket_start Int64,
    event_count Int64,
    error_count Int64,
    bytes Int64,
    lat_hist Array(Int64),
    fresh_hist Array(Int64),
    lat_max Int64 DEFAULT 0
) ENGINE = MergeTree ORDER BY {SortingKey(Backfill(SignalTable))}
  TTL {Ttl("bucket_start", days)}");
        yield return SchemaStep.AddColumn(Backfill(SignalTable), "lat_max", $"ALTER TABLE {Backfill(SignalTable)} ADD COLUMN IF NOT EXISTS lat_max Int64 DEFAULT 0");
        yield return AddDimensions(Backfill(SignalTable));
        yield return SchemaStep.Create(Backfill(OperationTable), $@"
CREATE TABLE IF NOT EXISTS {Backfill(OperationTable)} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    operation String,
    bucket_start Int64,
    count Int64,
    error_count Int64,
    lat_hist Array(Int64),
    lat_max Int64 DEFAULT 0
) ENGINE = MergeTree ORDER BY {SortingKey(Backfill(OperationTable))}
  TTL {Ttl("bucket_start", days)}");
        yield return SchemaStep.AddColumn(Backfill(OperationTable), "lat_max", $"ALTER TABLE {Backfill(OperationTable)} ADD COLUMN IF NOT EXISTS lat_max Int64 DEFAULT 0");
        yield return AddDimensions(Backfill(OperationTable));
        yield return SchemaStep.Create(Backfill(IssueTable), $@"
CREATE TABLE IF NOT EXISTS {Backfill(IssueTable)} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    fingerprint String,
    bucket_start Int64,
    count Int64
) ENGINE = MergeTree ORDER BY {SortingKey(Backfill(IssueTable))}
  TTL {Ttl("bucket_start", days)}");
        yield return AddDimensions(Backfill(IssueTable));
        yield return SchemaStep.Create(Backfill(SessionTable), $@"
CREATE TABLE IF NOT EXISTS {Backfill(SessionTable)} (
    project_id UUID,
    service_id UUID,{DimensionColumns}
    fingerprint String,
    session_id String,
    last_seen_nano Int64
) ENGINE = MergeTree ORDER BY {SortingKey(Backfill(SessionTable))}
  TTL {Ttl("last_seen_nano", days)}");
        yield return AddDimensions(Backfill(SessionTable));

        // TOBS-85: deduplication window on every table the sink inserts into (directly or through a view), so a
        // retried batch's insert tokens are honored.
        foreach (var t in new[] { SignalTable, OperationTable, IssueTable, SessionTable })
            yield return ClickHouseSchema.EnableDedup(t);

        // A changed retention window reaches tables created under the previous one.
        foreach (var t in new[] { SignalTable, OperationTable, IssueTable, Backfill(SignalTable), Backfill(OperationTable), Backfill(IssueTable) })
            yield return SchemaStep.Ttl(t, Ttl("bucket_start", days));
        foreach (var t in new[] { SessionTable, Backfill(SessionTable) })
            yield return SchemaStep.Ttl(t, Ttl("last_seen_nano", days));
    }

    /// <summary>Create the rollup tables and views if they do not exist (idempotent) and apply the rollup
    /// retention TTL. A non-positive <paramref name="retentionDays"/> selects <see cref="DefaultRetentionDays"/>.
    /// <paramref name="clockSkew"/> is the tolerance the rollup is bucketed with (null: the default); its past bound
    /// is added to the TTL. Catalog-first (TOBS-159): DDL is sent only for what is missing or different.
    /// <paramref name="soleWriter"/> says nothing else can be inserting into the rollup (the caller holds the evaluator
    /// writer lock and has not started writing), which is what lets a view the server will not alter in place be
    /// dropped and recreated (TOBS-171); see <see cref="UpgradeViewAsync"/>.</summary>
    public static async Task EnsureAsync(string connectionString, int retentionDays = DefaultRetentionDays,
        ClockSkewTolerance? clockSkew = null, bool soleWriter = false, CancellationToken ct = default) =>
        await ApplyAsync(connectionString, retentionDays, clockSkew, soleWriter, ct);

    /// <summary><see cref="EnsureAsync"/>, returning the DDL it sent. <paramref name="alterInPlace"/> false stands in
    /// for a server that refuses <c>MODIFY QUERY</c> (tests: the pinned server accepts it).</summary>
    internal static async Task<IReadOnlyList<string>> ApplyAsync(
        string connectionString, int retentionDays, ClockSkewTolerance? clockSkew, bool soleWriter, CancellationToken ct,
        bool alterInPlace = true)
    {
        var days = retentionDays > 0 ? retentionDays : DefaultRetentionDays;
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        var sent = new List<string>(await SchemaStep.ApplyAsync(conn, Steps(days, clockSkew ?? ClockSkewTolerance.Default), ct));

        foreach (var (view, table, query) in new[] { (SignalView, SignalTable, SignalViewQuery), (OperationView, OperationTable, OperationViewQuery) })
            sent.AddRange(await UpgradeViewAsync(conn, view, table, query, soleWriter, alterInPlace, ct));
        return sent;
    }

    // A view whose stored query is not the one above (one created before lat_max existed, TOBS-143, never fills it) is
    // rewritten in place, which swaps it atomically: an insert into the input table runs through the old query or the
    // new one, never through no view, so nothing is lost however the ensure overlaps with the evaluator's writes. The
    // two are compared as the server formats them, with the database the server qualifies table names by taken out, so
    // an up-to-date view is left alone (TOBS-159). ClickHouse 24.8, the version the project pins, alters it in place.
    // A server that refuses (one where altering a view's query is still an experimental setting left off) leaves only
    // dropping and recreating the view, and an insert into the Null input table between the two would be lost for good:
    // its raw rows are already marked rolled up, so the backfill never refolds them (TOBS-171). So that is done only
    // by a sole writer, the evaluator holding the writer lock before it drains; anyone else (a backfill one-shot) leaves
    // the old view in place, still counting everything but lat_max, for that evaluator to replace.
    private static async Task<IReadOnlyList<string>> UpgradeViewAsync(
        ClickHouseConnection conn, string view, string table, string query, bool soleWriter, bool alterInPlace, CancellationToken ct)
    {
        var catalog = await ClickHouseSchemaCatalog.ReadAsync(conn, ct);
        var stored = catalog.AsSelect(view).Replace(catalog.Database + ".", "", StringComparison.Ordinal);
        if (stored.Length > 0
            && await ClickHouseSchemaCatalog.FormatAsync(conn, stored, ct) == await ClickHouseSchemaCatalog.FormatAsync(conn, query, ct))
            return [];
        var modify = $"ALTER TABLE {view} MODIFY QUERY {query}";
        if (alterInPlace && await TryExecAsync(conn, modify, ct))
            return [modify];
        if (!soleWriter)
            return [];
        var drop = $"DROP VIEW IF EXISTS {view}";
        var create = $"CREATE MATERIALIZED VIEW IF NOT EXISTS {view} TO {table} AS {query}";
        await ExecAsync(conn, drop, ct);
        await ExecAsync(conn, create, ct);
        return [drop, create];
    }

    // False when the server refuses the statement.
    private static async Task<bool> TryExecAsync(ClickHouseConnection conn, string sql, CancellationToken ct)
    {
        try
        {
            await ExecAsync(conn, sql, ct);
            return true;
        }
        catch (global::ClickHouse.Client.ClickHouseServerException)
        {
            return false;
        }
    }

    private static async Task ExecAsync(ClickHouseConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
