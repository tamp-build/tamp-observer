using System.Data;
using System.Data.Common;
using DuckDB.NET.Data;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.DuckDb;

/// <summary>
/// The DuckDB on-demand analytical accelerator (ADR 0005 middle tier). Postgres stays the quiet system of
/// record; this provider spins an embedded DuckDB per query, attaches Postgres via DuckDB's postgres
/// extension, runs the heavy columnar aggregation (sorted-list percentiles / GROUP BY) in DuckDB's engine, and goes
/// idle again. Zero standing infra, zero idle cost. Third translator of the capability interface (ADR 0006).
///
/// Note: the postgres extension and (first run) its download require network; an air-gapped deployment
/// pre-bundles the extension. The span/log fields are read out of Marten's jsonb `data` column.
/// <para>The top operations and the operation series are read from the Postgres floor's operation rollup over the
/// attach (TOBS-172), as the other tiers read their own, so they see as far back as the rollup is kept (longer than raw
/// spans) and agree with each other on every window. The span and issue series are answered here from the raw events,
/// keyed by the rollup bucket each event falls in (<see cref="RollupGrid"/>), so they count exactly what the rollup
/// counts on any window inside raw retention (TOBS-143). Raw percentiles are nearest-rank (<see cref="NearestRank"/>),
/// the one definition every tier computes identically; series p95s are the rollup's histogram estimate, read from the
/// rollup or built here from the raw durations on the same grid (TOBS-159).</para>
/// <para>The raw series key on the same chart time the rollup is bucketed by (TOBS-156, <see cref="ClockSkewTolerance"/>):
/// <paramref name="clockSkew"/> must be the evaluator's tolerance (null: the default). Document reads (traces, logs,
/// percentiles) stay on each event's own time.</para>
/// </summary>
public sealed class DuckDbObservabilityStore(
    string postgresConnectionString, string schema = "observer", ClockSkewTolerance? clockSkew = null)
    : IObservabilityStore, IDisposable
{
    private readonly ClockSkewTolerance _clockSkew = clockSkew ?? ClockSkewTolerance.Default;

    private readonly string _attach = ToLibpq(postgresConnectionString);
    private readonly string _spans = $"pg.{schema}.mt_doc_ingestedspan";
    private readonly string _logs = $"pg.{schema}.mt_doc_ingestedlog";
    // The signal rollup and its backfill twin (RollupSchema on the Postgres floor): plain tables, not documents.
    private readonly string _signalRollup = $"pg.{schema}.observer_rollup_signal";
    private readonly string _signalRollupBackfill = $"pg.{schema}.observer_rollup_signal_backfill";
    // The operation rollup and its backfill twin (TOBS-172): the top operations and the operation series read them.
    private readonly string _operationRollup = $"pg.{schema}.observer_rollup_operation";
    private readonly string _operationRollupBackfill = $"pg.{schema}.observer_rollup_operation_backfill";

    // One long-lived in-process DuckDB connection with the Postgres attach held open, reused across reads
    // (TOBS-34). The connection is single-threaded, so access is serialized through the gate; with the attach
    // already established each query is fast, so serializing a handful of parallel reads is cheap. A broken
    // connection is rebuilt on the next acquire.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DuckDBConnection? _shared;

    /// <summary>The current shared connection, or null before the first read. Test seam for the gate's
    /// rebuild-on-broken path; production code never touches it.</summary>
    internal DuckDBConnection? SharedConnection => _shared;

    /// <summary>The rollup bucket width the rollup-shaped reads key events by (TOBS-143): the evaluator's, 60s, in
    /// production. Test seam: the read-path suites seed nanosecond timestamps and set 1, an exact grid.</summary>
    internal long RollupBucketNanos { get; init; } = RollupGrid.BucketNanos;

    /// <summary>Builds the in-process DuckDB connection. Test seam to observe the half-opened connection when the
    /// attach fails.</summary>
    internal Func<DuckDBConnection> ConnectionFactory { get; init; } = static () => new DuckDBConnection("DataSource=:memory:");

    private sealed class Lease(SemaphoreSlim gate, DuckDBConnection conn) : IAsyncDisposable
    {
        public DuckDBConnection Conn => conn;
        public ValueTask DisposeAsync()
        {
            gate.Release();
            return ValueTask.CompletedTask;
        }
    }

    public async Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default)
    {
        // Raw spans in the exact window, percentiles nearest-rank (TOBS-143) over the sorted durations.
        var (where, bind) = SpanWhere(query);
        var sql = $@"
SELECT c, e, {NearestRankSql("s", "c", 50)} AS p50, {NearestRankSql("s", "c", 95)} AS p95, {NearestRankSql("s", "c", 99)} AS p99
FROM (
    SELECT count(*) AS c,
           count(*) FILTER (WHERE CAST(json_extract_string(data,'$.StatusCode') AS INTEGER) = 2) AS e,
           list_sort(list(CAST(json_extract_string(data,'$.DurationNano') AS BIGINT))) AS s
    FROM {_spans} WHERE {where}
)";

        var result = new LatencyPercentiles(0, 0, 0, 0);
        await using var lease = await OpenAsync(ct);
        await ReadAsync(lease.Conn, sql, bind, r =>
        {
            var count = Convert.ToInt64(r["c"]);
            if (count > 0)
                result = new LatencyPercentiles(count, Dbl(r["p50"]), Dbl(r["p95"]), Dbl(r["p99"]), Convert.ToInt64(r["e"]));
        }, ct);
        return result;
    }

    public async Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default)
    {
        // The operation rollup on the floor, as every tier reads its own (TOBS-172), narrowed by the Environment and
        // Version it is keyed by (TOBS-161). Summed and ranked by the order every tier shares.
        var rows = new List<(string, long, long)>();
        await ReadOperationRollupAsync(query, "operation, count, error_count", latMax: false,
            r => rows.Add(((string)r["operation"], Convert.ToInt64(r["count"]), Convert.ToInt64(r["error_count"]))), ct);
        return OperationStat.Top(rows, limit);
    }

    // The rows of the floor's operation rollup and its backfill twin in the query's scope (TOBS-172), the rows the floor's
    // own operation reads fold. As on the floor, a twin that does not exist yet reads the live table alone and a rollup
    // not created yet reads as empty (TOBS-79); with latMax, a rollup from before the latency maximum (TOBS-143) reads it
    // as 0, "not recorded", which never clamps a percentile.
    private async Task ReadOperationRollupAsync(
        SpanQuery query, string columns, bool latMax, Action<DbDataReader> row, CancellationToken ct)
    {
        var where = "project_id = CAST($projectId AS UUID) AND bucket_start >= $start AND bucket_start < $end";
        var bind = new List<(string, object)>
        {
            ("projectId", query.ProjectId.ToString()),
            ("start", query.Window.StartUnixNano),
            ("end", query.Window.EndUnixNano),
        };
        if (query.ServiceId is Guid serviceId)
        {
            where += " AND service_id = CAST($serviceId AS UUID)";
            bind.Add(("serviceId", serviceId.ToString()));
        }
        // The Environment and Version (TOBS-161). A floor rollup from before them has no such columns, and nothing
        // admitted under them is rolled up there yet, so a scoped read of it reads as empty.
        if (query.EnvironmentId is Guid envId)
        {
            where += " AND environment_id = CAST($envId AS UUID)";
            bind.Add(("envId", envId.ToString()));
        }
        if (query.VersionId is Guid verId)
        {
            where += " AND version_id = CAST($verId AS UUID)";
            bind.Add(("verId", verId.ToString()));
        }
        string Sql(string max, bool withBackfill)
        {
            var select = columns + (latMax ? ", " + max : "");
            return $"SELECT {select} FROM {_operationRollup} WHERE {where}"
                + (withBackfill ? $" UNION ALL SELECT {select} FROM {_operationRollupBackfill} WHERE {where}" : "");
        }

        await using var lease = await OpenAsync(ct);
        foreach (var max in new[] { "lat_max", "CAST(0 AS BIGINT) AS lat_max" })
        {
            var read = await TryReadRollupAsync(lease.Conn, Sql(max, withBackfill: true), bind.ToArray(), row, ct);
            if (read == RollupRead.MissingTable)
                read = await TryReadRollupAsync(lease.Conn, Sql(max, withBackfill: false), bind.ToArray(), row, ct);
            if (read != RollupRead.MissingColumn || !latMax || query.IsScoped)
                return;
        }
    }

    public async Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default)
    {
        // Error occurrences grouped natively by (operation, fingerprint); the top-per-operation pick is shared.
        var (where, bind) = SpanWhere(query);
        var sql = $@"
SELECT json_extract_string(data,'$.Name') AS name,
       json_extract_string(data,'$.Fingerprint') AS fp,
       count(*) AS c
FROM {_spans} WHERE {where} AND {HasIssueFingerprint}
GROUP BY name, fp";

        await using var lease = await OpenAsync(ct);
        await using var cmd = Command(lease.Conn, sql, bind);
        var rows = new List<(string, string, long)>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(((string)reader["name"], (string)reader["fp"], Convert.ToInt64(reader["c"])));
        return OperationIssue.TopPerOperation(rows);
    }

    public async Task<TraceView> GetTraceAsync(Guid projectId, string traceId, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;
        (string, object)[] bind = [("projectId", projectId.ToString()), ("traceId", traceId)];
        const string match = "json_extract_string(data,'$.ProjectId') = $projectId AND json_extract_string(data,'$.TraceId') = $traceId";

        // Every field of the document (TOBS-143), in the order every tier uses: spans by start, then span id, then
        // document id; logs by time, then document id. Ids compare as their canonical text, as a Postgres uuid does.
        var spans = new List<IngestedSpan>();
        await ReadAsync(conn, $"SELECT {SpanColumns} FROM {_spans} WHERE {match} ORDER BY start_nano, span_id, id", bind,
            r => spans.Add(MapSpan(r)), ct);

        var logs = new List<IngestedLog>();
        await ReadAsync(conn, $"SELECT {LogColumns} FROM {_logs} WHERE {match} ORDER BY time_nano, id", bind,
            r => logs.Add(MapLog(r)), ct);

        return new TraceView(spans, logs);
    }

    // The span document's fields, by the names MapSpan reads.
    private const string SpanColumns = @"
       json_extract_string(data,'$.Id') AS id,
       json_extract_string(data,'$.ProjectId') AS project_id,
       json_extract_string(data,'$.ServiceId') AS service_id,
       json_extract_string(data,'$.EnvironmentId') AS environment_id,
       json_extract_string(data,'$.VersionId') AS version_id,
       json_extract_string(data,'$.TraceId') AS trace_id,
       json_extract_string(data,'$.SpanId') AS span_id,
       json_extract_string(data,'$.ParentSpanId') AS parent_span_id,
       json_extract_string(data,'$.Name') AS name,
       CAST(json_extract_string(data,'$.Kind') AS INTEGER) AS kind,
       CAST(json_extract_string(data,'$.StartUnixNano') AS BIGINT) AS start_nano,
       CAST(json_extract_string(data,'$.EndUnixNano') AS BIGINT) AS end_nano,
       CAST(json_extract_string(data,'$.DurationNano') AS BIGINT) AS duration_nano,
       CAST(json_extract_string(data,'$.StatusCode') AS INTEGER) AS status_code,
       json_extract_string(data,'$.StatusMessage') AS status_message,
       json_extract(data,'$.Attributes')::VARCHAR AS attributes,
       json_extract_string(data,'$.Fingerprint') AS fingerprint,
       json_extract_string(data,'$.InstanceId') AS instance_id,
       json_extract_string(data,'$.ReceiptId') AS receipt_id,
       json_extract_string(data,'$.ReceivedAt') AS received_at";

    // The log document's fields, by the names MapLog reads.
    private const string LogColumns = @"
       json_extract_string(data,'$.Id') AS id,
       json_extract_string(data,'$.ProjectId') AS project_id,
       json_extract_string(data,'$.ServiceId') AS service_id,
       json_extract_string(data,'$.EnvironmentId') AS environment_id,
       json_extract_string(data,'$.VersionId') AS version_id,
       CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) AS time_nano,
       CAST(json_extract_string(data,'$.SeverityNumber') AS INTEGER) AS sev_num,
       json_extract_string(data,'$.SeverityText') AS sev_text,
       json_extract_string(data,'$.Body') AS body,
       json_extract_string(data,'$.TraceId') AS trace_id,
       json_extract_string(data,'$.SpanId') AS span_id,
       json_extract(data,'$.Attributes')::VARCHAR AS attributes,
       json_extract_string(data,'$.Fingerprint') AS fingerprint,
       json_extract_string(data,'$.InstanceId') AS instance_id,
       json_extract_string(data,'$.ReceiptId') AS receipt_id,
       json_extract_string(data,'$.ReceivedAt') AS received_at";

    private static IngestedSpan MapSpan(DbDataReader r) => new()
    {
        Id = ParseGuid(r["id"] as string) ?? Guid.Empty,
        ProjectId = Guid.Parse((string)r["project_id"]),
        ServiceId = Guid.Parse((string)r["service_id"]),
        EnvironmentId = ParseGuid(r["environment_id"] as string),
        VersionId = Guid.Parse((string)r["version_id"]),
        TraceId = (string)r["trace_id"],
        SpanId = (string)r["span_id"],
        ParentSpanId = r["parent_span_id"] as string,
        Name = (string)r["name"],
        Kind = Convert.ToInt32(r["kind"]),
        StartUnixNano = Convert.ToInt64(r["start_nano"]),
        EndUnixNano = Convert.ToInt64(r["end_nano"]),
        DurationNano = Convert.ToInt64(r["duration_nano"]),
        StatusCode = Convert.ToInt32(r["status_code"]),
        StatusMessage = r["status_message"] as string,
        Attributes = ParseAttrs(r["attributes"] as string),
        Fingerprint = r["fingerprint"] as string,
        InstanceId = (string)r["instance_id"],
        ReceiptId = (string)r["receipt_id"],
        ReceivedAt = ParseTime(r["received_at"] as string),
    };

    private static IngestedLog MapLog(DbDataReader r) => new()
    {
        Id = ParseGuid(r["id"] as string) ?? Guid.Empty,
        ProjectId = Guid.Parse((string)r["project_id"]),
        ServiceId = Guid.Parse((string)r["service_id"]),
        EnvironmentId = ParseGuid(r["environment_id"] as string),
        VersionId = Guid.Parse((string)r["version_id"]),
        TimeUnixNano = Convert.ToInt64(r["time_nano"]),
        SeverityNumber = Convert.ToInt32(r["sev_num"]),
        SeverityText = r["sev_text"] as string,
        Body = r["body"] as string,
        TraceId = r["trace_id"] as string,
        SpanId = r["span_id"] as string,
        Attributes = ParseAttrs(r["attributes"] as string),
        Fingerprint = r["fingerprint"] as string,
        InstanceId = (string)r["instance_id"],
        ReceiptId = (string)r["receipt_id"],
        ReceivedAt = ParseTime(r["received_at"] as string),
    };

    // The document's receive time as Marten wrote it (an ISO 8601 string with its offset), or the default when absent.
    private static DateTimeOffset ParseTime(string? value) =>
        DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var t) ? t : default;

    public async Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;
        var where = "json_extract_string(data,'$.ProjectId') = $projectId"
                  + " AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) >= $start"
                  + " AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) < $end";
        var bind = new List<(string, object)>
        {
            ("projectId", query.ProjectId.ToString()),
            ("start", query.Window.StartUnixNano),
            ("end", query.Window.EndUnixNano),
        };
        where += NarrowLogs(query, bind);
        if (query.Before is { } before)
        {
            // Keyset on (time, id) (TOBS-150): strictly before the last row served. The id is Marten's lowercase text,
            // compared as text like the order.
            where += " AND (CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) < $before"
                   + " OR (CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) = $before"
                   + " AND json_extract_string(data,'$.Id') < $beforeId))";
            bind.Add(("before", before.TimeUnixNano));
            bind.Add(("beforeId", before.Id.ToString()));
        }
        // Ties on time break on the document id, the same way on every tier (TOBS-143).
        var order = query.Ascending ? "ASC" : "DESC";
        var sql = $@"
