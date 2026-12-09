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
/// transaction). Live rows an evaluator from before TOBS-156 wrote hold a skewed agent's events at their own time,
/// not where they chart today; the reconcile counts those where they chart (<see cref="OwnTimeLiveRows"/>, TOBS-170),
/// so they are not written again.</item>
/// <item><b>Idempotent.</b> The live tables are only read; the twins are emptied and rebuilt on every run, inside
/// the same transaction, so a re-run produces the same tables rather than adding to them, a failed or cancelled
/// run leaves the previous result in place, and readers see the old twins until the new ones commit. Two runs at
/// once are refused rather than interleaved.</item>
/// <item><b>Bounded by rollup retention.</b> Events charted before the retention window (in whole rollup buckets,
/// with the past clock-skew tolerance on top, as the rollup prune allows) are skipped; the twins are pruned with the
/// live rollup.</item>
/// <item><b>Bounded memory.</b> Rows stream one chart-time day at a time and each day's fold is reconciled and
/// written before the next. Buckets never straddle a day.</item>
/// </list>
/// <para>Days are chart-time days (TOBS-156, <see cref="ClockSkewTolerance"/>), the time the fold buckets each event
/// at, so a skewed agent's event is folded with the day its bucket is in and never reconciled or written twice. A
/// chart time is the event's own time or its received time, so each day reads the rows whose event time or received
/// time falls in it, both through their indexes, and keeps exactly those whose chart time does. The tolerance must be
/// the one the fold was built with.</para>
/// <para>The rollup is keyed by Environment and Version as well (TOBS-161), and live rows written before it was hold
/// their events under the unknown ones. So a day is reconciled with the dimensions summed out, and what is left is
/// handed back to the fold's own keys (<see cref="RollupKeySplit"/>): history the live rollup counted before the upgrade
/// is never written again, and the twin restates the rest under each event's own Environment and Version.</para>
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
    /// pins "now" for the retention bound (defaults to the wall clock); <paramref name="clockSkew"/> is the tolerance
    /// the fold charts with (null: the default). Throws <see cref="InvalidOperationException"/> if another backfill is
    /// running against the same database.</summary>
    public static async Task<RollupBackfillResult> RunAsync(
        IDocumentStore store, string connectionString, Func<RollupFold> newFold,
        int retentionDays = DefaultRetentionDays, long? nowUnixNano = null, ClockSkewTolerance? clockSkew = null,
        CancellationToken ct = default)
    {
        var skew = clockSkew ?? ClockSkewTolerance.Default;
        var cutoff = Cutoff(retentionDays, nowUnixNano ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L, skew.PastNano);

        // Schema first, outside the snapshot: the rollup tables and twins, and Marten's telemetry tables (absent on
        // an install that has never admitted a span or a log).
        await RollupSchema.EnsureAsync(connectionString, ct);
        // The twins' keys take the Environment and Version (TOBS-161): this run is the only writer of the twins.
        await RollupSchema.EnsureDimensionKeysAsync(connectionString, liveTables: false, ct);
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
        var ownTime = new OwnTimeLiveRows();
        foreach (var day in await PendingDaysAsync(conn, tx, cutoff, ct))
        {
            var (from, to) = DayRange(day, cutoff);
            // The events charted at their own time, where every accumulator has put them, and the skewed ones (charted
            // at their received time) folded per own-time bucket: where an evaluator from before TOBS-156 counted them
            // (TOBS-170, OwnTimeLiveRows). Together they are the fold of the day.
            var plain = newFold();
            var skewed = new SortedDictionary<long, RollupFold>();
            RollupFold Fold(long own, long chart)
            {
                if (chart == own)
                    return plain;
                var bucket = Floor(own, BucketNanos);
                return skewed.TryGetValue(bucket, out var f) ? f : skewed[bucket] = newFold();
            }
            spans += await StreamAsync(conn, tx, SpanDocTable, SpanTime, from, to, r =>
            {
                var span = serializer.FromJson<IngestedSpan>(r, 0);
                var chart = skew.ChartTime(span.StartUnixNano, span.ReceivedAt);
                if (!InDay(chart, from, to)) return false;
                Fold(span.StartUnixNano, chart).AddSpan(span);
                return true;
            }, ct);
            logs += await StreamAsync(conn, tx, LogDocTable, LogTime, from, to, r =>
            {
                var log = serializer.FromJson<IngestedLog>(r, 0);
                var chart = skew.ChartTime(log.TimeUnixNano, log.ReceivedAt);
                if (!InDay(chart, from, to)) return false;
                Fold(log.TimeUnixNano, chart).AddLog(log);
                return true;
            }, ct);
            // Reconciled with the Environment and Version summed out (TOBS-161, RollupKeySplit), then handed back to the
            // fold's own keys.
            var plainDelta = plain.Build();
            if (skewed.Count == 0)
            {
                var plainLive = await LiveAsync(conn, tx, plainDelta, ct);
                var plainResidual = RollupResidual.Subtract(RollupKeySplit.Coarse(plainDelta), RollupKeySplit.Coarse(plainLive));
                rows += await WriteAsync(conn, tx, RollupKeySplit.Split(plainResidual, plainDelta, plainLive), ct);
                continue;
            }
            var moves = skewed.Select(kv => new OwnTimeLiveRows.Move(kv.Key, kv.Value.Build())).ToList();
            var folded = OwnTimeLiveRows.Sum([plainDelta, .. moves.Select(m => m.Charted)]);
            var unknown = ownTime.Unknown(moves);
            if (unknown.Count > 0)
                ownTime.Learn(unknown, await LiveAsync(conn, tx, OwnTimeLiveRows.KeysAsDelta(unknown), ct),
                    await ChartedAtAsync(conn, tx, serializer, skew, newFold, unknown.Select(k => k.Bucket), ct));
            var (live, covered) = ownTime.Apply(await LiveAsync(conn, tx, folded, ct), moves);
            var residual = RollupKeySplit.Split(
                RollupResidual.Subtract(RollupKeySplit.Coarse(folded), RollupKeySplit.Coarse(live)), folded, live);
            residual = OwnTimeLiveRows.Uncounted(residual, plainDelta, moves, covered);
            rows += await WriteAsync(conn, tx, residual, ct);
        }

        await tx.CommitAsync(ct);
        return new RollupBackfillResult(spans, logs, rows, cutoff);
    }

    /// <summary>The chart-time lower bound: <paramref name="retentionDays"/> and <paramref name="skewPastNano"/> (the
    /// past clock-skew tolerance, which the rollup prune also allows) before now, floored to a whole rollup bucket. A
    /// non-positive retention falls back to the default.</summary>
    internal static long Cutoff(int retentionDays, long nowUnixNano, long skewPastNano = 0)
    {
        var days = retentionDays > 0 ? retentionDays : DefaultRetentionDays;
        return Floor(nowUnixNano - days * DayNanos - Math.Max(0, skewPastNano), BucketNanos);
    }

    private static bool InDay(long chartNano, long from, long to) => chartNano >= from && chartNano < to;

    internal static long Floor(long value, long step) => value - (((value % step) + step) % step);

    /// <summary>The chart-time range of Unix day <paramref name="day"/>, clipped below at the cutoff.</summary>
    internal static (long From, long To) DayRange(long day, long cutoff) => (Math.Max(day * DayNanos, cutoff), (day + 1) * DayNanos);

    // The fold of every stored event charted in one of the given buckets (TOBS-170): what today's accumulator puts
    // there, which is what a live row at that key would hold had it counted nothing else. Read a run of consecutive
    // buckets at a time, so a skewed agent's contiguous own times cost one read per run.
    private static async Task<RollupDelta> ChartedAtAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, ISerializer serializer, ClockSkewTolerance skew,
        Func<RollupFold> newFold, IEnumerable<long> buckets, CancellationToken ct)
    {
        var signals = new List<SignalRollupRow>();
        var ops = new List<OperationRollupRow>();
        var issues = new List<IssueRollupRow>();
        foreach (var (from, to) in Runs(buckets))
        {
            var fold = newFold();
            await StreamAsync(conn, tx, SpanDocTable, SpanTime, from, to, r =>
            {
                var span = serializer.FromJson<IngestedSpan>(r, 0);
                if (!InDay(skew.ChartTime(span.StartUnixNano, span.ReceivedAt), from, to)) return false;
                fold.AddSpan(span);
                return true;
            }, ct);
            await StreamAsync(conn, tx, LogDocTable, LogTime, from, to, r =>
            {
                var log = serializer.FromJson<IngestedLog>(r, 0);
                if (!InDay(skew.ChartTime(log.TimeUnixNano, log.ReceivedAt), from, to)) return false;
                fold.AddLog(log);
                return true;
            }, ct);
            var built = fold.Build();
            signals.AddRange(built.Signals);
            ops.AddRange(built.Operations);
            issues.AddRange(built.Issues);
        }
        return new RollupDelta(signals, ops, issues, []);
    }

    /// <summary>Bucket starts merged into half-open ranges of consecutive buckets, in order.</summary>
    internal static IEnumerable<(long From, long To)> Runs(IEnumerable<long> buckets)
    {
        long? from = null, to = null;
        foreach (var b in buckets.Distinct().Order())
        {
            if (to == b)
            {
                to = b + BucketNanos;
                continue;
            }
            if (from is { } f)
                yield return (f, to!.Value);
            (from, to) = (b, b + BucketNanos);
        }
        if (from is { } last)
            yield return (last, to!.Value);
    }

    // The JSON event-time field as bigint, written exactly as Marten's computed index on it so the index serves it.
    private static string Time(string field) => $"CAST(data ->> '{field}' as bigint)";

    // The received time as timestamptz, the expression of the ReceivedAt index the raw prune also uses, so the index
    // serves it. Postgres keeps microseconds, so it can sit up to a millisecond away from the millisecond-truncated
    // received time the fold charts with; the reads widen by that and filter exactly in C#.
    private static string Received => TelemetryRetention.ReceivedAtExpr;
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(1);

    // The received time's Unix day, from the received timestamp less the slack and as is, so both days it could
    // chart in are covered.
    private static string ReceivedDays(string table) => $@"
    SELECT DISTINCT floor(extract(epoch from {Received} - interval '1 millisecond') / 86400)::bigint AS d FROM {table} WHERE {Received} >= @rcutoff
    UNION
    SELECT DISTINCT floor(extract(epoch from {Received}) / 86400)::bigint AS d FROM {table} WHERE {Received} >= @rcutoff";

    // Candidate chart-time days (Unix day numbers) inside retention: every day holding an event time or a received
    // time of a span or log, a superset of the days holding a chart time. A day with nothing charted in it folds to
    // nothing and writes nothing.
    private static async Task<List<long>> PendingDaysAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long cutoff, CancellationToken ct)
    {
        var sql = $@"
SELECT d FROM (
    SELECT DISTINCT {Time(SpanTime)} / {DayNanos} AS d FROM {SpanDocTable} WHERE {Time(SpanTime)} >= @cutoff
    UNION
    SELECT DISTINCT {Time(LogTime)} / {DayNanos} AS d FROM {LogDocTable} WHERE {Time(LogTime)} >= @cutoff
    UNION
    {ReceivedDays(SpanDocTable)}
    UNION
    {ReceivedDays(LogDocTable)}
) days WHERE d >= @cutoffDay ORDER BY d";
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        cmd.Parameters.AddWithValue("cutoff", cutoff);
        cmd.Parameters.AddWithValue("rcutoff", Timestamp(cutoff) - Slack);
        cmd.Parameters.AddWithValue("cutoffDay", Floor(cutoff, DayNanos) / DayNanos);
        var days = new List<long>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            days.Add(reader.GetInt64(0));
        return days;
    }

    // The rows that may chart in [from, to): event time in it, or received time in it (widened by the slack). add
    // folds a row that does and reports whether it did; the count is of rows folded.
    private static async Task<long> StreamAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string table, string field, long from, long to,
        Func<NpgsqlDataReader, bool> add, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            $"SELECT data FROM {table} WHERE ({Time(field)} >= @from AND {Time(field)} < @to) "
            + $"OR ({Received} >= @rfrom AND {Received} < @rto)", conn, tx);
        cmd.Parameters.AddWithValue("from", from);
        cmd.Parameters.AddWithValue("to", to);
        cmd.Parameters.AddWithValue("rfrom", Timestamp(from) - Slack);
        cmd.Parameters.AddWithValue("rto", Timestamp(to) + Slack);
        long n = 0;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (add(reader))
                n++;
        }
        return n;
    }

    // A Unix-nanosecond time as a UTC timestamp (microsecond precision is all Postgres keeps).
    private static DateTimeOffset Timestamp(long unixNano) =>
        DateTimeOffset.UnixEpoch.AddTicks(unixNano / 100);

    // The live rollup rows at the keys the fold produced, under every Environment and Version (TOBS-161): matched on the
    // key without them, a leading prefix of the primary key, so each is an index range lookup.
    private static async Task<RollupDelta> LiveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RollupDelta fold, CancellationToken ct)
    {
        var signals = new List<SignalRollupRow>();
        if (fold.Signals.Count > 0)
        {
            await using var cmd = new NpgsqlCommand($@"
SELECT l.project_id, l.service_id, l.signal, l.bucket_start, l.event_count, l.error_count, l.bytes, l.lat_hist, l.fresh_hist,
       l.environment_id, l.version_id
FROM {Schema}.{RollupSchema.SignalTable} l
JOIN unnest(@p, @s, @k, @b) AS k(p, s, x, b)
  ON l.project_id = k.p AND l.service_id = k.s AND l.signal = k.x AND l.bucket_start = k.b", conn, tx);
            BindKeys(cmd, Distinct(fold.Signals.Select(r => (r.ProjectId, r.ServiceId, r.Signal, r.BucketStart))));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                signals.Add(new SignalRollupRow(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    r.GetInt64(5), r.GetInt64(6), r.GetFieldValue<long[]>(7), r.GetFieldValue<long[]>(8),
                    EnvironmentId: r.GetGuid(9), VersionId: r.GetGuid(10)));
        }

        var ops = new List<OperationRollupRow>();
        if (fold.Operations.Count > 0)
        {
            await using var cmd = new NpgsqlCommand($@"
SELECT l.project_id, l.service_id, l.operation, l.bucket_start, l.count, l.error_count, l.lat_hist, l.environment_id, l.version_id
FROM {Schema}.{RollupSchema.OperationTable} l
JOIN unnest(@p, @s, @k, @b) AS k(p, s, x, b)
  ON l.project_id = k.p AND l.service_id = k.s AND l.operation = k.x AND l.bucket_start = k.b", conn, tx);
            BindKeys(cmd, Distinct(fold.Operations.Select(r => (r.ProjectId, r.ServiceId, r.Operation, r.BucketStart))));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                ops.Add(new OperationRollupRow(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    r.GetInt64(5), r.GetFieldValue<long[]>(6), EnvironmentId: r.GetGuid(7), VersionId: r.GetGuid(8)));
        }

        var issues = new List<IssueRollupRow>();
        if (fold.Issues.Count > 0)
        {
            await using var cmd = new NpgsqlCommand($@"
SELECT l.project_id, l.service_id, l.fingerprint, l.bucket_start, l.count, l.environment_id, l.version_id
FROM {Schema}.{RollupSchema.IssueTable} l
JOIN unnest(@p, @s, @k, @b) AS k(p, s, x, b)
  ON l.project_id = k.p AND l.service_id = k.s AND l.fingerprint = k.x AND l.bucket_start = k.b", conn, tx);
            BindKeys(cmd, Distinct(fold.Issues.Select(r => (r.ProjectId, r.ServiceId, r.Fingerprint, r.BucketStart))));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                issues.Add(new IssueRollupRow(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetInt64(3), r.GetInt64(4),
                    r.GetGuid(5), r.GetGuid(6)));
        }

        return new RollupDelta(signals, ops, issues, []);
    }

    // Each key once: a fold names a key without its dimensions once per Environment and Version under it, and the join
    // would return the live rows once per mention.
    private static List<(Guid P, Guid S, string X, long B)> Distinct(IEnumerable<(Guid P, Guid S, string X, long B)> keys) =>
        keys.Distinct().ToList();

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
            "project_id, service_id, signal, bucket_start, event_count, error_count, bytes, lat_hist, fresh_hist, lat_max, environment_id, version_id",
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
                await w.WriteAsync(r.EnvironmentId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(r.VersionId, NpgsqlDbType.Uuid, ct);
            }, ct);
        await CopyAsync(conn, RollupSchema.OperationTable,
            "project_id, service_id, operation, bucket_start, count, error_count, lat_hist, lat_max, environment_id, version_id",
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
                await w.WriteAsync(o.EnvironmentId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(o.VersionId, NpgsqlDbType.Uuid, ct);
            }, ct);
        await CopyAsync(conn, RollupSchema.IssueTable,
            "project_id, service_id, fingerprint, bucket_start, count, environment_id, version_id",
            delta.Issues, async (w, i) =>
            {
                await w.WriteAsync(i.ProjectId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(i.ServiceId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(i.Fingerprint, NpgsqlDbType.Text, ct);
                await w.WriteAsync(i.BucketStart, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(i.Count, NpgsqlDbType.Bigint, ct);
                await w.WriteAsync(i.EnvironmentId, NpgsqlDbType.Uuid, ct);
                await w.WriteAsync(i.VersionId, NpgsqlDbType.Uuid, ct);
            }, ct);

        // A (fingerprint, session) pair seen on several days arrives once per day: keep the latest, as the live
        // session set does. Within one day's fold every pair is unique, so a single upsert statement is safe.
        if (delta.Sessions.Count > 0)
        {
            var table = $"{Schema}.{RollupSchema.Backfill(RollupSchema.SessionTable)}";
            await using var cmd = new NpgsqlCommand($@"
INSERT INTO {table} AS t (project_id, service_id, fingerprint, session_id, last_seen_nano, environment_id, version_id)
SELECT * FROM unnest(@p, @s, @f, @sid, @seen, @env, @ver)
ON CONFLICT (project_id, service_id, fingerprint, session_id, environment_id, version_id) DO UPDATE SET
    last_seen_nano = GREATEST(t.last_seen_nano, excluded.last_seen_nano)", conn, tx);
            cmd.Parameters.Add(new NpgsqlParameter("p", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = delta.Sessions.Select(x => x.ProjectId).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("s", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = delta.Sessions.Select(x => x.ServiceId).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("f", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = delta.Sessions.Select(x => x.Fingerprint).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("sid", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = delta.Sessions.Select(x => x.SessionId).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("seen", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = delta.Sessions.Select(x => x.LastSeenNano).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("env", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = delta.Sessions.Select(x => x.EnvironmentId).ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter("ver", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = delta.Sessions.Select(x => x.VersionId).ToArray() });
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
