using System.Data;
using Marten;
using Npgsql;
using NpgsqlTypes;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The Postgres floor's rollup backfill (TOBS-74): folds stored spans and logs into the rollup's backfill twins
/// (<see cref="RollupSchema.Backfill"/>), so windows from before the live rollup was maintained are not blank. It
/// gives the same guarantees as the ClickHouse backfill (TOBS-66):
/// <list type="bullet">
/// <item><b>Only what the live rollup lacks.</b> Each day's fold is reconciled against the live rollup rows for the
/// same keys (<see cref="RollupResidual"/>), and only the remainder is written, so an event admission already
/// counted is never counted again. This needs no per-row marker, so it is exact for telemetry admitted before
/// this backfill existed as well: the whole run reads one REPEATABLE READ snapshot, in which every stored event
/// and its live rollup contribution are either both visible or both not (admission writes them in one
/// transaction).</item>
/// <item><b>Idempotent.</b> The live tables are only read; the twins are emptied and rebuilt on every run, inside
/// the same transaction, so a re-run produces the same tables rather than adding to them, a failed or cancelled
/// run leaves the previous result in place, and readers see the old twins until the new ones commit. Two runs at
/// once are refused rather than interleaved.</item>
/// <item><b>Bounded by rollup retention.</b> Events older than the retention window (in whole rollup buckets) are
/// skipped; the twins are pruned with the live rollup.</item>
/// <item><b>Bounded memory.</b> Rows stream one event-time day at a time and each day's fold is reconciled and
/// written before the next. Buckets never straddle a day.</item>
/// </list>
/// </summary>
public static class PostgresRollupBackfill
{
    /// <summary>The default rollup retention in days, matching the evaluator's <c>OBSERVER_ROLLUP_RETENTION_DAYS</c>.</summary>
    public const int DefaultRetentionDays = 90;

    private const string Schema = ObserverStoreConfiguration.SchemaName;
    private const long DayNanos = 86_400_000_000_000L;
    private const long BucketNanos = 60_000_000_000L;

    // Marten's document tables for the two telemetry documents, and the event-time field each is bucketed on.
    private const string SpanDocTable = Schema + ".mt_doc_ingestedspan";
    private const string LogDocTable = Schema + ".mt_doc_ingestedlog";
    private const string SpanTime = "StartUnixNano";
    private const string LogTime = "TimeUnixNano";

    /// <summary>The transaction-scoped advisory lock that keeps two backfills from rebuilding the twins at once.</summary>
    internal const long LockKey = 0x746F_6273_5F72_6266; // "tobs_rbf"

    /// <summary>Run the backfill. <paramref name="newFold"/> makes a fresh fold per day; <paramref name="nowUnixNano"/>
    /// pins "now" for the retention bound (defaults to the wall clock). Throws <see cref="InvalidOperationException"/>
    /// if another backfill is running against the same database.</summary>
    public static async Task<RollupBackfillResult> RunAsync(
        IDocumentStore store, string connectionString, Func<RollupFold> newFold,
        int retentionDays = DefaultRetentionDays, long? nowUnixNano = null, CancellationToken ct = default)
    {
        var cutoff = Cutoff(retentionDays, nowUnixNano ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);

        // Schema first, outside the snapshot: the rollup tables and twins, and Marten's telemetry tables (absent on
        // an install that has never admitted a span or a log).
        await RollupSchema.EnsureAsync(connectionString, ct);
        await store.Storage.Database.EnsureStorageExistsAsync(typeof(IngestedSpan), ct);
        await store.Storage.Database.EnsureStorageExistsAsync(typeof(IngestedLog), ct);
        var serializer = store.Options.Serializer();

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);

        await using (var lockCmd = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock(@key)", conn, tx))
        {
            lockCmd.Parameters.AddWithValue("key", LockKey);
            if (await lockCmd.ExecuteScalarAsync(ct) is not true)
                throw new InvalidOperationException("Another rollup-backfill is already running against this database.");
        }

        foreach (var table in RollupSchema.RollupTables)
            await ExecAsync(conn, tx, $"DELETE FROM {Schema}.{RollupSchema.Backfill(table)}", ct);

        long spans = 0, logs = 0, rows = 0;
        foreach (var day in await PendingDaysAsync(conn, tx, cutoff, ct))
        {
            var (from, to) = DayRange(day, cutoff);
            var fold = newFold();
            spans += await StreamAsync(conn, tx, SpanDocTable, SpanTime, from, to,
                r => fold.AddSpan(serializer.FromJson<IngestedSpan>(r, 0)), ct);
            logs += await StreamAsync(conn, tx, LogDocTable, LogTime, from, to,
                r => fold.AddLog(serializer.FromJson<IngestedLog>(r, 0)), ct);
            var folded = fold.Build();
            var residual = RollupResidual.Subtract(folded, await LiveAsync(conn, tx, folded, ct));
            rows += await WriteAsync(conn, tx, residual, ct);
        }

        await tx.CommitAsync(ct);
        return new RollupBackfillResult(spans, logs, rows, cutoff);
    }