SELECT {LogColumns}
FROM {_logs} WHERE {where}
ORDER BY time_nano {order}, id {order} LIMIT {LogLimit(query.Limit)}";
        var logs = new List<IngestedLog>();
        await ReadAsync(conn, sql, bind.ToArray(), r => logs.Add(MapLog(r)), ct);
        return logs;
    }

    public async Task<LogTailPage> TailLogsAsync(LogTailQuery query, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;
        // The whole poll runs inside Postgres (postgres_query): the cursor, the narrowing filters, the received order and
        // the limit (TOBS-174). Postgres walks the floor's ReceivedAt index from the cursor and stops at the limit, so a
        // poll copies at most a page of rows into DuckDB however old the cursor is; filtering, ordering and limiting here
        // instead copied every row of the project received since the cursor, on every poll. The received time comes back
        // as Postgres holds it, so the keys match the floor's exactly. Only the page is re-sorted here, since the rows of
        // a table function carry no order.
        var sql = $@"
SELECT {LogColumns}, epoch_us(received) AS received_us
FROM postgres_query('pg', '{TailRemoteSql(query).Replace("'", "''")}')
ORDER BY received_us, id";
        var logs = new List<IngestedLog>();
        LogReceipt? last = null;
        try
        {
            await using var cmd = Command(conn, sql, []);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var log = MapLog(reader);
                logs.Add(log);
                last = new LogReceipt(Convert.ToInt64(reader["received_us"]), log.Id);
            }
        }
        catch (DuckDBException ex) when (ex.Message.Contains("does not exist", StringComparison.Ordinal))
        {
            // No log has been stored yet (Marten creates the table on first write): nothing to tail, as on the floor.
            return new LogTailPage([], null);
        }
        return new LogTailPage(logs, last);
    }

    /// <summary>
    /// A tail poll as Postgres runs it (TOBS-150, TOBS-174): the project's logs received strictly after the cursor, narrowed
    /// by the explorer's filters, in received order and then id order, at most a page of them. The same predicates, order
    /// and limit as the floor's tail (MartenObservabilityStore.TailQuery), so both tiers serve the same rows. The project
    /// and the received bound and order go through the expressions the floor's (project, received) index is built over
    /// (TOBS-188), so the poll is a walk along that index over this project's rows only, which stops at the limit.
    /// <para>postgres_query takes no parameters, so every value is written into the text: a Guid, a timestamp and a
    /// number are formatted here from typed values, and caller text (a trace id, category, session id or search) is
    /// sent hex-encoded and decoded by Postgres (<see cref="PgText"/>), so no character of it can end the literal.</para>
    /// Exposed for the index and bound tests.
    /// </summary>
    internal string TailRemoteSql(LogTailQuery query)
    {
        var received = $"{schema}.mt_immutable_timestamptz(data ->> 'ReceivedAt')";
        var from = query.After.ReceivedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff", System.Globalization.CultureInfo.InvariantCulture);
        var after = $"'{from}+00'::timestamptz";
        var f = query.Filters;
        var where = $"{received} >= {after} AND ({received} > {after} OR id > '{query.After.Id:D}'::uuid)"
                  + $" AND {PgProject} = '{query.ProjectId:D}'::uuid";
        // The id filters compare as uuid, the way Marten compares a Guid member on the floor and the expression its
        // ServiceId and VersionId indexes are built over (TOBS-197), so a narrowed poll can use them. Compared as text,
        // no index matched and the poll walked the project's rows to find the matching ones.
        if (f.ServiceId is Guid serviceId)
            where += $" AND {PgUuid("ServiceId")} = '{serviceId:D}'::uuid";
        if (f.EnvironmentId is Guid envId)
            where += $" AND {PgUuid("EnvironmentId")} = '{envId:D}'::uuid";
        if (f.VersionId is Guid verId)
            where += $" AND {PgUuid("VersionId")} = '{verId:D}'::uuid";
        if (f.MinSeverityNumber is int min)
            where += $" AND CAST(data ->> 'SeverityNumber' as integer) >= {min.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        if (f.TraceId is { Length: > 0 } traceId)
            where += $" AND data ->> 'TraceId' = {PgText(traceId)}";
        if (f.Category is { Length: > 0 } category)
            where += $" AND data -> 'Attributes' ->> 'log.category' = {PgText(category)}";
        if (f.SessionId is { Length: > 0 } sessionId)
            where += $" AND data -> 'Attributes' ->> 'tamp.session.id' = {PgText(sessionId)}";
        if (f.Search is { Length: > 0 } search)
            // Literal and case-insensitive, lowered the way the floor lowers it (ToLowerInvariant, then a substring of
            // Postgres's lower() of the body): strpos has no wildcards, so '%', '_' and '\' match only themselves.
            where += $" AND strpos(lower(data ->> 'Body'), {PgText(search.ToLowerInvariant())}) > 0";
        return $"SELECT data::text AS data, {received} AS received FROM {schema}.mt_doc_ingestedlog"
             + $" WHERE {where} ORDER BY {received}, id LIMIT {LogLimit(query.Limit).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    }

    /// <summary>A text value as a Postgres expression that cannot be read any other way: its UTF-8 bytes in hex, decoded
    /// by Postgres. Only hex digits sit inside the quotes, whatever the text holds and whatever the server's string
    /// settings are.</summary>
    private static string PgText(string value) =>
        $"convert_from(decode('{Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(value))}', 'hex'), 'UTF8')";

    /// <summary>A telemetry row's project as the floor compares it and as its (project, ...) indexes lead with it
    /// (TelemetryIndexes on the Postgres tier, TOBS-167 and TOBS-188), so a remote predicate on it is an index range.</summary>
    private const string PgProject = "CAST(data ->> 'ProjectId' as uuid)";

    /// <summary>A Guid member of a telemetry row as Marten compares it on the floor and builds its index over it (a
    /// computed index on <c>CAST(data ->> 'Member' as uuid)</c>), so a remote predicate on it can use that index.</summary>
    private static string PgUuid(string member) => $"CAST(data ->> '{member}' as uuid)";

    /// <summary>A number as a Postgres bigint expression, formatted invariantly. Spelled as a cast, so a negative value
    /// written after a minus sign cannot read as a comment.</summary>
    private static string PgBigint(long value) =>
        $"CAST({value.ToString(System.Globalization.CultureInfo.InvariantCulture)} AS bigint)";

    private static int LogLimit(int limit) => limit <= 0 ? 200 : limit;

    // The explorer's narrowing filters as a WHERE suffix, binding each one used, for the window read. The tail writes
    // the same filters into its Postgres query instead (TailRemoteSql, TOBS-174).
    private static string NarrowLogs(LogQuery query, List<(string, object)> bind)
    {
        var where = "";
        if (query.ServiceId is Guid serviceId)
        {
            where += " AND json_extract_string(data,'$.ServiceId') = $serviceId";
            bind.Add(("serviceId", serviceId.ToString()));
        }
        if (query.EnvironmentId is Guid envId)
        {
            where += " AND json_extract_string(data,'$.EnvironmentId') = $envId";
            bind.Add(("envId", envId.ToString()));
        }
        if (query.VersionId is Guid verId)
        {
            where += " AND json_extract_string(data,'$.VersionId') = $verId";
            bind.Add(("verId", verId.ToString()));
        }
        if (query.MinSeverityNumber is int min)
        {
            where += " AND CAST(json_extract_string(data,'$.SeverityNumber') AS INTEGER) >= $minSev";
            bind.Add(("minSev", min));
        }
        if (query.TraceId is { Length: > 0 } traceId)
        {
            where += " AND json_extract_string(data,'$.TraceId') = $traceId";
            bind.Add(("traceId", traceId));
        }
        if (query.Category is { Length: > 0 } category)
        {
            where += " AND json_extract_string(data,'$.Attributes.\"log.category\"') = $category";
            bind.Add(("category", category));
        }
        if (query.SessionId is { Length: > 0 } sessionId)
        {
            where += " AND json_extract_string(data,'$.Attributes.\"tamp.session.id\"') = $sessionId";
            bind.Add(("sessionId", sessionId));
        }
        if (query.Search is { Length: > 0 } search)
        {
            // Case-insensitive substring over the body. The text is literal (TOBS-124): contains() has no wildcards,
            // so a '%', '_' or '\' in it matches only itself, as on the Postgres floor (Marten escapes its LIKE
            // pattern) and on ClickHouse (positionCaseInsensitiveUTF8).
            where += " AND contains(lower(json_extract_string(data,'$.Body')), lower($search))";
            bind.Add(("search", search));
        }
        return where;
    }

    public async Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default)
    {
        const string match = "json_extract_string(data,'$.Fingerprint') = $match";
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;
        var span = await LatestOccurrence(conn, _spans, "StartUnixNano", "span", projectId, match, fingerprint, ct);
        var log = await LatestOccurrence(conn, _logs, "TimeUnixNano", "log", projectId, match, fingerprint, ct);
        if (span is null) return log;
        if (log is null) return span;
        return span.AtUnixNano >= log.AtUnixNano ? span : log;
    }

    public async Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default)
    {
        // Latest error occurrence (has a fingerprint) carrying this session id.
        const string match = "json_extract_string(data,'$.Attributes.\"tamp.session.id\"') = $match"
                           + " AND " + HasIssueFingerprint;
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;
        var span = await LatestOccurrence(conn, _spans, "StartUnixNano", "span", projectId, match, sessionId, ct);
        var log = await LatestOccurrence(conn, _logs, "TimeUnixNano", "log", projectId, match, sessionId, ct);
        if (span is null) return log;
        if (log is null) return span;
        return span.AtUnixNano >= log.AtUnixNano ? span : log;
    }

    public async Task<IReadOnlyList<IssueOccurrence>> GetOccurrencesBySessionAsync(
        Guid projectId, string sessionId, int limit = 100, CancellationToken ct = default)
    {
        var take = limit <= 0 ? 100 : Math.Min(limit, 1000);
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;
        var found = new List<IssueOccurrence>();
        foreach (var (table, timeField, source) in new[] { (_spans, "StartUnixNano", "span"), (_logs, "TimeUnixNano", "log") })
        {
            var sql = $@"
SELECT json_extract_string(data,'$.TraceId') AS trace_id,
       json_extract_string(data,'$.SpanId') AS span_id,
       json_extract_string(data,'$.ServiceId') AS service_id,
       json_extract_string(data,'$.Fingerprint') AS fingerprint,
       CAST(json_extract_string(data,'$.{timeField}') AS BIGINT) AS at_nano
FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND json_extract_string(data,'$.Attributes.""tamp.session.id""') = $session
  AND {HasIssueFingerprint}
ORDER BY at_nano ASC LIMIT {take}";
            await using var cmd = Command(conn, sql, [("projectId", projectId.ToString()), ("session", sessionId)]);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                found.Add(new IssueOccurrence(
                    source,
                    Convert.ToInt64(reader["at_nano"]),
                    reader["trace_id"] as string,
                    reader["span_id"] as string,
                    sessionId,
                    Guid.Parse((string)reader["service_id"]),
                    reader["fingerprint"] as string));
        }
        return found.OrderBy(o => o.AtUnixNano).Take(take).ToList();
    }

    public async Task<IReadOnlyDictionary<string, int>?> GetSessionIssueCountsAsync(
        Guid projectId, IReadOnlyCollection<string> sessionIds, CancellationToken ct = default)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (sessionIds.Count == 0)
            return counts;

        // Distinct fingerprints per session, natively over both signals. The ids are bound, never inlined.
        var bind = new List<(string, object)> { ("projectId", projectId.ToString()) };
        var names = new List<string>();
        foreach (var id in sessionIds)
        {
            var name = $"s{names.Count}";
            names.Add("$" + name);
            bind.Add((name, id));
        }
        var inList = string.Join(", ", names);
        string Leg(string table) => $@"
