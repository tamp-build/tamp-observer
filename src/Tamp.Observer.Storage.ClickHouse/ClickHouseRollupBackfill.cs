using ClickHouse.Client.ADO;
using ClickHouse.Client.Copy;
using ClickHouse.Client.Utility;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.ClickHouse;

/// <summary>
/// The ClickHouse rollup backfill (TOBS-66): folds telemetry stored before the live rollup existed into the
/// rollup's backfill twins (<see cref="ClickHouseRollupSchema.Backfill"/>), so historical windows are not blank on a
/// tier that predates the rollup.
/// <list type="bullet">
/// <item><b>Only what the live rollup lacks.</b> Raw rows the live rollup already counted carry
/// <c>rolled_up = 1</c> (set by <see cref="ClickHouseEventSink"/>); the backfill reads <c>rolled_up = 0</c> only, so
/// nothing is counted twice however the run overlaps with live admission, and whatever bucket the live rollup counted
/// an event at: an evaluator from before TOBS-156 counted a skewed agent's events at their own time, not where they
/// chart today, and the backfill never reads them (TOBS-170).</item>
/// <item><b>Idempotent.</b> Every run truncates the backfill twins and rebuilds them from the raw rows, so a second
/// run produces the same tables rather than adding to them. It is a one-shot: do not run two at once.</item>
/// <item><b>Bounded by rollup retention.</b> Events charted before the retention window (in whole rollup buckets,
/// with the past clock-skew tolerance on top, as the TTL allows) are skipped; the twins carry the same TTL as the
/// live rollup.</item>
/// <item><b>Bounded memory.</b> Rows are streamed one chart-time day at a time and each day's fold is flushed
/// before the next. Buckets never straddle a day; a session seen on several days yields one row per day, and the
/// reads keep the latest, as they do for the live session set.</item>
/// </list>
/// <para>Days are chart-time days (TOBS-156, <see cref="ClockSkewTolerance"/>): the time the fold buckets each event
/// at, computed here by <see cref="ClickHouseSchema.ChartTimeSql"/> exactly as the fold computes it, so a skewed
/// agent's event lands in the day its bucket is in. The tolerance must be the one the fold was built with.</para>
/// </summary>
public static class ClickHouseRollupBackfill
{
    private const long DayNanos = 86_400_000_000_000L;
    private const long BucketNanos = 60_000_000_000L;

    /// <summary>Run the backfill. <paramref name="newFold"/> makes a fresh fold per day; <paramref name="nowUnixNano"/>
    /// pins "now" for the retention bound (defaults to the wall clock); <paramref name="clockSkew"/> is the tolerance
    /// the fold charts with (null: the default).</summary>
    public static async Task<RollupBackfillResult> RunAsync(
        string connectionString, Func<RollupFold> newFold,
        int retentionDays = ClickHouseRollupSchema.DefaultRetentionDays,
        long? nowUnixNano = null, ClockSkewTolerance? clockSkew = null, CancellationToken ct = default)
    {
        var skew = clockSkew ?? ClockSkewTolerance.Default;
        var days = retentionDays > 0 ? retentionDays : ClickHouseRollupSchema.DefaultRetentionDays;
        var now = nowUnixNano ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        var cutoff = Floor(now - days * DayNanos - skew.PastNano, BucketNanos);
        var spanChart = ClickHouseSchema.ChartTimeSql("start_unix_nano", skew);
        var logChart = ClickHouseSchema.ChartTimeSql("time_unix_nano", skew);

        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);

        foreach (var table in ClickHouseRollupSchema.RollupTables)
            await ExecAsync(conn, $"TRUNCATE TABLE {ClickHouseRollupSchema.Backfill(table)}", ct);

