using System.Data.Common;
using ClickHouse.Client;
using ClickHouse.Client.ADO;
using ClickHouse.Client.Utility;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.ClickHouse;

/// <summary>
/// The ClickHouse translator for <see cref="IObservabilityStore"/> (ADR 0006). The same capability
/// intents as the Postgres provider, but the analytical reductions are pushed DOWN into ClickHouse as
/// native nearest-rank percentiles and <c>GROUP BY</c> rather than reduced in-process. This is the concrete payoff
/// of a capability-based interface over shared SQL: the columnar engine does what it is good at.
/// <para>Not everything lives on this tier (ADR 0005). The tiered sink keeps metric points in Postgres, the system of
/// record, and the raw-bucket wait the ingest-health history needs exists only in the Postgres signal rollup, so
/// those reads are answered by <paramref name="systemOfRecord"/> (the Postgres floor's store) rather than from an
/// empty ClickHouse table (TOBS-135).</para>
/// <para>Reads the rollup serves are windowed by chart time (TOBS-156): <paramref name="clockSkew"/> is the tolerance
/// the evaluator bucketed the rollup with (null: the default), and the one read here answered from raw rows instead
/// (top operations) keys on the same chart time.</para>
/// </summary>
public sealed class ClickHouseObservabilityStore(
    string connectionString, IObservabilityStore systemOfRecord, ClockSkewTolerance? clockSkew = null) : IObservabilityStore
{
    private readonly IObservabilityStore _systemOfRecord = systemOfRecord ?? throw new ArgumentNullException(nameof(systemOfRecord));
    private readonly ClockSkewTolerance _clockSkew = clockSkew ?? ClockSkewTolerance.Default;
    private string SpanChartTime => ClickHouseSchema.ChartTimeSql("start_unix_nano", _clockSkew);

    // Metric points are written to Postgres only (CompositeTieredEventSink strips them from the telemetry batch), so a
    // non-finite point reads exactly as on the floor: as reported in the latest read, skipped in a series (TOBS-149).
    public Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) =>
        _systemOfRecord.GetLatestMetricsAsync(projectId, window, environmentId, versionId, ct);

    public Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) =>
        _systemOfRecord.GetMetricSeriesAsync(projectId, name, window, buckets, serviceId, environmentId, versionId, ct);

    // The ClickHouse signal rollup carries counts and latency, but not the raw-bucket wait; the instance-wide history
    // is the Postgres rollup's, which the evaluator maintains whatever the telemetry tier.
    public Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default) =>
        _systemOfRecord.GetIngestHealthSeriesAsync(window, buckets, ct);

    /// <summary>For each operation with error occurrences in the window, the fingerprint it hit most often (TOBS-32),
    /// grouped here per (operation, fingerprint) over the span table; the top-per-operation pick is shared with the
    /// other tiers. An empty fingerprint belongs to no Issue (TOBS-76), and <c>!= ''</c> is false for NULL too.</summary>
    public async Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default)
    {
        var where = SpanWhere(query, out var hasService);
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT name, assumeNotNull(fingerprint) AS fp, count() AS c
FROM {ClickHouseSchema.SpansTable} WHERE {where} AND {HasIssueFingerprint}
GROUP BY name, fp";
        BindSpanParams(cmd, query, hasService);
        var rows = new List<(string, string, long)>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            rows.Add(((string)reader["name"], (string)reader["fp"], Convert.ToInt64(reader["c"])));
        return OperationIssue.TopPerOperation(rows);
    }

    /// <summary>Every error occurrence (span or log carrying an Issue fingerprint) tied to the session, oldest first,
    /// at most <paramref name="limit"/> (TOBS-30). Each signal is bounded on its own and the two are merged spans
    /// first on a tie, exactly as the Postgres floor merges them.</summary>
    public async Task<IReadOnlyList<IssueOccurrence>> GetOccurrencesBySessionAsync(
        Guid projectId, string sessionId, int limit = 100, CancellationToken ct = default)
    {
        var take = limit <= 0 ? 100 : Math.Min(limit, 1000);
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        var spans = await SessionOccurrencesAsync(conn, "span", projectId, sessionId, take, ct);
        var logs = await SessionOccurrencesAsync(conn, "log", projectId, sessionId, take, ct);
        return spans.Concat(logs).OrderBy(o => o.AtUnixNano).Take(take).ToList();
    }

    private static async Task<List<IssueOccurrence>> SessionOccurrencesAsync(
        ClickHouseConnection conn, string source, Guid projectId, string sessionId, int take, CancellationToken ct)
    {
        var (table, time) = source == "span"
            ? (ClickHouseSchema.SpansTable, "start_unix_nano")
            : (ClickHouseSchema.LogsTable, "time_unix_nano");
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT {time} AS at_nano, CAST(trace_id AS Nullable(String)) AS trace_id, CAST(span_id AS Nullable(String)) AS span_id,
       service_id, fingerprint
FROM {table}
WHERE project_id = {{projectId:UUID}} AND {HasIssueFingerprint} AND {SessionExpr} = {{sessionId:String}}
ORDER BY at_nano ASC LIMIT {{limit:UInt32}}";
        cmd.AddParameter("projectId", "UUID", projectId);
        cmd.AddParameter("sessionId", "String", sessionId);
        cmd.AddParameter("limit", "UInt32", take);
        var found = new List<IssueOccurrence>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            found.Add(new IssueOccurrence(
                source,
                Convert.ToInt64(reader["at_nano"]),
                NullableString(reader, "trace_id"),
                NullableString(reader, "span_id"),
                sessionId,
                (Guid)reader["service_id"],
                NullableString(reader, "fingerprint")));
        return found;
    }

    /// <summary>For each session, the number of distinct Issues it hit (TOBS-30), from the issue-session set this
    /// tier's rollup keeps (the same set behind the per-issue session counts) and its backfill twin. Null when the
    /// set does not exist yet: the count is unknown, not zero, as on the Postgres floor.</summary>
    public async Task<IReadOnlyDictionary<string, int>?> GetSessionIssueCountsAsync(
        Guid projectId, IReadOnlyCollection<string> sessionIds, CancellationToken ct = default)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (sessionIds.Count == 0)
            return counts;

        const string Where = "project_id = {projectId:UUID} AND has({ids:Array(String)}, session_id)";
        string Sql(bool withBackfill) => $@"