SELECT json_extract_string(data,'$.Attributes.""tamp.session.id""') AS sid,
       json_extract_string(data,'$.Fingerprint') AS fp
FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND {HasIssueFingerprint}
  AND json_extract_string(data,'$.Attributes.""tamp.session.id""') IN ({inList})";
        var sql = $"SELECT sid, count(DISTINCT fp) AS n FROM ({Leg(_spans)} UNION ALL {Leg(_logs)}) GROUP BY sid";

        await using var lease = await OpenAsync(ct);
        await using var cmd = Command(lease.Conn, sql, bind.ToArray());
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            counts[(string)reader["sid"]] = Convert.ToInt32(reader["n"]);
        return counts;
    }

    public async Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default)
    {
        // Narrowed by the spans' own Environment and Version, as the rollup tiers' rollup is keyed (TOBS-161).
        var fold = new SeriesFold(query.Window, buckets);
        var (where, spanBind) = SpanWhere(query, onGrid: true);
        var bind = spanBind.Append(("width", (object)fold.WidthNano)).Append(("lastBucket", (object)(long)(fold.Buckets - 1))).ToArray();
        // Volume, errors and the latency histogram per output bucket, keyed by rollup bucket so they match the rollup the
        // other tiers read (TOBS-143). The p95 is the rollup's estimate over the same histogram and maximum (TOBS-159),
        // so it agrees with the other tiers to the nanosecond rather than being a different, exact statistic. Folded by
        // the fold every tier shares (TOBS-165), each row being the spans of one output bucket in one histogram band.
        var sql = $@"
SELECT b, {HistogramBucketSql("d")} AS h, count(*) AS c, count(*) FILTER (WHERE err) AS e, max(d) AS mx FROM (
    SELECT {Bucket("StartUnixNano")} AS b, {SpanDuration} AS d, {SpanIsError} AS err
    FROM {_spans} WHERE {where}
) GROUP BY b, h";
        await using (var lease = await OpenAsync(ct))
            await ReadAsync(lease.Conn, sql, bind, r => fold.AddBand(Convert.ToInt32(r["b"]), Convert.ToInt32(r["h"]),
                Convert.ToInt64(r["c"]), Convert.ToInt64(r["e"]), Convert.ToInt64(r["mx"])), ct);
        return fold.Series();
    }

    public async Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default)
    {
        // The floor's operation rollup, as the top operations read it (TOBS-172): per (operation, rollup bucket) rows
        // folded by the fold every tier shares (TOBS-165), so the sparkline p95s and the overall p95 are the rollup's
        // estimate (TOBS-159) and the top operations are picked in the order every tier shares.
        var fold = new OperationSeriesFold(query.Window, buckets);
        await ReadOperationRollupAsync(query, "operation, bucket_start, count, error_count, lat_hist", latMax: true, r =>
            fold.Add((string)r["operation"], Convert.ToInt64(r["bucket_start"]), Convert.ToInt64(r["count"]),
                Convert.ToInt64(r["error_count"]), Histogram(r["lat_hist"]), Convert.ToInt64(r["lat_max"])), ct);
        return fold.Top(limit);
    }

    // A rollup latency histogram (a Postgres bigint[]) as the attach hands it over.
    private static long[] Histogram(object value) => value switch
    {
        long[] longs => longs,
        System.Collections.IEnumerable items => items.Cast<object>().Select(o => Convert.ToInt64(o)).ToArray(),
        _ => [],
    };

    // A span's duration as the rollup records it: negative durations count as 0 (RollupAccumulator).
    private const string SpanDuration = "greatest(CAST(json_extract_string(data,'$.DurationNano') AS BIGINT), 0)";

    private const string SpanIsError = "CAST(json_extract_string(data,'$.StatusCode') AS INTEGER) = 2";

    // The LatencyHistogram bucket a non-negative duration lands in (LatencyHistogram.Bucketize), as the number of
    // bucket floors 1..31 it reaches: exact integer comparisons, where a log2 in floating point could round across a
    // band edge.
    private static string HistogramBucketSql(string duration) =>
        "(" + string.Join(" + ", Enumerable.Range(1, LatencyHistogram.Buckets - 1)
            .Select(i => $"CAST({duration} >= {LatencyHistogram.BucketFloorNano(i)} AS INTEGER)")) + ")";

    // Metric reads reduce in C# with MetricReadings, the definition the Marten floor uses too (TOBS-155), so instances
    // and attribute sets combine identically on both tiers (TOBS-158: each row carries the series it belongs to, built
    // by MetricReadings.SeriesKey from the environment, instance and attributes). Only the rows the reduction uses are
    // handed over (TOBS-163): each series' newest points, per bucket for the series read, every point tied at that
    // instant kept (rank, not arg_max, so a redelivery still averages and the kinds of a tie still decide). Value is read
    // as text and parsed invariantly, which also reads the "NaN", "Infinity" and "-Infinity" strings a non-finite point
    // is stored as (TOBS-149) back to the same doubles the Marten reads return. The filter bar's Environment and Version
    // (TOBS-141) narrow the rows before they are ranked, as on the floor.
    // The selection runs inside Postgres (postgres_query, TOBS-187): the project, window and filters, and the rank of each
    // series' newest points, in the same SQL the floor runs (MartenObservabilityStore.LatestMetricQuery and
    // MetricSeriesQuery), so Postgres reads one project's points through the floor's (project, time) index (TOBS-167)
    // and hands DuckDB only the selected rows. Read through the attach instead, every predicate was a JSON expression the
    // attach does not push into Postgres (it pushes plain column comparisons only), so each read copied the whole metric
    // table into DuckDB to narrow it here.
    public async Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) =>
        MetricReadings.Latest(await LatestMetricPointsAsync(projectId, window, environmentId, versionId, ct));

    public async Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) =>
        MetricReadings.Series(
            await MetricSeriesPointsAsync(projectId, name, window, buckets, serviceId, environmentId, versionId, ct), window, buckets);

    /// <summary>The rows <see cref="GetLatestMetricsAsync"/> reduces: per metric name and series, the points at its newest
    /// instant in the window, so at most one row per series unless an export was stored twice.</summary>
    internal async Task<List<StoredMetricPoint>> LatestMetricPointsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        var points = new List<StoredMetricPoint>();
        await ReadMetricRowsAsync(LatestMetricRemoteSql(projectId, window, environmentId, versionId), r =>
            points.Add(new StoredMetricPoint(
                (string)r["name"], Guid.Parse((string)r["svc"]), ParseDouble(r["val"]), Convert.ToInt64(r["t"]),
                r["kind"] as string, SeriesKey(r))), ct);
        return points;
    }

    /// <summary>The rows <see cref="GetMetricSeriesAsync"/> reduces: per series, the finite points at its newest finite
    /// instant in each bucket and in the staleness interval before the window (bucket -1), so at most series times
    /// (buckets + 1) rows unless an export was stored twice. A non-finite value is stored as a JSON string (TOBS-149),
    /// every finite one as a number, and a series skips non-finite points, so they are left out before ranking.</summary>
    internal async Task<List<StoredMetricPoint>> MetricSeriesPointsAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        var points = new List<StoredMetricPoint>();
        await ReadMetricRowsAsync(MetricSeriesRemoteSql(projectId, name, window, buckets, serviceId, environmentId, versionId), r =>
            points.Add(new StoredMetricPoint(
                name, Guid.Parse((string)r["svc"]), ParseDouble(r["val"]), Convert.ToInt64(r["t"]), r["kind"] as string,
                SeriesKey(r))), ct);
        return points;
    }

    // The metric table in Postgres, and the time and series of a row as the floor's metric reads write them. The time is
    // the expression the (project, time) index is built over, beside the project (PgProject).
    private string PgMetricTable => $"{schema}.mt_doc_ingestedmetric";
    private const string PgMetricTime = "CAST(data ->> 'TimeUnixNano' as bigint)";
    private const string PgMetricSeries = "data ->> 'ServiceId', data ->> 'EnvironmentId', data ->> 'InstanceId', data -> 'Attributes'";

    /// <summary>
    /// The selection of <see cref="LatestMetricPointsAsync"/> as Postgres runs it (TOBS-187): the floor's latest-metrics
    /// query (MartenObservabilityStore.LatestMetricQuery) with its values written into the text, since postgres_query
    /// takes no parameters. Every value is a Guid or a number formatted here from a typed one. Exposed for the index test.
    /// </summary>
    internal string LatestMetricRemoteSql(Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null) =>
        $"SELECT data::text AS data FROM ("
        + $"SELECT data, rank() OVER (PARTITION BY data ->> 'Name', {PgMetricSeries} ORDER BY {PgMetricTime} DESC) AS r"
        + $" FROM {PgMetricTable}"
        + $" WHERE {PgProject} = '{projectId:D}'::uuid AND {PgMetricTime} >= {PgBigint(window.StartUnixNano)}"
        + $" AND {PgMetricTime} < {PgBigint(window.EndUnixNano)}{PgMetricScope(environmentId, versionId)}"
        + ") latest WHERE r = 1";

    /// <summary>
    /// The selection of <see cref="MetricSeriesPointsAsync"/> as Postgres runs it (TOBS-187): the floor's series query
    /// (MartenObservabilityStore.MetricSeriesQuery), from the staleness interval before the window so a series live at
    /// its start counts in the first buckets, with its values written into the text. The metric name is caller text and
    /// goes hex-encoded (<see cref="PgText"/>); everything else is a Guid or a number. Exposed for the index test.
    /// </summary>
    internal string MetricSeriesRemoteSql(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null)
    {
        var (count, width) = MetricReadings.Bucketing(window, buckets);
        var start = PgBigint(window.StartUnixNano);
        var bucket = $"CASE WHEN {PgMetricTime} < {start} THEN -1"
                   + $" ELSE LEAST(({PgMetricTime} - {start}) / {PgBigint(width)}, {PgBigint((long)count - 1)}) END";
        var service = serviceId is Guid svc ? $" AND {PgUuid("ServiceId")} = '{svc:D}'::uuid" : "";
        return $"SELECT data::text AS data FROM ("
             + $"SELECT data, rank() OVER (PARTITION BY {PgMetricSeries}, {bucket} ORDER BY {PgMetricTime} DESC) AS r"
             + $" FROM {PgMetricTable}"
             + $" WHERE {PgProject} = '{projectId:D}'::uuid AND data ->> 'Name' = {PgText(name)}"
             + $" AND {PgMetricTime} >= {PgBigint(window.StartUnixNano - MetricReadings.StalenessNano)}"
             + $" AND {PgMetricTime} < {PgBigint(window.EndUnixNano)} AND jsonb_typeof(data -> 'Value') = 'number'"
             + $"{service}{PgMetricScope(environmentId, versionId)}"
             + ") latest WHERE r = 1";
    }

    // The Environment / Version narrowing of a metric read (TOBS-141), as the floor writes it (MetricScopeSql): text
    // compared with the stored ids. No index on the metric table is built over either member, so the comparison only has
    // to select the same rows; the service filter, which the ServiceId index serves, compares as uuid like the floor's.
    private static string PgMetricScope(Guid? environmentId, Guid? versionId) =>
        (environmentId is Guid env ? $" AND data ->> 'EnvironmentId' = '{env:D}'" : "")
        + (versionId is Guid ver ? $" AND data ->> 'VersionId' = '{ver:D}'" : "");

    // Run a metric selection in Postgres and hand each selected row to `row`, its columns read out of the document here.
    // Value is read as text and parsed invariantly (ParseDouble). A metric table Marten has not created yet (no metric
    // stored) reads as no rows, as on the floor; an unreachable Postgres throws. postgres_query asks Postgres itself, so
    // the attached catalog's cache (TOBS-59, TOBS-85) plays no part and is never refreshed here.
    private async Task ReadMetricRowsAsync(string remoteSql, Action<DbDataReader> row, CancellationToken ct)
    {
        var sql = $@"
SELECT json_extract_string(data,'$.Name') AS name,
       json_extract_string(data,'$.ServiceId') AS svc,
       json_extract_string(data,'$.Value') AS val,
       CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) AS t,
       json_extract_string(data,'$.Kind') AS kind,
       {SeriesColumns}