        long spans = 0, logs = 0, rows = 0;
        foreach (var day in await PendingDaysAsync(conn, cutoff, spanChart, logChart, ct))
        {
            var from = Math.Max(day * DayNanos, cutoff);
            var to = (day + 1) * DayNanos;
            var fold = newFold();
            spans += await StreamSpansAsync(conn, from, to, spanChart, fold.AddSpan, ct);
            logs += await StreamLogsAsync(conn, from, to, logChart, fold.AddLog, ct);
            rows += await WriteAsync(conn, fold.Build(), ct);
        }
        return new RollupBackfillResult(spans, logs, rows, cutoff);
    }

    internal static long Floor(long value, long step) => value - (((value % step) + step) % step);

    // The chart-time days (Unix day numbers) holding at least one not-yet-rolled-up span or log inside retention.
    private static async Task<List<long>> PendingDaysAsync(
        ClickHouseConnection conn, long cutoff, string spanChart, string logChart, CancellationToken ct)
    {
        var days = new List<long>();
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT DISTINCT d FROM (
    SELECT intDiv({spanChart}, {{day:Int64}}) AS d FROM {ClickHouseSchema.SpansTable}
    WHERE rolled_up = 0 AND {spanChart} >= {{cutoff:Int64}}
    UNION ALL
    SELECT intDiv({logChart}, {{day:Int64}}) AS d FROM {ClickHouseSchema.LogsTable}
    WHERE rolled_up = 0 AND {logChart} >= {{cutoff:Int64}}
) ORDER BY d";
        cmd.AddParameter("cutoff", "Int64", cutoff);
        cmd.AddParameter("day", "Int64", DayNanos);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            days.Add(Convert.ToInt64(reader["d"]));
        return days;
    }

    private static async Task<long> StreamSpansAsync(
        ClickHouseConnection conn, long from, long to, string chart, Action<IngestedSpan> add, CancellationToken ct)
    {
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT project_id, service_id, environment_id, version_id, name, start_unix_nano, duration_nano, status_code, fingerprint,
       JSONExtractString(attributes, 'tamp.session.id') AS sid, received_at
FROM {ClickHouseSchema.SpansTable}
WHERE rolled_up = 0 AND {chart} >= {{from:Int64}} AND {chart} < {{to:Int64}}";
        cmd.AddParameter("from", "Int64", from);
        cmd.AddParameter("to", "Int64", to);
        long n = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            add(new IngestedSpan
            {
                ProjectId = (Guid)r["project_id"],
                ServiceId = (Guid)r["service_id"],
                EnvironmentId = r["environment_id"] as Guid?,
                VersionId = (Guid)r["version_id"],
                Name = (string)r["name"],
                TraceId = "",
                SpanId = "",
                StartUnixNano = Convert.ToInt64(r["start_unix_nano"]),
                DurationNano = Convert.ToInt64(r["duration_nano"]),
                StatusCode = Convert.ToInt32(r["status_code"]),
                Fingerprint = r["fingerprint"] as string,
                Attributes = SessionAttributes((string)r["sid"]),
                ReceiptId = "",
                ReceivedAt = ReceivedAt(r["received_at"]),
            });
            n++;
        }
        return n;
    }

    private static async Task<long> StreamLogsAsync(
        ClickHouseConnection conn, long from, long to, string chart, Action<IngestedLog> add, CancellationToken ct)
    {
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT project_id, service_id, environment_id, version_id, time_unix_nano, severity_number, fingerprint,
       JSONExtractString(attributes, 'tamp.session.id') AS sid, received_at
FROM {ClickHouseSchema.LogsTable}
WHERE rolled_up = 0 AND {chart} >= {{from:Int64}} AND {chart} < {{to:Int64}}";
        cmd.AddParameter("from", "Int64", from);
        cmd.AddParameter("to", "Int64", to);
        long n = 0;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            add(new IngestedLog
            {
                ProjectId = (Guid)r["project_id"],
                ServiceId = (Guid)r["service_id"],
                EnvironmentId = r["environment_id"] as Guid?,
                VersionId = (Guid)r["version_id"],
                TimeUnixNano = Convert.ToInt64(r["time_unix_nano"]),
                SeverityNumber = Convert.ToInt32(r["severity_number"]),
                Fingerprint = r["fingerprint"] as string,
                Attributes = SessionAttributes((string)r["sid"]),
                ReceiptId = "",
                ReceivedAt = ReceivedAt(r["received_at"]),
            });
            n++;
        }
        return n;
    }

    // Only the session key matters to the fold; JSONExtractString yields '' when the attribute is absent.
    internal static Dictionary<string, string> SessionAttributes(string sessionId) =>
        sessionId.Length == 0 ? [] : new Dictionary<string, string> { ["tamp.session.id"] = sessionId };

    private static DateTimeOffset ReceivedAt(object value) =>
        new(DateTime.SpecifyKind(Convert.ToDateTime(value), DateTimeKind.Utc));

    private static async Task<long> WriteAsync(ClickHouseConnection conn, RollupDelta delta, CancellationToken ct)
    {
        await BulkAsync(conn, ClickHouseRollupSchema.SignalTable,
            ["project_id", "service_id", "environment_id", "version_id", "signal", "bucket_start", "event_count", "error_count", "bytes",
             "lat_hist", "fresh_hist", "lat_max"],
            delta.Signals.Select(r => new object?[]
            {
                r.ProjectId, r.ServiceId, r.EnvironmentId, r.VersionId, r.Signal, r.BucketStart, r.EventCount, r.ErrorCount, r.Bytes,
                r.LatHist, r.FreshHist, r.LatMaxNano,
            }),
            delta.Signals.Count, ct);
        await BulkAsync(conn, ClickHouseRollupSchema.OperationTable,
            ["project_id", "service_id", "environment_id", "version_id", "operation", "bucket_start", "count", "error_count", "lat_hist", "lat_max"],
            delta.Operations.Select(o => new object?[]
                { o.ProjectId, o.ServiceId, o.EnvironmentId, o.VersionId, o.Operation, o.BucketStart, o.Count, o.ErrorCount, o.LatHist, o.LatMaxNano }),
            delta.Operations.Count, ct);
        await BulkAsync(conn, ClickHouseRollupSchema.IssueTable,
            ["project_id", "service_id", "environment_id", "version_id", "fingerprint", "bucket_start", "count"],
            delta.Issues.Select(i => new object?[] { i.ProjectId, i.ServiceId, i.EnvironmentId, i.VersionId, i.Fingerprint, i.BucketStart, i.Count }),
            delta.Issues.Count, ct);
        await BulkAsync(conn, ClickHouseRollupSchema.SessionTable,
            ["project_id", "service_id", "environment_id", "version_id", "fingerprint", "session_id", "last_seen_nano"],
            delta.Sessions.Select(se => new object?[]
                { se.ProjectId, se.ServiceId, se.EnvironmentId, se.VersionId, se.Fingerprint, se.SessionId, se.LastSeenNano }),
            delta.Sessions.Count, ct);
        return delta.Signals.Count + delta.Operations.Count + delta.Issues.Count + delta.Sessions.Count;
    }

    private static async Task BulkAsync(
        ClickHouseConnection conn, string rollupTable, string[] columns, IEnumerable<object?[]> rows, int count, CancellationToken ct)
    {
        if (count == 0)
            return;
        using var bulk = new ClickHouseBulkCopy(conn)
        {
            DestinationTableName = ClickHouseRollupSchema.Backfill(rollupTable),
            ColumnNames = columns,
            BatchSize = 100_000,
        };
        await bulk.InitAsync();
        await bulk.WriteToServerAsync(rows, ct);
    }

    private static async Task ExecAsync(ClickHouseConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