SELECT session_id, uniqExact(fingerprint) AS n
FROM (
    SELECT session_id, fingerprint FROM {ClickHouseRollupSchema.SessionTable} WHERE {Where}"
            + (!withBackfill ? "" : $@"
    UNION ALL
    SELECT session_id, fingerprint FROM {ClickHouseRollupSchema.Backfill(ClickHouseRollupSchema.SessionTable)} WHERE {Where}")
            + @"
)
GROUP BY session_id";
        void Bind(ClickHouseCommand cmd)
        {
            cmd.AddParameter("projectId", "UUID", projectId);
            cmd.AddParameter("ids", "Array(String)", sessionIds.ToArray());
        }
        void OnRow(DbDataReader reader) => counts[(string)reader["session_id"]] = Convert.ToInt32(reader["n"]);

        try
        {
            await ReadRollupOnceAsync(Sql(true), Bind, OnRow, ct);
        }
        catch (ClickHouseServerException ex) when (ex.ErrorCode == UnknownTable)
        {
            // The twin is missing (TOBS-79): count from the live set alone; if that is missing too, the count is unknown.
            try { await ReadRollupOnceAsync(Sql(false), Bind, OnRow, ct); }
            catch (ClickHouseServerException ex2) when (ex2.ErrorCode == UnknownTable) { return null; }
        }
        return counts;
    }
    public async Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default)
    {
        // Nearest-rank (TOBS-143), the definition every tier shares, over the window's sorted durations.
        var where = SpanWhere(query, out var hasService);
        var sql = $@"
SELECT c, e, {NearestRankSql("s", "c", 50)} AS p50, {NearestRankSql("s", "c", 95)} AS p95, {NearestRankSql("s", "c", 99)} AS p99
FROM (
    SELECT count() AS c, countIf(status_code = 2) AS e, arraySort(groupArray(duration_nano)) AS s
    FROM {ClickHouseSchema.SpansTable} WHERE {where}
)";

        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = sql;
        BindSpanParams(cmd, query, hasService);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return new LatencyPercentiles(0, 0, 0, 0);

        var count = Convert.ToInt64(reader["c"]);
        if (count == 0)
            return new LatencyPercentiles(0, 0, 0, 0);

        return new LatencyPercentiles(count, Dbl(reader["p50"]), Dbl(reader["p95"]), Dbl(reader["p99"]), Convert.ToInt64(reader["e"]));
    }

    public async Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default)
    {
        // Read from the spans here, but the Postgres floor serves it from its rollup, which has no environment or
        // version dimension (TOBS-141): every tier refuses the same query rather than disagree.
        query.RequireUnscoped(nameof(GetTopOperationsAsync));
        // The floor serves this from its operation rollup, which buckets each span by chart time (TOBS-156) and can only
        // resolve that to the rollup grid, so the raw rows are windowed by the rollup bucket their chart time falls in,
        // as DuckDB does (TOBS-159): on a window whose ends fall inside a minute, both count the same spans.
        var where = SpanWhere(query, out var hasService, GridStartSql(SpanChartTime)) + " AND " + ClickHouseSchema.ReceivedBoundSql;
        var top = Math.Clamp(limit, 1, 10_000);
        var sql = $@"
SELECT name, count() AS c, countIf(status_code = 2) AS e
FROM {ClickHouseSchema.SpansTable} WHERE {where}
GROUP BY name ORDER BY c DESC, name ASC LIMIT {{limit:UInt32}}";

        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.AddParameter("limit", "UInt32", top);
        BindSpanParams(cmd, query, hasService);
        // A chart time whose bucket starts before the window end can lie up to a bucket past it.
        var (rfrom, rto) = ClickHouseSchema.ReceivedBound(query.Window.StartUnixNano,
            query.Window.EndUnixNano > long.MaxValue - RollupGrid.BucketNanos ? long.MaxValue : query.Window.EndUnixNano + RollupGrid.BucketNanos,
            _clockSkew);
        cmd.AddParameter("rfrom", "Int64", rfrom);
        cmd.AddParameter("rto", "Int64", rto);

        var result = new List<OperationStat>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            result.Add(new OperationStat((string)reader["name"], Convert.ToInt64(reader["c"]), Convert.ToInt64(reader["e"])));
        return result;
    }

    public async Task<TraceView> GetTraceAsync(Guid projectId, string traceId, CancellationToken ct = default)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);

        var spans = new List<IngestedSpan>();
        await using (var cmd = (ClickHouseCommand)conn.CreateCommand())
        {
            // The order every tier uses (TOBS-143): start, span id, then the document id as its canonical text (a
            // ClickHouse UUID does not sort as its text does, a Postgres uuid does).
            cmd.CommandText = $@"
SELECT id, project_id, service_id, environment_id, version_id, trace_id, span_id, parent_span_id, name, kind,
       start_unix_nano, end_unix_nano, duration_nano, status_code, status_message, instance_id, attributes, fingerprint,
       receipt_id, received_at
FROM {ClickHouseSchema.SpansTable} WHERE project_id = {{projectId:UUID}} AND trace_id = {{traceId:String}}
ORDER BY start_unix_nano, span_id, toString(id)";
            cmd.AddParameter("projectId", "UUID", projectId);
            cmd.AddParameter("traceId", "String", traceId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                spans.Add(MapSpan(reader));
        }

        var logs = new List<IngestedLog>();
        await using (var cmd = (ClickHouseCommand)conn.CreateCommand())
        {
            cmd.CommandText = $@"
SELECT id, project_id, service_id, environment_id, version_id, time_unix_nano, severity_number, severity_text, body,
       trace_id, span_id, instance_id, attributes, fingerprint, receipt_id, received_at
FROM {ClickHouseSchema.LogsTable} WHERE project_id = {{projectId:UUID}} AND trace_id = {{traceId:String}}
ORDER BY time_unix_nano, toString(id)";
            cmd.AddParameter("projectId", "UUID", projectId);
            cmd.AddParameter("traceId", "String", traceId);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                logs.Add(MapLog(reader));
        }

        return new TraceView(spans, logs);
    }

    public async Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        var where = "project_id = {projectId:UUID} AND time_unix_nano >= {start:Int64} AND time_unix_nano < {end:Int64}"
            + NarrowLogs(cmd, query);
        if (query.Before is { } before)
        {
            // Keyset on (time, id) (TOBS-150): strictly before the last row served, the id compared as text like the
            // order. The plain time bound keeps the primary key's time range tight.
            where += " AND time_unix_nano <= {before:Int64}"
                + " AND (time_unix_nano < {before:Int64} OR toString(id) < {beforeId:String})";
            cmd.AddParameter("before", "Int64", before.TimeUnixNano);
            cmd.AddParameter("beforeId", "String", before.Id.ToString());
        }

        var logs = new List<IngestedLog>();
        var order = query.Ascending ? "ASC" : "DESC";
        // Ties on time break on the document id as text, the same way on every tier (TOBS-143).
        cmd.CommandText = $@"