FROM postgres_query('pg', '{remoteSql.Replace("'", "''")}')";
        await using var lease = await OpenAsync(ct);
        try
        {
            await using var cmd = Command(lease.Conn, sql, []);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                row(reader);
        }
        catch (DuckDBException ex) when (ex.Message.Contains("does not exist", StringComparison.Ordinal))
        {
            // No metric has been stored yet (Marten creates the table on first write): no rows, as on the floor.
        }
    }

    // The columns a metric row's series is built from (TOBS-158), read back by SeriesKey.
    private const string SeriesColumns =
        "json_extract_string(data,'$.EnvironmentId') AS env, json_extract_string(data,'$.InstanceId') AS inst, "
        + "CAST(json_extract(data,'$.Attributes') AS VARCHAR) AS attrs";

    private static string SeriesKey(IDataRecord r) => MetricReadings.SeriesKey(
        r["env"] as string, r["inst"] as string,
        r["attrs"] is string { Length: > 0 } attrs
            ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(attrs)
            : null);

    /// <summary>
    /// The instance-wide ingest-health history (TOBS-33) from the Postgres signal rollup, read through the attach and
    /// reduced in DuckDB per (output bucket, signal), then folded with <see cref="IngestHealthFolder"/> exactly as the
    /// Postgres floor folds it. Volume adds the backfill twin (TOBS-74); the raw-bucket wait comes from the live rollup
    /// only, since a backfill has no wait to report. Null, as on the floor, when there is no rollup to read yet: the
    /// table or its wait columns do not exist. A missing twin alone reads the live rollup (TOBS-79).
    /// </summary>
    public async Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default)
    {
        var folder = new IngestHealthFolder(window, buckets);
        (string, object)[] bind = [("start", window.StartUnixNano), ("end", window.EndUnixNano), ("width", folder.WidthNano)];
        const string InWindow = "bucket_start >= $start AND bucket_start < $end";

        // The wait histogram summed element-wise per output bucket; rows written before it was measured are NULL.
        var admitSql = $@"
SELECT b, i, CAST(sum(v) AS BIGINT) AS total FROM (
    SELECT (bucket_start - $start) // $width AS b, unnest(admit_hist) AS v, generate_subscripts(admit_hist, 1) AS i
    FROM {_signalRollup} WHERE {InWindow} AND admit_hist IS NOT NULL
) GROUP BY b, i";
        string CountsSql(bool withBackfill) => $@"
SELECT (bucket_start - $start) // $width AS b, signal,
       CAST(sum(event_count) AS BIGINT) AS c, CAST(sum(error_count) AS BIGINT) AS e,
       CAST(sum(bytes) AS BIGINT) AS bt, CAST(max(admit_max) AS BIGINT) AS am
FROM (
    SELECT bucket_start, signal, event_count, error_count, bytes, admit_max FROM {_signalRollup} WHERE {InWindow}"
            + (!withBackfill ? "" : $@"
    UNION ALL
    SELECT bucket_start, signal, event_count, error_count, bytes, admit_max FROM {_signalRollupBackfill} WHERE {InWindow}")
            + @"
) GROUP BY b, signal";

        var admit = new Dictionary<long, SortedDictionary<long, long>>();
        var counts = new List<(long B, string Signal, long Count, long Errors, long Bytes, long AdmitMax)>();
        await using (var lease = await OpenAsync(ct))
        {
            var read = await TryReadRollupAsync(lease.Conn, admitSql, bind, r =>
            {
                var b = Convert.ToInt64(r["b"]);
                if (!admit.TryGetValue(b, out var slots)) admit[b] = slots = [];
                slots[Convert.ToInt64(r["i"])] = Convert.ToInt64(r["total"]);
            }, ct);
            if (read != RollupRead.Ok)
                return null;

            void Count(DbDataReader r) => counts.Add((Convert.ToInt64(r["b"]), (string)r["signal"],
                Convert.ToInt64(r["c"]), Convert.ToInt64(r["e"]), Convert.ToInt64(r["bt"]), Convert.ToInt64(r["am"])));
            read = await TryReadRollupAsync(lease.Conn, CountsSql(withBackfill: true), bind, Count, ct);
            if (read == RollupRead.MissingTable)
                read = await TryReadRollupAsync(lease.Conn, CountsSql(withBackfill: false), bind, Count, ct);
            if (read != RollupRead.Ok)
                return null;
        }

        foreach (var (b, signal, count, errors, bytes, admitMax) in counts)
        {
            // The wait histogram is per output bucket, not per signal: hand it over once per bucket.
            admit.Remove(b, out var slots);
            folder.Add(signal, window.StartUnixNano + b * folder.WidthNano, count, errors, bytes, slots?.Values.ToArray(), admitMax);
        }
        return folder.Build();
    }

    private enum RollupRead { Ok, MissingTable, MissingColumn }

    // A rollup read through the attach, reporting what was missing rather than reading it as empty: the ingest-health
    // history answers "no rollup yet" (null) where document reads answer "no rows". A table or column created after the
    // attach is invisible to the cached catalog (TOBS-59), so a miss refreshes it once and retries. A table is first
    // asked of Postgres directly, so one that does not exist leaves the cache alone (TOBS-85). Binding fails before
    // any row is produced, so the retry never double-counts.
    private async Task<RollupRead> TryReadRollupAsync(
        DuckDBConnection conn, string sql, (string Name, object Value)[] bind, Action<DbDataReader> row, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using var cmd = Command(conn, sql, bind);
            DbDataReader reader;
            try
            {
                reader = await cmd.ExecuteReaderAsync(ct);
            }
            catch (DuckDBException ex) when (IsMissingTable(ex))
            {
                if (attempt > 0 || (MissingTableName(ex) is { } table && !await ExistsInPostgresAsync(conn, table, ct)))
                    return RollupRead.MissingTable;
                await RefreshCatalogAsync(conn, ct);
                continue;
            }
            catch (DuckDBException ex) when (IsMissingColumn(ex))
            {
                if (attempt > 0)
                    return RollupRead.MissingColumn;
                await RefreshCatalogAsync(conn, ct);
                continue;
            }
            await using (reader)
                while (await reader.ReadAsync(ct))
                    row(reader);
            return RollupRead.Ok;
        }
    }

    // "Binder Error: Referenced column "admit_hist" not found in FROM clause!" (matched on the message, as for tables).
    private static bool IsMissingColumn(DuckDBException ex) =>
        ex.Message.Contains("Binder Error: Referenced column", StringComparison.Ordinal)
        && ex.Message.Contains("not found", StringComparison.Ordinal);

    private static double ParseDouble(object value) =>
        value is DBNull or null ? 0 : double.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;

    public async Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(
        Guid projectId, TimeWindow window, int buckets, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        buckets = Math.Clamp(buckets, 1, 500);
        var (dims, dimsBind) = DimensionWhere(environmentId, versionId);
        var width = Math.Max(1, (window.EndUnixNano - window.StartUnixNano) / buckets);
        var byFp = new Dictionary<string, long[]>();
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;

        // Occurrences keyed by rollup bucket, as the other tiers' issue rollup is (TOBS-143).
        async Task Bucketize(string table, string timeField)
        {
            var sql = $@"
SELECT json_extract_string(data,'$.Fingerprint') AS fp,
       {Bucket(timeField)} AS b,
       count(*) AS c
FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND {HasIssueFingerprint}
  AND {GridStart(timeField)} >= $start
  AND {GridStart(timeField)} < $end{dims}
GROUP BY fp, b";
            await ReadAsync(conn, sql,
                [("projectId", projectId.ToString()), ("start", window.StartUnixNano), ("end", window.EndUnixNano), ("width", width),
                 ("lastBucket", (long)(buckets - 1)), ("grid", RollupBucketNanos), .. dimsBind], r =>
                {
                    var fp = (string)r["fp"];
                    if (!byFp.TryGetValue(fp, out var arr)) byFp[fp] = arr = new long[buckets];
                    arr[Math.Clamp(Convert.ToInt32(r["b"]), 0, buckets - 1)] += Convert.ToInt64(r["c"]);
                }, ct);
        }

        await Bucketize(_spans, "StartUnixNano");
        await Bucketize(_logs, "TimeUnixNano");

        var sessions = (await SessionsInWindowAsync(conn, projectId, window, environmentId, versionId, ct))
            .GroupBy(k => k.Fp, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(k => k.Sid).Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);
        return byFp.Select(kv => new IssueSeries(kv.Key, kv.Value, sessions.GetValueOrDefault(kv.Key))).ToList();
    }

    /// <summary>Distinct sessions across every Issue (TOBS-140): the (fingerprint, service, session) set that
    /// <see cref="GetIssueSeriesAsync"/> counts per fingerprint, with each session counted once.</summary>
    public async Task<long?> GetIssueSessionCountAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        return (await SessionsInWindowAsync(lease.Conn, projectId, window, environmentId, versionId, ct))
            .Select(k => k.Sid).Distinct(StringComparer.Ordinal).LongCount();
    }

    /// <summary>The (fingerprint, service, session) triples whose LAST occurrence (spans and logs together) falls in
    /// the window: the windowing of the Postgres provider's session dedup set. Only the occurrences in the Environment
    /// and Version, when given, are seen (TOBS-161), as the rollup tiers' session set is keyed by them.</summary>
    private async Task<List<(string Fp, string Svc, string Sid)>> SessionsInWindowAsync(
        DuckDBConnection conn, Guid projectId, TimeWindow window, Guid? environmentId, Guid? versionId, CancellationToken ct)
    {
        var (dims, dimsBind) = DimensionWhere(environmentId, versionId);
        var lastSeen = new Dictionary<(string Fp, string Svc, string Sid), long>();

        async Task LastSeen(string table, string timeField)
        {
            var sql = $@"
SELECT json_extract_string(data,'$.Fingerprint') AS fp,
       json_extract_string(data,'$.ServiceId') AS svc,
       json_extract_string(data,'$.Attributes.""tamp.session.id""') AS sid,
       max({ChartTime(timeField)}) AS last_seen
FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND {HasIssueFingerprint}
  AND json_extract_string(data,'$.Attributes.""tamp.session.id""') <> ''{dims}
GROUP BY fp, svc, sid";
            await ReadAsync(conn, sql, [("projectId", projectId.ToString()), .. dimsBind], r =>
            {
                var key = ((string)r["fp"], (string)r["svc"], (string)r["sid"]);
                var t = Convert.ToInt64(r["last_seen"]);
                if (!lastSeen.TryGetValue(key, out var prev) || t > prev) lastSeen[key] = t;
            }, ct);
        }

        await LastSeen(_spans, "StartUnixNano");
        await LastSeen(_logs, "TimeUnixNano");
        return lastSeen
            .Where(kv => kv.Value >= window.StartUnixNano && kv.Value < window.EndUnixNano)
            .Select(kv => kv.Key)
            .ToList();
    }

    public async Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default)
    {
        const string match = "json_extract_string(data,'$.TraceId') = $match"
                           + " AND " + HasIssueFingerprint;
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;
        var span = await LatestOccurrence(conn, _spans, "StartUnixNano", "span", projectId, match, traceId, ct);
        var log = await LatestOccurrence(conn, _logs, "TimeUnixNano", "log", projectId, match, traceId, ct);
        if (span is null) return log;
        if (log is null) return span;
        return span.AtUnixNano >= log.AtUnixNano ? span : log;
    }

    public async Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;
        var span = await LatestException(conn, _spans, "StartUnixNano", projectId, fingerprint, ct);
        var log = await LatestException(conn, _logs, "TimeUnixNano", projectId, fingerprint, ct);
        if (span is null) return log?.Detail;
        if (log is null) return span?.Detail;
        return span.Value.At >= log.Value.At ? span.Value.Detail : log.Value.Detail;
    }

    // The Environment and Version narrowing of a raw issue read (TOBS-161), for the rollup tiers' keyed issue rollup.
    private static (string Where, (string, object)[] Bind) DimensionWhere(Guid? environmentId, Guid? versionId)
    {
        var where = "";
        var bind = new List<(string, object)>();
        if (environmentId is Guid env)
        {
            where += " AND json_extract_string(data,'$.EnvironmentId') = $envId";
            bind.Add(("envId", env.ToString()));
        }
        if (versionId is Guid ver)
        {
            where += " AND json_extract_string(data,'$.VersionId') = $verId";
            bind.Add(("verId", ver.ToString()));
        }
        return (where, bind.ToArray());
    }

    public async Task<IReadOnlyDictionary<string, long>> GetEnvironmentFingerprintCountsAsync(
        Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default)
    {
        var counts = new EnvironmentFingerprintCounts();
        if (environmentIds.Count == 0)
            return counts;
        var envs = environmentIds.Distinct().ToList();
        var inList = string.Join(", ", envs.Select((_, i) => $"$env{i}"));
        var bind = envs.Select((e, i) => ($"env{i}", (object)e.ToString()))
            .Prepend(("projectId", projectId.ToString()))
            .ToArray();
        await using var lease = await OpenAsync(ct);
        // One read per signal, so a table not written yet reads as no rows without hiding the other (ReadAsync).
        foreach (var table in new[] { _spans, _logs })
        {
            var sql = $@"
SELECT json_extract_string(data,'$.Fingerprint') AS fp, count(*) AS c FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND json_extract_string(data,'$.EnvironmentId') IN ({inList})
  AND {HasIssueFingerprint}
GROUP BY fp";
            await ReadAsync(lease.Conn, sql, bind, r => counts.Tally((string)r["fp"], Convert.ToInt64(r["c"])), ct);
        }
        return counts;
    }

    public async Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(
        Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default)
    {
        var sql = $@"
SELECT env, count(*) AS c FROM (
    SELECT json_extract_string(data,'$.EnvironmentId') AS env FROM {_spans}
    WHERE json_extract_string(data,'$.ProjectId') = $projectId
      AND json_extract_string(data,'$.Fingerprint') = $fingerprint
      AND CAST(json_extract_string(data,'$.StartUnixNano') AS BIGINT) >= $start
      AND CAST(json_extract_string(data,'$.StartUnixNano') AS BIGINT) < $end
    UNION ALL
    SELECT json_extract_string(data,'$.EnvironmentId') AS env FROM {_logs}
    WHERE json_extract_string(data,'$.ProjectId') = $projectId
      AND json_extract_string(data,'$.Fingerprint') = $fingerprint
      AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) >= $start
      AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) < $end
) GROUP BY env";
        await using var lease = await OpenAsync(ct);
        var result = new List<EnvironmentCount>();
        long unassigned = 0;
        // Through ReadAsync (TOBS-59/60): a table created after attach is picked up, and one not written yet reads
        // as no rows instead of failing the endpoint.
        await ReadAsync(lease.Conn, sql,
        [
            ("projectId", projectId.ToString()), ("fingerprint", fingerprint),
            ("start", window.StartUnixNano), ("end", window.EndUnixNano),
        ], r =>
        {
            var n = Convert.ToInt64(r["c"]);
            if (r["env"] is string s && Guid.TryParse(s, out var env))
                result.Add(new EnvironmentCount(env, n));
            else
                unassigned += n;
        }, ct);
        if (unassigned > 0)
            result.Add(new EnvironmentCount(null, unassigned));
        return result.OrderByDescending(c => c.Count).ThenBy(c => c.EnvironmentId is null).ThenBy(c => c.EnvironmentId).ToList();
    }

    public async Task<IReadOnlyList<string>?> GetExceptionStacktracesAsync(Guid projectId, Guid versionId, int limit = 200, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 1000);
        await using var lease = await OpenAsync(ct);
        var sql = $@"