    /// <summary>The event-time lower bound: <paramref name="retentionDays"/> before now, floored to a whole rollup
    /// bucket. A non-positive retention falls back to the default.</summary>
    internal static long Cutoff(int retentionDays, long nowUnixNano)
    {
        var days = retentionDays > 0 ? retentionDays : DefaultRetentionDays;
        return Floor(nowUnixNano - days * DayNanos, BucketNanos);
    }

    internal static long Floor(long value, long step) => value - (((value % step) + step) % step);

    /// <summary>The event-time range of Unix day <paramref name="day"/>, clipped below at the cutoff.</summary>
    internal static (long From, long To) DayRange(long day, long cutoff) => (Math.Max(day * DayNanos, cutoff), (day + 1) * DayNanos);

    // The JSON event-time field as bigint, written exactly as Marten's computed index on it so the index serves it.
    private static string Time(string field) => $"CAST(data ->> '{field}' as bigint)";

    // The event-time days (Unix day numbers) holding at least one span or log inside retention.
    private static async Task<List<long>> PendingDaysAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long cutoff, CancellationToken ct)
    {
        var sql = $@"
SELECT d FROM (
    SELECT DISTINCT {Time(SpanTime)} / {DayNanos} AS d FROM {SpanDocTable} WHERE {Time(SpanTime)} >= @cutoff
    UNION
    SELECT DISTINCT {Time(LogTime)} / {DayNanos} AS d FROM {LogDocTable} WHERE {Time(LogTime)} >= @cutoff
) days ORDER BY d";
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        cmd.Parameters.AddWithValue("cutoff", cutoff);
        var days = new List<long>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            days.Add(reader.GetInt64(0));
        return days;
    }

    private static async Task<long> StreamAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string table, string field, long from, long to,
        Action<NpgsqlDataReader> add, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            $"SELECT data FROM {table} WHERE {Time(field)} >= @from AND {Time(field)} < @to", conn, tx);
        cmd.Parameters.AddWithValue("from", from);
        cmd.Parameters.AddWithValue("to", to);
        long n = 0;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            add(reader);
            n++;
        }
        return n;
    }

    // The live rollup rows for exactly the keys the fold produced (by primary key, so each is an index lookup).
    private static async Task<RollupDelta> LiveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RollupDelta fold, CancellationToken ct)
    {
        var signals = new List<SignalRollupRow>();
        if (fold.Signals.Count > 0)
        {
            await using var cmd = new NpgsqlCommand($@"
SELECT l.project_id, l.service_id, l.signal, l.bucket_start, l.event_count, l.error_count, l.bytes, l.lat_hist, l.fresh_hist
FROM {Schema}.{RollupSchema.SignalTable} l
JOIN unnest(@p, @s, @k, @b) AS k(p, s, x, b)
  ON l.project_id = k.p AND l.service_id = k.s AND l.signal = k.x AND l.bucket_start = k.b", conn, tx);
            BindKeys(cmd, fold.Signals.Select(r => (r.ProjectId, r.ServiceId, r.Signal, r.BucketStart)).ToList());
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                signals.Add(new SignalRollupRow(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    r.GetInt64(5), r.GetInt64(6), r.GetFieldValue<long[]>(7), r.GetFieldValue<long[]>(8)));
        }

        var ops = new List<OperationRollupRow>();
        if (fold.Operations.Count > 0)
        {
            await using var cmd = new NpgsqlCommand($@"
SELECT l.project_id, l.service_id, l.operation, l.bucket_start, l.count, l.error_count, l.lat_hist
FROM {Schema}.{RollupSchema.OperationTable} l
JOIN unnest(@p, @s, @k, @b) AS k(p, s, x, b)
  ON l.project_id = k.p AND l.service_id = k.s AND l.operation = k.x AND l.bucket_start = k.b", conn, tx);
            BindKeys(cmd, fold.Operations.Select(r => (r.ProjectId, r.ServiceId, r.Operation, r.BucketStart)).ToList());
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                ops.Add(new OperationRollupRow(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    r.GetInt64(5), r.GetFieldValue<long[]>(6)));
        }

        var issues = new List<IssueRollupRow>();
        if (fold.Issues.Count > 0)
        {
            await using var cmd = new NpgsqlCommand($@"
SELECT l.project_id, l.service_id, l.fingerprint, l.bucket_start, l.count
FROM {Schema}.{RollupSchema.IssueTable} l
JOIN unnest(@p, @s, @k, @b) AS k(p, s, x, b)
  ON l.project_id = k.p AND l.service_id = k.s AND l.fingerprint = k.x AND l.bucket_start = k.b", conn, tx);
            BindKeys(cmd, fold.Issues.Select(r => (r.ProjectId, r.ServiceId, r.Fingerprint, r.BucketStart)).ToList());
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                issues.Add(new IssueRollupRow(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4)));
        }

        return new RollupDelta(signals, ops, issues, []);
    }

    private static void BindKeys(NpgsqlCommand cmd, List<(Guid P, Guid S, string X, long B)> keys)
    {
        cmd.Parameters.Add(new NpgsqlParameter("p", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = keys.Select(k => k.P).ToArray() });
        cmd.Parameters.Add(new NpgsqlParameter("s", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = keys.Select(k => k.S).ToArray() });
        cmd.Parameters.Add(new NpgsqlParameter("k", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = keys.Select(k => k.X).ToArray() });
        cmd.Parameters.Add(new NpgsqlParameter("b", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = keys.Select(k => k.B).ToArray() });
    }

    private static async Task<long> WriteAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RollupDelta delta, CancellationToken ct)
    {
        const NpgsqlDbType Hist = NpgsqlDbType.Array | NpgsqlDbType.Bigint;

        await CopyAsync(conn, RollupSchema.SignalTable,
            "project_id, service_id, signal, bucket_start, event_count, error_count, bytes, lat_hist, fresh_hist, lat_max",
            delta.Signals, async (w, r) =>
            {
                await w.WriteAsync(r.ProjectId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(r.ServiceId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(r.Signal, NpgsqlDbType.Text, ct);
                await w.WriteAsync(r.BucketStart, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(r.EventCount, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(r.ErrorCount, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(r.Bytes, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(r.LatHist, Hist, ct);
                await w.WriteAsync(r.FreshHist, Hist, ct);
                await w.WriteAsync(r.LatMaxNano, NpgsqlDbType.Bigint, ct);
            }, ct);
        await CopyAsync(conn, RollupSchema.OperationTable,
            "project_id, service_id, operation, bucket_start, count, error_count, lat_hist, lat_max",
            delta.Operations, async (w, o) =>
            {
                await w.WriteAsync(o.ProjectId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(o.ServiceId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(o.Operation, NpgsqlDbType.Text, ct);
                await w.WriteAsync(o.BucketStart, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(o.Count, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(o.ErrorCount, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(o.LatHist, Hist, ct);
                await w.WriteAsync(o.LatMaxNano, NpgsqlDbType.Bigint, ct);
            }, ct);
        await CopyAsync(conn, RollupSchema.IssueTable,
            "project_id, service_id, fingerprint, bucket_start, count",
            delta.Issues, async (w, i) =>
            {
                await w.WriteAsync(i.ProjectId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(i.ServiceId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(i.Fingerprint, NpgsqlDbType.Text, ct);
                await w.WriteAsync(i.BucketStart, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(i.Count, NpgsqlDbType.Bigint, ct);
            }, ct);

        // A (fingerprint, session) pair seen on several days arrives once per day: keep the latest, as the live
        // session set does. Within one day's fold every pair is unique, so a single upsert statement is safe.
        if (delta.Sessions.Count > 0)
        {
            var table = $"{Schema}.{RollupSchema.Backfill(RollupSchema.SessionTable)}";
            await using var cmd = new NpgsqlCommand($@"
INSERT INTO {table} AS t (project_id, service_id, fingerprint, session_id, last_seen_nano)
SELECT * FROM unnest(@p, @s, @f, @sid, @seen)
ON CONFLICT (project_id, service_id, fingerprint, session_id) DO UPDATE SET
    last_seen_nano = GREATEST(t.last_seen_nano, excluded.last_seen_nano)", conn, tx);
            cmd.Parameters.Add(new NpgsqlParameter("p", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = delta.Sessions.Select(x => x.ProjectId).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("s", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = delta.Sessions.Select(x => x.ServiceId).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("f", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = delta.Sessions.Select(x => x.Fingerprint).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("sid", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = delta.Sessions.Select(x => x.SessionId).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("seen", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = delta.Sessions.Select(x => x.LastSeenNano).ToArray() });
            await cmd.ExecuteNonQueryAsync(ct);
        }

        return delta.Signals.Count + delta.Operations.Count + delta.Issues.Count + delta.Sessions.Count;
    }

    // Binary COPY into a rollup table's backfill twin. Each day's keys are unique and the twins were emptied at the
    // start of the run, so a plain COPY never collides.
    private static async Task CopyAsync<T>(
        NpgsqlConnection conn, string rollupTable, string columns, IReadOnlyList<T> rows,
        Func<NpgsqlBinaryImporter, T, Task> writeRow, CancellationToken ct)
    {
        if (rows.Count == 0)
            return;
        await using var importer = await conn.BeginBinaryImportAsync(
            $"COPY {Schema}.{RollupSchema.Backfill(rollupTable)} ({columns}) FROM STDIN (FORMAT BINARY)", ct);
        foreach (var row in rows)
        {
            await importer.StartRowAsync(ct);
            await writeRow(importer, row);
        }
        await importer.CompleteAsync(ct);
    }

    private static async Task ExecAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