SELECT {LogColumns}
FROM {ClickHouseSchema.LogsTable} WHERE {where}
ORDER BY time_unix_nano {order}, toString(id) {order} LIMIT {{limit:UInt32}}";
        // Bound rather than interpolated. The value was already safe -- an int from a
        // clamped request -- but binding it leaves no interpolated caller-derived value in
        // the SQL text at all, which is what csharpsquid:S2077 actually asks for.
        cmd.AddParameter("limit", "UInt32", LogLimit(query.Limit));
        cmd.AddParameter("projectId", "UUID", query.ProjectId);
        cmd.AddParameter("start", "Int64", query.Window.StartUnixNano);
        cmd.AddParameter("end", "Int64", query.Window.EndUnixNano);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            logs.Add(MapLog(reader));
        return logs;
    }

    public async Task<LogTailPage> TailLogsAsync(LogTailQuery query, CancellationToken ct = default)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        // Received order (TOBS-150): the key is received_at in whole microseconds, then the id as text. The plain bound
        // on received_at is what the minmax skip index prunes parts and granules by; the key comparison is exact.
        cmd.CommandText = $@"
SELECT {LogColumns}, toUnixTimestamp64Micro(received_at) AS received_us
FROM {ClickHouseSchema.LogsTable}
WHERE project_id = {{projectId:UUID}} AND received_at >= fromUnixTimestamp64Micro({{after:Int64}})
  AND (toUnixTimestamp64Micro(received_at) > {{after:Int64}} OR toString(id) > {{afterId:String}}){NarrowLogs(cmd, query.Filters)}