SELECT estack FROM (
  SELECT json_extract_string(data,'$.Attributes.""exception.stacktrace""') AS estack,
         CAST(json_extract_string(data,'$.StartUnixNano') AS BIGINT) AS at_nano
  FROM {_spans}
  WHERE json_extract_string(data,'$.ProjectId') = $projectId AND json_extract_string(data,'$.VersionId') = $versionId
  UNION ALL
  SELECT json_extract_string(data,'$.Attributes.""exception.stacktrace""') AS estack,
         CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) AS at_nano
  FROM {_logs}
  WHERE json_extract_string(data,'$.ProjectId') = $projectId AND json_extract_string(data,'$.VersionId') = $versionId
) t
WHERE estack IS NOT NULL AND trim(estack) <> ''
GROUP BY estack
ORDER BY max(at_nano) DESC
LIMIT {limit}";
        var stacks = new List<string>();
        await ReadAsync(lease.Conn, sql, [("projectId", projectId.ToString()), ("versionId", versionId.ToString())],
            r => stacks.Add((string)r["estack"]), ct);
        return stacks;
    }

    private async Task<(ExceptionDetail Detail, long At)?> LatestException(
        DuckDBConnection conn, string table, string timeField, Guid projectId, string fingerprint, CancellationToken ct)
    {
        var sql = $@"
SELECT json_extract_string(data,'$.Attributes.""exception.type""') AS etype,
       json_extract_string(data,'$.Attributes.""exception.message""') AS emsg,
       json_extract_string(data,'$.Attributes.""exception.stacktrace""') AS estack,
       json_extract_string(data,'$.ServiceId') AS service_id,
       json_extract_string(data,'$.VersionId') AS version_id,
       CAST(json_extract_string(data,'$.{timeField}') AS BIGINT) AS at_nano
FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND json_extract_string(data,'$.Fingerprint') = $fingerprint
ORDER BY at_nano DESC LIMIT 1";
        (ExceptionDetail Detail, long At)? found = null;
        await ReadAsync(conn, sql, [("projectId", projectId.ToString()), ("fingerprint", fingerprint)], r =>
            found = (new ExceptionDetail(
                    r["etype"] as string, r["emsg"] as string, r["estack"] as string,
                    ParseGuid(r["service_id"] as string), ParseGuid(r["version_id"] as string)),
                Convert.ToInt64(r["at_nano"])), ct);
        return found;
    }

    private static Guid? ParseGuid(string? value) => Guid.TryParse(value, out var g) ? g : null;

    private async Task<IssueOccurrence?> LatestOccurrence(
        DuckDBConnection conn, string table, string timeField, string source, Guid projectId, string matchSql, string matchValue, CancellationToken ct)
    {
        var sql = $@"
SELECT json_extract_string(data,'$.TraceId') AS trace_id,
       json_extract_string(data,'$.SpanId') AS span_id,
       json_extract_string(data,'$.Attributes.""tamp.session.id""') AS session_id,
       json_extract_string(data,'$.ServiceId') AS service_id,
       json_extract_string(data,'$.Fingerprint') AS fingerprint,
       CAST(json_extract_string(data,'$.{timeField}') AS BIGINT) AS at_nano
FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND {matchSql}
ORDER BY at_nano DESC LIMIT 1";
        IssueOccurrence? found = null;
        await ReadAsync(conn, sql, [("projectId", projectId.ToString()), ("match", matchValue)], reader =>
            found = new IssueOccurrence(
                source,
                Convert.ToInt64(reader["at_nano"]),
                reader["trace_id"] as string,
                reader["span_id"] as string,
                reader["session_id"] as string,
                Guid.Parse((string)reader["service_id"]),
                reader["fingerprint"] as string), ct);
        return found;
    }

    // An occurrence belongs to an issue only when its fingerprint is non-empty: the admit path's rollup skips null
    // and empty fingerprints, so the Postgres floor never sees them as issues (TOBS-76). "<> ''" is NULL, and so
    // false, for a missing fingerprint too.
    private const string HasIssueFingerprint = "json_extract_string(data,'$.Fingerprint') <> ''";

    // The bucket a row falls in: floor((g - start) / width) where g is the start of the row's rollup bucket (the
    // grid the other tiers' rollup is keyed by, TOBS-143), clamped to the last bucket so rows past the final
    // even-width boundary fold into it before aggregation. Same rule as the
    // Postgres provider's BucketIndex over its rollup rows. DuckDB's "/" is float division and CAST rounds to
    // nearest, so the integer "//" is required: "/" pushed every row in the upper half of a bucket into the next one
    // (TOBS-58). Binds $grid.
    private string Bucket(string timeField) => $"least(({GridStart(timeField)} - $start) // $width, $lastBucket)";

    // The start of the rollup bucket a row's chart time falls in, t - t % $grid, exactly as the evaluator's
    // accumulator computes it (RollupGrid.BucketOf over ClockSkewTolerance.ChartTime): DuckDB's integer "%" truncates
    // toward zero, as C#'s does.
    private string GridStart(string timeField)
    {
        var t = ChartTime(timeField);
        return $"({t} - {t} % $grid)";
    }

    // A row's chart time (TOBS-156): exactly ClockSkewTolerance.ChartTime over the event time in timeField and the
    // stored ReceivedAt, the time the rollup buckets the row at. The received time is truncated to milliseconds as the
    // evaluator truncates it: the fraction is cut to three digits in the text, so the parse never rounds, and the
    // epoch (a double of whole milliseconds here) is rounded back to an exact integer. A missing received time reads
    // as 0, which charts at the event time, as it does in C#.
    private string ChartTime(string timeField)
    {
        var at = $"CAST(json_extract_string(data,'$.{timeField}') AS BIGINT)";
        const string received = "coalesce(CAST(round(epoch(CAST(regexp_replace(json_extract_string(data,'$.ReceivedAt'), "
            + @"'(\.[0-9]{3})[0-9]+', '\1') AS TIMESTAMPTZ)) * 1000) AS BIGINT) * 1000000, 0)";
        return $"(CASE WHEN {received} <= 0 OR ({at} >= {received} - {_clockSkew.PastNano} AND {at} <= {received} + {_clockSkew.FutureNano}) "
            + $"THEN {at} ELSE {received} END)";
    }

    // The nearest-rank percentile (NearestRank, TOBS-143) of an ascending-sorted list of `count` values: the element at
    // 1-based rank (p * count + 99) // 100, integer arithmetic exactly as NearestRank.Rank computes it. NULL for none.
    private static string NearestRankSql(string sortedList, string count, int percent) =>
        $"{sortedList}[({percent} * {count} + 99) // 100]";

    // The span scope: project, window and optional service. onGrid windows by the rollup bucket of the row's chart time
    // rather than its exact start, for the reads the other tiers serve from the rollup (TOBS-143, TOBS-156); it binds
    // $grid.
    private (string Where, (string Name, object Value)[] Bind) SpanWhere(SpanQuery query, bool onGrid = false)
    {
        var time = onGrid ? GridStart("StartUnixNano") : "CAST(json_extract_string(data,'$.StartUnixNano') AS BIGINT)";
        var where = "json_extract_string(data,'$.ProjectId') = $projectId"
                  + $" AND {time} >= $start"
                  + $" AND {time} < $end";
        var bind = new List<(string, object)>
        {
            ("projectId", query.ProjectId.ToString()),
            ("start", query.Window.StartUnixNano),
            ("end", query.Window.EndUnixNano),
        };
        if (onGrid)
            bind.Add(("grid", RollupBucketNanos));
        if (query.ServiceId is Guid serviceId)
        {
            where += " AND json_extract_string(data,'$.ServiceId') = $serviceId";
            bind.Add(("serviceId", serviceId.ToString()));
        }
        if (query.EnvironmentId is Guid envId)
        {
            where += " AND json_extract_string(data,'$.EnvironmentId') = $envId";
            bind.Add(("envId", envId.ToString()));
        }
        if (query.VersionId is Guid verId)
        {
            where += " AND json_extract_string(data,'$.VersionId') = $verId";
            bind.Add(("verId", verId.ToString()));
        }
        return (where, bind.ToArray());
    }

    // Acquire the shared connection under the gate, (re)building it if absent or broken. The returned lease
    // releases the gate on dispose; it never closes the shared connection.
    private async Task<Lease> OpenAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_shared is null || _shared.State != ConnectionState.Open)
            {
                _shared?.Dispose();
                _shared = null;
                _shared = await CreateAsync(ct);
            }
            return new Lease(_gate, _shared);
        }
        catch
        {
            _gate.Release();
            throw;
        }
    }

    private async Task<DuckDBConnection> CreateAsync(CancellationToken ct)
    {
        var conn = ConnectionFactory();
        try
        {
            await conn.OpenAsync(ct);
            foreach (var stmt in new[]
            {
                "INSTALL postgres;",
                "LOAD postgres;",
                $"ATTACH '{_attach}' AS pg (TYPE postgres, READ_ONLY);",
            })
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = stmt;
                await cmd.ExecuteNonQueryAsync(ct);
            }
            return conn;
        }
        catch
        {
            // A failed open or attach (Postgres unreachable) must not leak the half-opened in-process database.
            conn.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _shared?.Dispose();
        _gate.Dispose();
    }

    // Run a read, handing each row to `row`. The postgres extension caches the attached catalog for the life of the
    // connection, so a table Marten creates after the long-lived connection attached (fresh install: first metric,
    // span or log write) stays invisible until a restart. On a missing-table error, refresh the attached catalog and
    // retry once (TOBS-59). Binding fails before any row is produced, so the retry never double-counts. A table that
    // is still missing after the refresh genuinely does not exist yet and reads as no rows, as on the Postgres
    // provider, where Marten creates a document table on first query and the rollup reads tolerate 42P01 (TOBS-60).
    private async Task ReadAsync(
        DuckDBConnection conn, string sql, (string Name, object Value)[] bind, Action<DbDataReader> row, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using var cmd = Command(conn, sql, bind);
            DbDataReader reader;
            try
            {
                reader = await cmd.ExecuteReaderAsync(ct);
            }
            catch (DuckDBException ex) when (IsMissingTable(ex))
            {
                // TOBS-85: a table that never exists (no metrics sent) must not clear the cached schema of every
                // table on every read. Ask Postgres directly whether the table exists now (one catalog lookup that
                // leaves the cache alone) and refresh only when it does, so a table created after the attach is
                // still seen on the very next read (TOBS-59).
                if (attempt > 0)
                    return;
                if (MissingTableName(ex) is { } table && !await ExistsInPostgresAsync(conn, table, ct))
                    return;
                await RefreshCatalogAsync(conn, ct);
                continue;
            }
            await using (reader)
                while (await reader.ReadAsync(ct))
                    row(reader);
            return;
        }
    }

    /// <summary>Number of catalog refreshes (pg_clear_cache) issued. Test seam.</summary>
    internal int CatalogRefreshCount => Volatile.Read(ref _refreshes);

    private int _refreshes;

    // Whether the document schema holds a table of this name right now, asked of Postgres itself through the attached
    // database, which bypasses the extension's cached catalog. The name comes from DuckDB's error about our own SQL
    // and is checked to be a plain identifier before it is spliced into the remote query.
    private async Task<bool> ExistsInPostgresAsync(DuckDBConnection conn, string table, CancellationToken ct)
    {
        if (!PlainIdentifier(table) || !PlainIdentifier(schema))
            return true;
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT * FROM postgres_query('pg', 'SELECT to_regclass(''{schema}.{table}'') IS NOT NULL AS present')";
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    // A plain character check rather than a regex: no backtracking, so no timeout to configure (S6444).
    internal static bool PlainIdentifier(string s) => s.Length > 0 && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    // "Catalog Error: Table with name mt_doc_ingestedmetric does not exist!" -> "mt_doc_ingestedmetric". Falls back
    // to null when the shape differs (a missing schema, say), which takes the plain refresh path.
    internal static string? MissingTableName(DuckDBException ex)
    {
        const string marker = "Table with name ";
        var i = ex.Message.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0)
            return null;
        var rest = ex.Message[(i + marker.Length)..];
        var end = rest.IndexOf(' ');
        return end < 0 ? rest : rest[..end];
    }

    // Matched on the message: DuckDB.NET reports this error's ErrorType as Invalid rather than Catalog. Covers both a
    // missing table and a missing schema (a database Marten has not written to at all).
    private static bool IsMissingTable(DuckDBException ex) =>
        ex.Message.Contains("Catalog Error: Table with name", StringComparison.Ordinal)
        && ex.Message.Contains("does not exist", StringComparison.Ordinal);

    // Drop the postgres extension's cached schema of every attached database; the next query reloads it.
    private async Task RefreshCatalogAsync(DuckDBConnection conn, CancellationToken ct)
    {
        Interlocked.Increment(ref _refreshes);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "CALL pg_clear_cache();";
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static DuckDBCommand Command(DuckDBConnection conn, string sql, (string Name, object Value)[] bind)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in bind)
            cmd.Parameters.Add(new DuckDBParameter(name, value));
        return cmd;
    }

    private static double Dbl(object value) => value is DBNull ? 0 : Convert.ToDouble(value);

    // Parse the span Attributes JSON object (string values) back into a dictionary; tolerant of nulls/non-strings.
    private static Dictionary<string, string> ParseAttrs(string? json)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json)) return dict;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var p in doc.RootElement.EnumerateObject())
                    dict[p.Name] = p.Value.ValueKind == System.Text.Json.JsonValueKind.String
                        ? p.Value.GetString() ?? "" : p.Value.ToString();
        }
        catch
        {
            // malformed attributes blob: skip
        }
        return dict;
    }

    /// <summary>Convert an Npgsql-style connection string to a libpq string for DuckDB's postgres ATTACH.</summary>
    private static string ToLibpq(string npgsql)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in npgsql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = part.IndexOf('=');
            if (i > 0)
                map[part[..i].Trim()] = part[(i + 1)..].Trim();
        }
        string Get(params string[] keys) => keys.Select(k => map.TryGetValue(k, out var v) ? v : null).FirstOrDefault(v => v is not null) ?? "";
        return $"host={Get("Host", "Server")} port={Get("Port")} dbname={Get("Database")} user={Get("Username", "User ID", "UserId")} password={Get("Password")}";
    }
}