ORDER BY received_us ASC, toString(id) ASC LIMIT {{limit:UInt32}}";
        cmd.AddParameter("projectId", "UUID", query.ProjectId);
        cmd.AddParameter("after", "Int64", query.After.ReceivedUnixMicros);
        cmd.AddParameter("afterId", "String", query.After.Id.ToString());
        cmd.AddParameter("limit", "UInt32", LogLimit(query.Limit));
        var logs = new List<IngestedLog>();
        LogReceipt? last = null;
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var log = MapLog(reader);
            logs.Add(log);
            last = new LogReceipt(Convert.ToInt64(reader["received_us"]), log.Id);
        }
        return new LogTailPage(logs, last);
    }

    private const string LogColumns = @"id, project_id, service_id, environment_id, version_id, time_unix_nano, severity_number,
       severity_text, body, trace_id, span_id, instance_id, attributes, fingerprint, receipt_id, received_at";

    private static int LogLimit(int limit) => limit <= 0 ? 200 : Math.Clamp(limit, 1, 10_000);

    // The explorer's narrowing filters as a WHERE suffix, binding each one used. Shared by the window read and the tail.
    private static string NarrowLogs(ClickHouseCommand cmd, LogQuery query)
    {
        var where = "";
        if (query.ServiceId is not null)
        {
            where += " AND service_id = {serviceId:UUID}";
            cmd.AddParameter("serviceId", "UUID", query.ServiceId.Value);
        }
        if (query.EnvironmentId is not null)
        {
            where += " AND environment_id = {envId:UUID}";
            cmd.AddParameter("envId", "UUID", query.EnvironmentId.Value);
        }
        if (query.VersionId is not null)
        {
            where += " AND version_id = {verId:UUID}";
            cmd.AddParameter("verId", "UUID", query.VersionId.Value);
        }
        if (query.MinSeverityNumber is not null)
        {
            where += " AND severity_number >= {minSev:Int32}";
            cmd.AddParameter("minSev", "Int32", query.MinSeverityNumber.Value);
        }
        if (!string.IsNullOrEmpty(query.TraceId))
        {
            where += " AND trace_id = {traceId:String}";
            cmd.AddParameter("traceId", "String", query.TraceId);
        }
        if (!string.IsNullOrEmpty(query.Category))
        {
            where += " AND JSONExtractString(attributes, 'log.category') = {category:String}";
            cmd.AddParameter("category", "String", query.Category);
        }
        if (!string.IsNullOrEmpty(query.SessionId))
        {
            where += " AND JSONExtractString(attributes, 'tamp.session.id') = {sessionId:String}";
            cmd.AddParameter("sessionId", "String", query.SessionId);
        }
        if (!string.IsNullOrEmpty(query.Search))
        {
            // A literal substring (TOBS-124): no LIKE pattern, so '%', '_' and '\' match only themselves.
            where += " AND positionCaseInsensitiveUTF8(body, {search:String}) > 0";
            cmd.AddParameter("search", "String", query.Search);
        }
        return where;
    }

    // The Issue correlation walk (ADR 0014) over the fingerprint column (TOBS-35). Each lookup takes the newest
    // matching span and the newest matching log in one round trip and keeps the later of the two; on a tie the
    // span wins ('span' sorts after 'log'), matching the Postgres and DuckDB providers. The session and trace anchors
    // only take occurrences of an Issue, a non-empty fingerprint, as the other tiers do (TOBS-143).

    public Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default) =>
        LatestOccurrenceAsync(projectId, "fingerprint = {match:String}", fingerprint, ct);

    public Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
        LatestOccurrenceAsync(projectId, $"{HasIssueFingerprint} AND {SessionExpr} = {{match:String}}", sessionId, ct);

    public Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) =>
        LatestOccurrenceAsync(projectId, $"{HasIssueFingerprint} AND trace_id = {{match:String}}", traceId, ct);

    // Series reads are served from the materialized rollup (TOBS-25 stage 5, ClickHouseRollupSchema). Each query
    // re-aggregates by (key, rollup bucket) because merges are eventual, then the dense 60s rollup buckets are
    // folded into the requested output buckets in process, with p95 derived from the summed latency histogram.
    // That fold is the Postgres floor's, line for line, so the two tiers answer the same input identically.
    // Each read also adds the rollup's backfill twin (TOBS-66): history folded from pre-rollup telemetry.

    public async Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default)
    {
        query.RequireUnscoped(nameof(GetSpanSeriesAsync)); // the rollup has no environment or version (TOBS-141)
        buckets = Math.Clamp(buckets, 1, 500);
        var width = BucketWidth(query.Window, buckets);
        var counts = new long[buckets];
        var errors = new long[buckets];
        var bytes = new long[buckets];
        var lat = NewHistograms(buckets);
        var max = new long[buckets];

        var where = $"{RollupWhere(query.ServiceId is not null)} AND signal = 'span'";
        string Sql(string latMax, bool withBackfill) => $@"
SELECT bucket_start, sum(event_count) AS c, sum(error_count) AS e, sum(bytes) AS b, sumForEachMerge(lat_hist) AS lat,
       {latMax} AS mx
FROM {ClickHouseRollupSchema.SignalTable} WHERE {where} GROUP BY bucket_start"
            + (!withBackfill ? "" : $@"
UNION ALL
SELECT bucket_start, sum(event_count) AS c, sum(error_count) AS e, sum(bytes) AS b, sumForEach(lat_hist) AS lat,
       {latMax} AS mx
FROM {ClickHouseRollupSchema.Backfill(ClickHouseRollupSchema.SignalTable)} WHERE {where} GROUP BY bucket_start");
        await ReadLatencyRollupAsync(Sql, cmd => BindRollupScope(cmd, query.ProjectId, query.Window, query.ServiceId), reader =>
        {
            var b = BucketIndex(Convert.ToInt64(reader["bucket_start"]), query.Window.StartUnixNano, width, buckets);
            counts[b] += Convert.ToInt64(reader["c"]);
            errors[b] += Convert.ToInt64(reader["e"]);
            bytes[b] += Convert.ToInt64(reader["b"]);
            LatencyHistogram.AddInto(lat[b], Histogram(reader["lat"]));
            max[b] = Math.Max(max[b], Convert.ToInt64(reader["mx"]));
        }, ct);

        var list = new List<SeriesBucket>(buckets);
        for (var i = 0; i < buckets; i++)
            list.Add(new SeriesBucket(
                query.Window.StartUnixNano + (long)i * width, counts[i], errors[i],
                (long)LatencyHistogram.Percentile(lat[i], 0.95, max[i]), bytes[i]));
        return list;
    }

    public async Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default)
    {
        query.RequireUnscoped(nameof(GetOperationSeriesAsync)); // the rollup has no environment or version (TOBS-141)
        buckets = Math.Clamp(buckets, 1, 500);
        var width = BucketWidth(query.Window, buckets);
        limit = limit <= 0 ? 10 : limit;
        var byOp = new Dictionary<string, OperationAgg>(StringComparer.Ordinal);

        var where = RollupWhere(query.ServiceId is not null);
        string Sql(string latMax, bool withBackfill) => $@"
SELECT operation, bucket_start, sum(count) AS c, sum(error_count) AS e, sumForEachMerge(lat_hist) AS lat, {latMax} AS mx
FROM {ClickHouseRollupSchema.OperationTable} WHERE {where} GROUP BY operation, bucket_start"
            + (!withBackfill ? "" : $@"
UNION ALL
SELECT operation, bucket_start, sum(count) AS c, sum(error_count) AS e, sumForEach(lat_hist) AS lat, {latMax} AS mx
FROM {ClickHouseRollupSchema.Backfill(ClickHouseRollupSchema.OperationTable)} WHERE {where} GROUP BY operation, bucket_start");
        await ReadLatencyRollupAsync(Sql, cmd => BindRollupScope(cmd, query.ProjectId, query.Window, query.ServiceId), reader =>
        {
            var op = (string)reader["operation"];
            if (!byOp.TryGetValue(op, out var agg)) byOp[op] = agg = new OperationAgg(buckets);
            var b = BucketIndex(Convert.ToInt64(reader["bucket_start"]), query.Window.StartUnixNano, width, buckets);
            var count = Convert.ToInt64(reader["c"]);
            agg.Counts[b] += count;
            agg.Errors[b] += Convert.ToInt64(reader["e"]);
            LatencyHistogram.AddInto(agg.Lat[b], Histogram(reader["lat"]));
            agg.Max[b] = Math.Max(agg.Max[b], Convert.ToInt64(reader["mx"]));
            agg.Total += count;
        }, ct);

        return byOp
            .OrderByDescending(kv => kv.Value.Total)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(limit)
            .Select(kv =>
            {
                var all = LatencyHistogram.Empty();
                long allMax = 0;
                var series = new List<SeriesBucket>(buckets);
                long total = 0, errs = 0;
                for (var i = 0; i < buckets; i++)
                {
                    LatencyHistogram.AddInto(all, kv.Value.Lat[i]);
                    allMax = Math.Max(allMax, kv.Value.Max[i]);
                    total += kv.Value.Counts[i];
                    errs += kv.Value.Errors[i];
                    series.Add(new SeriesBucket(
                        query.Window.StartUnixNano + (long)i * width, kv.Value.Counts[i], kv.Value.Errors[i],
                        (long)LatencyHistogram.Percentile(kv.Value.Lat[i], 0.95, kv.Value.Max[i])));
                }
                return new OperationSeries(kv.Key, total, errs, (long)LatencyHistogram.Percentile(all, 0.95, allMax), series);
            })
            .ToList();
    }

    /// <summary>
    /// Per-Issue occurrence series over the window from the issue rollup, plus the distinct-session count from
    /// the issue-session set: a session counts when the LATEST time it hit the Issue (per service) falls inside
    /// the window, the Postgres floor's semantics.
    /// </summary>
    public async Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(Guid projectId, TimeWindow window, int buckets, CancellationToken ct = default)
    {
        buckets = Math.Clamp(buckets, 1, 500);
        var width = BucketWidth(window, buckets);
        var byFp = new Dictionary<string, long[]>(StringComparer.Ordinal);
        var sessions = new Dictionary<string, int>(StringComparer.Ordinal);

        string Occurrences(bool withBackfill) => $@"
SELECT fingerprint, bucket_start, sum(count) AS c
FROM (
    SELECT fingerprint, bucket_start, count FROM {ClickHouseRollupSchema.IssueTable} WHERE {RollupWhere(hasService: false)}"
            + (!withBackfill ? "" : $@"
    UNION ALL
    SELECT fingerprint, bucket_start, count FROM {ClickHouseRollupSchema.Backfill(ClickHouseRollupSchema.IssueTable)} WHERE {RollupWhere(hasService: false)}")
            + @"
)
GROUP BY fingerprint, bucket_start";
        await ReadRollupAsync(Occurrences, cmd => BindRollupScope(cmd, projectId, window, null), reader =>
        {
            var fp = (string)reader["fingerprint"];
            if (!byFp.TryGetValue(fp, out var arr)) byFp[fp] = arr = new long[buckets];
            arr[BucketIndex(Convert.ToInt64(reader["bucket_start"]), window.StartUnixNano, width, buckets)] += Convert.ToInt64(reader["c"]);
        }, ct);

        string DistinctSessions(bool withBackfill) => $@"
SELECT fingerprint, uniqExact(session_id) AS n
FROM (
    SELECT fingerprint, service_id, session_id, max(last_seen_nano) AS last_seen
    FROM (
        SELECT fingerprint, service_id, session_id, last_seen_nano FROM {ClickHouseRollupSchema.SessionTable}
        WHERE project_id = {{projectId:UUID}}"
            + (!withBackfill ? "" : $@"
        UNION ALL
        SELECT fingerprint, service_id, session_id, last_seen_nano FROM {ClickHouseRollupSchema.Backfill(ClickHouseRollupSchema.SessionTable)}
        WHERE project_id = {{projectId:UUID}}")
            + $@"
    )
    GROUP BY fingerprint, service_id, session_id
    HAVING last_seen >= {{start:Int64}} AND last_seen < {{end:Int64}}
)
GROUP BY fingerprint";
        await ReadRollupAsync(DistinctSessions, cmd => BindRollupScope(cmd, projectId, window, null),
            reader => sessions[(string)reader["fingerprint"]] = Convert.ToInt32(reader["n"]), ct);

        return byFp.Select(kv => new IssueSeries(kv.Key, kv.Value, sessions.GetValueOrDefault(kv.Key))).ToList();
    }

    /// <summary>
    /// Distinct sessions across every Issue over the window (TOBS-140), from the issue-session set with the windowing
    /// of <see cref="GetIssueSeriesAsync"/> (a pair counts when its latest hit falls in the window), each session
    /// counted once however many Issues it hit.
    /// </summary>
    public async Task<long?> GetIssueSessionCountAsync(Guid projectId, TimeWindow window, CancellationToken ct = default)
    {
        long count = 0;
        string DistinctSessions(bool withBackfill) => $@"
SELECT uniqExact(session_id) AS n
FROM (
    SELECT fingerprint, service_id, session_id, max(last_seen_nano) AS last_seen
    FROM (
        SELECT fingerprint, service_id, session_id, last_seen_nano FROM {ClickHouseRollupSchema.SessionTable}
        WHERE project_id = {{projectId:UUID}}"
            + (!withBackfill ? "" : $@"
        UNION ALL
        SELECT fingerprint, service_id, session_id, last_seen_nano FROM {ClickHouseRollupSchema.Backfill(ClickHouseRollupSchema.SessionTable)}
        WHERE project_id = {{projectId:UUID}}")
            + @"
    )
    GROUP BY fingerprint, service_id, session_id
    HAVING last_seen >= {start:Int64} AND last_seen < {end:Int64}
)";
        await ReadRollupAsync(DistinctSessions, cmd => BindRollupScope(cmd, projectId, window, null),
            reader => count = Convert.ToInt64(reader["n"]), ct);
        return count;
    }

    private sealed class OperationAgg(int buckets)
    {
        public long[] Counts { get; } = new long[buckets];
        public long[] Errors { get; } = new long[buckets];
        public long[][] Lat { get; } = NewHistograms(buckets);
        public long[] Max { get; } = new long[buckets];
        public long Total { get; set; }
    }

    private static long[][] NewHistograms(int buckets)
    {
        var lat = new long[buckets][];
        for (var i = 0; i < buckets; i++) lat[i] = LatencyHistogram.Empty();
        return lat;
    }

    private static string RollupWhere(bool hasService) =>
        "project_id = {projectId:UUID} AND bucket_start >= {start:Int64} AND bucket_start < {end:Int64}"
        + (hasService ? " AND service_id = {serviceId:UUID}" : "");

    private static void BindRollupScope(ClickHouseCommand cmd, Guid projectId, TimeWindow window, Guid? serviceId)
    {
        BindWindow(cmd, projectId, window);
        if (serviceId is Guid svc)
            cmd.AddParameter("serviceId", "UUID", svc);
    }

    /// <summary>Run a rollup read, handing each row to <paramref name="onRow"/>. A rollup table that does not
    /// exist yet (an API pointed at a tier the evaluator has not ensured) reads as empty, as on Postgres.
    /// <paramref name="sql"/> builds the query with or without the backfill twins (TOBS-66). It is tried with them
    /// first; when a table is missing (TOBS-79: the API upgraded before the evaluator created the twins) it is
    /// retried over the live rollup alone, and only if that is missing too does the read come back empty. Both
    /// failures are raised while the query is planned, before any row reaches <paramref name="onRow"/>.</summary>
    private async Task ReadRollupAsync(Func<bool, string> sql, Action<ClickHouseCommand> bind, Action<DbDataReader> onRow, CancellationToken ct)
    {
        try
        {
            await ReadRollupOnceAsync(sql(true), bind, onRow, ct);
        }
        catch (ClickHouseServerException ex) when (ex.ErrorCode == UnknownTable)
        {
            try
            {
                await ReadRollupOnceAsync(sql(false), bind, onRow, ct);
            }
            catch (ClickHouseServerException ex2) when (ex2.ErrorCode == UnknownTable)
            {
                // Live rollup not created yet either (fresh install): an empty series, not an error.
            }
        }
    }

    private async Task ReadRollupOnceAsync(string sql, Action<ClickHouseCommand> bind, Action<DbDataReader> onRow, CancellationToken ct)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = sql;
        bind(cmd);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            onRow(reader);
    }

    // ClickHouse server error code UNKNOWN_TABLE.
    internal const int UnknownTable = 60;

    // ClickHouse server error code UNKNOWN_IDENTIFIER: a column the table does not have.
    internal const int UnknownIdentifier = 47;

    /// <summary>A latency rollup read that also takes the latency maximum (TOBS-143), <c>max(lat_max)</c>. An API
    /// upgraded before the evaluator's schema ensure added the column (TOBS-79) reads it as 0, "not recorded", which
    /// never clamps a percentile; the missing column is reported while the query is planned, before any row.</summary>
    private async Task ReadLatencyRollupAsync(
        Func<string, bool, string> sql, Action<ClickHouseCommand> bind, Action<DbDataReader> onRow, CancellationToken ct)
    {
        try
        {
            await ReadRollupAsync(withBackfill => sql("max(lat_max)", withBackfill), bind, onRow, ct);
        }
        catch (ClickHouseServerException ex) when (ex.ErrorCode == UnknownIdentifier)
        {
            await ReadRollupAsync(withBackfill => sql("toInt64(0)", withBackfill), bind, onRow, ct);
        }
    }

    /// <summary>A histogram value read back from <c>sumForEachMerge</c> as a long[], whatever array/element type
    /// the driver materialized it as.</summary>
    internal static long[] Histogram(object value) => value switch
    {
        long[] longs => longs,
        System.Collections.IEnumerable items => items.Cast<object>().Select(o => Convert.ToInt64(o)).ToArray(),
        _ => [],
    };

    internal static int BucketIndex(long t, long start, long width, int buckets) =>
        ClampBucket((t - start) / width, buckets);

    /// <summary>The exception.* attributes of the Issue's latest occurrence (TOBS-27), span or log, or null when
    /// the fingerprint has no stored occurrence. Attributes the occurrence does not carry come back null.</summary>
    public async Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT src, at_nano, attributes, service_id, version_id FROM (
    (SELECT 'span' AS src, start_unix_nano AS at_nano, attributes, service_id, version_id FROM {ClickHouseSchema.SpansTable}
     WHERE project_id = {{projectId:UUID}} AND fingerprint = {{fingerprint:String}}
     ORDER BY at_nano DESC LIMIT 1)
    UNION ALL
    (SELECT 'log' AS src, time_unix_nano AS at_nano, attributes, service_id, version_id FROM {ClickHouseSchema.LogsTable}
     WHERE project_id = {{projectId:UUID}} AND fingerprint = {{fingerprint:String}}
     ORDER BY at_nano DESC LIMIT 1)
)
ORDER BY at_nano DESC, src DESC LIMIT 1";
        cmd.AddParameter("projectId", "UUID", projectId);
        cmd.AddParameter("fingerprint", "String", fingerprint);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;
        var attrs = ParseAttributes(NullableString(reader, "attributes"));
        return new ExceptionDetail(
            attrs.GetValueOrDefault("exception.type"),
            attrs.GetValueOrDefault("exception.message"),
            attrs.GetValueOrDefault("exception.stacktrace"),
            (Guid)reader["service_id"],
            (Guid)reader["version_id"]);
    }

    /// <summary>The distinct Issue fingerprints with an error occurrence (span or log) in any of the Environments
    /// (TOBS-141), the same set the Postgres and DuckDB tiers answer. An empty fingerprint belongs to no Issue.</summary>
    public async Task<IReadOnlyList<string>> GetEnvironmentFingerprintsAsync(
        Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default)
    {
        if (environmentIds.Count == 0)
            return [];
        var envs = environmentIds.Distinct().ToList();
        var inList = string.Join(", ", envs.Select((_, i) => $"{{env{i}:UUID}}"));
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT DISTINCT fp FROM (
    SELECT assumeNotNull(fingerprint) AS fp FROM {ClickHouseSchema.SpansTable}
    WHERE project_id = {{projectId:UUID}} AND environment_id IN ({inList}) AND {HasIssueFingerprint}
    UNION ALL
    SELECT assumeNotNull(fingerprint) AS fp FROM {ClickHouseSchema.LogsTable}
    WHERE project_id = {{projectId:UUID}} AND environment_id IN ({inList}) AND {HasIssueFingerprint}
)";
        cmd.AddParameter("projectId", "UUID", projectId);
        for (var i = 0; i < envs.Count; i++)
            cmd.AddParameter($"env{i}", "UUID", envs[i]);
        var fingerprints = new SortedSet<string>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            fingerprints.Add((string)reader["fp"]);
        return fingerprints.ToList();
    }

    /// <summary>Occurrences (error spans + error logs) stamped with the Issue fingerprint over the window, counted
    /// per Environment, largest first, unattributed last on a tie (TOBS-26, TOBS-78). Same semantics as the
    /// Postgres and DuckDB tiers; the fingerprint column and its skip index make this a cheap GROUP BY.</summary>
    public async Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(
        Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT env, count() AS c FROM (
    SELECT environment_id AS env FROM {ClickHouseSchema.SpansTable}
    WHERE project_id = {{projectId:UUID}} AND fingerprint = {{fingerprint:String}}
      AND start_unix_nano >= {{start:Int64}} AND start_unix_nano < {{end:Int64}}
    UNION ALL
    SELECT environment_id AS env FROM {ClickHouseSchema.LogsTable}
    WHERE project_id = {{projectId:UUID}} AND fingerprint = {{fingerprint:String}}
      AND time_unix_nano >= {{start:Int64}} AND time_unix_nano < {{end:Int64}}
) GROUP BY env";
        BindWindow(cmd, projectId, window);
        cmd.AddParameter("fingerprint", "String", fingerprint);
        var result = new List<EnvironmentCount>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var n = Convert.ToInt64(reader["c"]);
            var env = reader["env"];
            result.Add(new EnvironmentCount(env is Guid g ? g : null, n));
        }
        return result.OrderByDescending(c => c.Count).ThenBy(c => c.EnvironmentId is null).ThenBy(c => c.EnvironmentId).ToList();
    }

    /// <summary>The distinct exception stack traces captured on error occurrences (spans and logs) of one release,
    /// most recently seen first, at most <paramref name="limit"/> (TOBS-70). Drives the Symbols page.</summary>
    public async Task<IReadOnlyList<string>?> GetExceptionStacktracesAsync(Guid projectId, Guid versionId, int limit = 200, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 1000);
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT estack FROM (
    SELECT JSONExtractString(attributes, 'exception.stacktrace') AS estack, start_unix_nano AS at_nano
    FROM {ClickHouseSchema.SpansTable}
    WHERE project_id = {{projectId:UUID}} AND version_id = {{versionId:UUID}}
    UNION ALL
    SELECT JSONExtractString(attributes, 'exception.stacktrace') AS estack, time_unix_nano AS at_nano
    FROM {ClickHouseSchema.LogsTable}
    WHERE project_id = {{projectId:UUID}} AND version_id = {{versionId:UUID}}
)
WHERE trim(estack) != ''
GROUP BY estack
ORDER BY max(at_nano) DESC
LIMIT {{limit:UInt32}}";
        cmd.AddParameter("projectId", "UUID", projectId);
        cmd.AddParameter("versionId", "UUID", versionId);
        cmd.AddParameter("limit", "UInt32", limit);
        var stacks = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            stacks.Add((string)reader["estack"]);
        return stacks;
    }

    // The browser-minted session correlation key inside the attributes JSON ('' when absent).
    private const string SessionExpr = "JSONExtractString(attributes, 'tamp.session.id')";

    // An occurrence belongs to an Issue only when its fingerprint is non-empty (TOBS-76); NULL != '' is not true.
    private const string HasIssueFingerprint = "fingerprint != ''";

    private async Task<IssueOccurrence?> LatestOccurrenceAsync(Guid projectId, string match, string value, CancellationToken ct)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT src, at_nano, trace_id, span_id, attributes, service_id, fingerprint FROM (
    (SELECT 'span' AS src, start_unix_nano AS at_nano, CAST(trace_id AS Nullable(String)) AS trace_id,
            CAST(span_id AS Nullable(String)) AS span_id, attributes, service_id, fingerprint
     FROM {ClickHouseSchema.SpansTable} WHERE project_id = {{projectId:UUID}} AND {match}
     ORDER BY at_nano DESC LIMIT 1)
    UNION ALL
    (SELECT 'log' AS src, time_unix_nano AS at_nano, trace_id, span_id, attributes, service_id, fingerprint
     FROM {ClickHouseSchema.LogsTable} WHERE project_id = {{projectId:UUID}} AND {match}
     ORDER BY at_nano DESC LIMIT 1)
)
ORDER BY at_nano DESC, src DESC LIMIT 1";
        cmd.AddParameter("projectId", "UUID", projectId);
        cmd.AddParameter("match", "String", value);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;
        var attrs = ParseAttributes(NullableString(reader, "attributes"));
        return new IssueOccurrence(
            (string)reader["src"],
            Convert.ToInt64(reader["at_nano"]),
            NullableString(reader, "trace_id"),
            NullableString(reader, "span_id"),
            attrs.GetValueOrDefault("tamp.session.id"),
            (Guid)reader["service_id"],
            NullableString(reader, "fingerprint"));
    }

    private static void BindWindow(ClickHouseCommand cmd, Guid projectId, TimeWindow window)
    {
        cmd.AddParameter("projectId", "UUID", projectId);
        cmd.AddParameter("start", "Int64", window.StartUnixNano);
        cmd.AddParameter("end", "Int64", window.EndUnixNano);
    }

    internal static long BucketWidth(TimeWindow w, int buckets) => Math.Max(1, (w.EndUnixNano - w.StartUnixNano) / buckets);

    internal static int ClampBucket(long index, int buckets) => (int)Math.Clamp(index, 0, buckets - 1);

    private static string SpanWhere(SpanQuery query, out bool hasService, string time = "start_unix_nano")
    {
        hasService = query.ServiceId is not null;
        var where = $"project_id = {{projectId:UUID}} AND {time} >= {{start:Int64}} AND {time} < {{end:Int64}}";
        if (hasService)
            where += " AND service_id = {serviceId:UUID}";
        if (query.EnvironmentId is not null)
            where += " AND environment_id = {envId:UUID}";
        if (query.VersionId is not null)
            where += " AND version_id = {verId:UUID}";
        return where;
    }

    // The start of the rollup bucket a time falls in, t - t % width, exactly as the evaluator's accumulator computes it
    // (RollupGrid.BucketOf): ClickHouse's integer % truncates toward zero, as C#'s does.
    private static string GridStartSql(string time) => $"({time} - {time} % {RollupGrid.BucketNanos})";

    private static void BindSpanParams(ClickHouseCommand cmd, SpanQuery query, bool hasService)
    {
        cmd.AddParameter("projectId", "UUID", query.ProjectId);
        cmd.AddParameter("start", "Int64", query.Window.StartUnixNano);
        cmd.AddParameter("end", "Int64", query.Window.EndUnixNano);
        if (hasService)
            cmd.AddParameter("serviceId", "UUID", query.ServiceId!.Value);
        if (query.EnvironmentId is { } env)
            cmd.AddParameter("envId", "UUID", env);
        if (query.VersionId is { } ver)
            cmd.AddParameter("verId", "UUID", ver);
    }

    // The nearest-rank percentile (NearestRank, TOBS-143) of an ascending-sorted array of `count` values: the element at
    // 1-based rank intDiv(p * count + 99, 100), the integer arithmetic of NearestRank.Rank.
    private static string NearestRankSql(string sortedArray, string count, int percent) =>
        $"{sortedArray}[intDiv({percent} * {count} + 99, 100)]";

    private static IngestedSpan MapSpan(DbDataReader r) => new()
    {
        Id = (Guid)r["id"],
        ProjectId = (Guid)r["project_id"],
        ServiceId = (Guid)r["service_id"],
        EnvironmentId = NullableGuid(r, "environment_id"),
        VersionId = (Guid)r["version_id"],
        TraceId = (string)r["trace_id"],
        SpanId = (string)r["span_id"],
        ParentSpanId = NullableString(r, "parent_span_id"),
        Name = (string)r["name"],
        Kind = Convert.ToInt32(r["kind"]),
        StartUnixNano = Convert.ToInt64(r["start_unix_nano"]),
        EndUnixNano = Convert.ToInt64(r["end_unix_nano"]),
        DurationNano = Convert.ToInt64(r["duration_nano"]),
        StatusCode = Convert.ToInt32(r["status_code"]),
        StatusMessage = NullableString(r, "status_message"),
        InstanceId = (string)r["instance_id"],
        Attributes = ParseAttributes(NullableString(r, "attributes")),
        Fingerprint = NullableString(r, "fingerprint"),
        ReceiptId = (string)r["receipt_id"],
        ReceivedAt = new DateTimeOffset(DateTime.SpecifyKind(Convert.ToDateTime(r["received_at"]), DateTimeKind.Utc)),
    };

    private static IngestedLog MapLog(DbDataReader r) => new()
    {
        Id = (Guid)r["id"],
        ProjectId = (Guid)r["project_id"],
        ServiceId = (Guid)r["service_id"],
        EnvironmentId = NullableGuid(r, "environment_id"),
        VersionId = (Guid)r["version_id"],
        TimeUnixNano = Convert.ToInt64(r["time_unix_nano"]),
        SeverityNumber = Convert.ToInt32(r["severity_number"]),
        SeverityText = NullableString(r, "severity_text"),
        Body = NullableString(r, "body"),
        TraceId = NullableString(r, "trace_id"),
        SpanId = NullableString(r, "span_id"),
        InstanceId = (string)r["instance_id"],
        Attributes = ParseAttributes(NullableString(r, "attributes")),
        Fingerprint = NullableString(r, "fingerprint"),
        ReceiptId = (string)r["receipt_id"],
        ReceivedAt = new DateTimeOffset(DateTime.SpecifyKind(Convert.ToDateTime(r["received_at"]), DateTimeKind.Utc)),
    };

    private static double Dbl(object value) => value is DBNull ? 0 : Convert.ToDouble(value);

    private static Guid? NullableGuid(DbDataReader r, string col)
    {
        var o = r[col];
        return o is DBNull ? null : (Guid)o;
    }

    private static string? NullableString(DbDataReader r, string col)
    {
        var o = r[col];
        return o is DBNull ? null : (string)o;
    }

    /// <summary>Parse the stored attributes JSON object (string values) back into a dictionary; tolerant of
    /// null/blank/non-object input and non-string values, so a malformed row never fails the read.</summary>
    internal static Dictionary<string, string> ParseAttributes(string? json)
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
        catch (System.Text.Json.JsonException) { }
        return dict;
    }
}
