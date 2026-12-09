using System.Data.Common;
using ClickHouse.Client.ADO;
using ClickHouse.Client.Utility;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.ClickHouse;

/// <summary>
/// The ClickHouse translator for <see cref="IObservabilityStore"/> (ADR 0006). The same capability
/// intents as the Postgres provider, but the analytical reductions are pushed DOWN into ClickHouse as
/// native <c>quantile</c> and <c>GROUP BY</c> rather than reduced in-process. This is the concrete payoff
/// of a capability-based interface over shared SQL: the columnar engine does what it is good at.
/// </summary>
public sealed class ClickHouseObservabilityStore(string connectionString) : IObservabilityStore
{
    public async Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default)
    {
        var where = SpanWhere(query, out var hasService);
        var sql = $@"
SELECT count() AS c,
       quantileExact(0.5)(duration_nano) AS p50,
       quantileExact(0.95)(duration_nano) AS p95,
       quantileExact(0.99)(duration_nano) AS p99
FROM {ClickHouseSchema.SpansTable} WHERE {where}";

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

        return new LatencyPercentiles(count, Dbl(reader["p50"]), Dbl(reader["p95"]), Dbl(reader["p99"]));
    }

    public async Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default)
    {
        var where = SpanWhere(query, out var hasService);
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
            cmd.CommandText = $@"
SELECT project_id, service_id, environment_id, version_id, trace_id, span_id, parent_span_id, name, kind,
       start_unix_nano, end_unix_nano, duration_nano, status_code, status_message, instance_id, attributes, fingerprint,
       receipt_id, received_at
FROM {ClickHouseSchema.SpansTable} WHERE project_id = {{projectId:UUID}} AND trace_id = {{traceId:String}}";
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
SELECT project_id, service_id, environment_id, version_id, time_unix_nano, severity_number, severity_text, body,
       trace_id, span_id, instance_id, attributes, fingerprint, receipt_id, received_at
FROM {ClickHouseSchema.LogsTable} WHERE project_id = {{projectId:UUID}} AND trace_id = {{traceId:String}}";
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
        var where = "project_id = {projectId:UUID} AND time_unix_nano >= {start:Int64} AND time_unix_nano < {end:Int64}";
        if (query.ServiceId is not null)
            where += " AND service_id = {serviceId:UUID}";
        if (query.EnvironmentId is not null)
            where += " AND environment_id = {envId:UUID}";
        if (query.VersionId is not null)
            where += " AND version_id = {verId:UUID}";
        if (query.MinSeverityNumber is not null)
            where += " AND severity_number >= {minSev:Int32}";
        if (!string.IsNullOrEmpty(query.TraceId))
            where += " AND trace_id = {traceId:String}";
        if (!string.IsNullOrEmpty(query.Category))
            where += " AND JSONExtractString(attributes, 'log.category') = {category:String}";
        if (!string.IsNullOrEmpty(query.SessionId))
            where += " AND JSONExtractString(attributes, 'tamp.session.id') = {sessionId:String}";
        if (!string.IsNullOrEmpty(query.Search))
            where += " AND positionCaseInsensitiveUTF8(body, {search:String}) > 0";
        if (query.BeforeUnixNano is not null)
            where += " AND time_unix_nano < {before:Int64}";
        if (query.AfterUnixNano is not null)
            where += " AND time_unix_nano > {after:Int64}";

        var logs = new List<IngestedLog>();
        var order = query.Ascending ? "ASC" : "DESC";
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT project_id, service_id, environment_id, version_id, time_unix_nano, severity_number, severity_text, body,
       trace_id, span_id, instance_id, attributes, fingerprint, receipt_id, received_at
FROM {ClickHouseSchema.LogsTable} WHERE {where}
ORDER BY time_unix_nano {order} LIMIT {{limit:UInt32}}";
        // Bound rather than interpolated. The value was already safe -- an int from a
        // clamped request -- but binding it leaves no interpolated caller-derived value in
        // the SQL text at all, which is what csharpsquid:S2077 actually asks for.
        cmd.AddParameter("limit", "UInt32", query.Limit <= 0 ? 200 : Math.Clamp(query.Limit, 1, 10_000));
        cmd.AddParameter("projectId", "UUID", query.ProjectId);
        cmd.AddParameter("start", "Int64", query.Window.StartUnixNano);
        cmd.AddParameter("end", "Int64", query.Window.EndUnixNano);
        if (query.ServiceId is not null)
            cmd.AddParameter("serviceId", "UUID", query.ServiceId.Value);
        if (query.EnvironmentId is not null)
            cmd.AddParameter("envId", "UUID", query.EnvironmentId.Value);
        if (query.VersionId is not null)
            cmd.AddParameter("verId", "UUID", query.VersionId.Value);
        if (query.MinSeverityNumber is not null)
            cmd.AddParameter("minSev", "Int32", query.MinSeverityNumber.Value);
        if (!string.IsNullOrEmpty(query.TraceId))
            cmd.AddParameter("traceId", "String", query.TraceId);
        if (!string.IsNullOrEmpty(query.Category))
            cmd.AddParameter("category", "String", query.Category);
        if (!string.IsNullOrEmpty(query.SessionId))
            cmd.AddParameter("sessionId", "String", query.SessionId);
        if (!string.IsNullOrEmpty(query.Search))
            cmd.AddParameter("search", "String", query.Search);
        if (query.BeforeUnixNano is not null)
            cmd.AddParameter("before", "Int64", query.BeforeUnixNano.Value);
        if (query.AfterUnixNano is not null)
            cmd.AddParameter("after", "Int64", query.AfterUnixNano.Value);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            logs.Add(MapLog(reader));
        return logs;
    }

    // The Issue correlation walk (ADR 0014) over the fingerprint column (TOBS-35). Each lookup takes the newest
    // matching span and the newest matching log in one round trip and keeps the later of the two; on a tie the
    // span wins ('span' sorts after 'log'), matching the Postgres and DuckDB providers.

    public Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default) =>
        LatestOccurrenceAsync(projectId, "fingerprint = {match:String}", fingerprint, ct);

    public Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
        LatestOccurrenceAsync(projectId, $"fingerprint IS NOT NULL AND {SessionExpr} = {{match:String}}", sessionId, ct);

    public Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) =>
        LatestOccurrenceAsync(projectId, "fingerprint IS NOT NULL AND trace_id = {match:String}", traceId, ct);

    public Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<SeriesBucket>>([]);

    /// <summary>
    /// Per-Issue occurrence series over the window (TOBS-25 intent, made possible on this tier by the TOBS-35
    /// fingerprint column): spans and logs carrying a fingerprint are bucketed natively, and the distinct-session
    /// count follows the Postgres floor's semantics, i.e. a session counts when the LATEST time it hit the Issue
    /// (per service) falls inside the window.
    /// </summary>
    public async Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(Guid projectId, TimeWindow window, int buckets, CancellationToken ct = default)
    {
        buckets = Math.Clamp(buckets, 1, 500);
        var width = BucketWidth(window, buckets);
        var byFp = new Dictionary<string, long[]>(StringComparer.Ordinal);
        var sessions = new Dictionary<string, int>(StringComparer.Ordinal);

        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);

        await using (var cmd = (ClickHouseCommand)conn.CreateCommand())
        {
            cmd.CommandText = $@"
SELECT fp, intDiv(t - {{start:Int64}}, {{width:Int64}}) AS b, count() AS c
FROM (
    SELECT fingerprint AS fp, start_unix_nano AS t FROM {ClickHouseSchema.SpansTable}
    WHERE project_id = {{projectId:UUID}} AND fingerprint IS NOT NULL
      AND start_unix_nano >= {{start:Int64}} AND start_unix_nano < {{end:Int64}}
    UNION ALL
    SELECT fingerprint AS fp, time_unix_nano AS t FROM {ClickHouseSchema.LogsTable}
    WHERE project_id = {{projectId:UUID}} AND fingerprint IS NOT NULL
      AND time_unix_nano >= {{start:Int64}} AND time_unix_nano < {{end:Int64}}
)
GROUP BY fp, b";
            BindWindow(cmd, projectId, window);
            cmd.AddParameter("width", "Int64", width);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var fp = (string)reader["fp"];
                if (!byFp.TryGetValue(fp, out var arr)) byFp[fp] = arr = new long[buckets];
                arr[ClampBucket(Convert.ToInt64(reader["b"]), buckets)] += Convert.ToInt64(reader["c"]);
            }
        }

        await using (var cmd = (ClickHouseCommand)conn.CreateCommand())
        {
            cmd.CommandText = $@"
SELECT fp, uniqExact(sid) AS n
FROM (
    SELECT service_id, fp, sid, max(t) AS last_seen
    FROM (
        SELECT service_id, fingerprint AS fp, {SessionExpr} AS sid, start_unix_nano AS t FROM {ClickHouseSchema.SpansTable}
        WHERE project_id = {{projectId:UUID}} AND fingerprint IS NOT NULL AND {SessionExpr} != ''
        UNION ALL
        SELECT service_id, fingerprint AS fp, {SessionExpr} AS sid, time_unix_nano AS t FROM {ClickHouseSchema.LogsTable}
        WHERE project_id = {{projectId:UUID}} AND fingerprint IS NOT NULL AND {SessionExpr} != ''
    )
    GROUP BY service_id, fp, sid
    HAVING last_seen >= {{start:Int64}} AND last_seen < {{end:Int64}}
)
GROUP BY fp";
            BindWindow(cmd, projectId, window);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                sessions[(string)reader["fp"]] = Convert.ToInt32(reader["n"]);
        }

        return byFp.Select(kv => new IssueSeries(kv.Key, kv.Value, sessions.GetValueOrDefault(kv.Key))).ToList();
    }

    /// <summary>The exception.* attributes of the Issue's latest occurrence (TOBS-27), span or log, or null when
    /// the fingerprint has no stored occurrence. Attributes the occurrence does not carry come back null.</summary>
    public async Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = (ClickHouseCommand)conn.CreateCommand();
        cmd.CommandText = $@"
SELECT src, at_nano, attributes FROM (
    (SELECT 'span' AS src, start_unix_nano AS at_nano, attributes FROM {ClickHouseSchema.SpansTable}
     WHERE project_id = {{projectId:UUID}} AND fingerprint = {{fingerprint:String}}
     ORDER BY at_nano DESC LIMIT 1)
    UNION ALL
    (SELECT 'log' AS src, time_unix_nano AS at_nano, attributes FROM {ClickHouseSchema.LogsTable}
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
            attrs.GetValueOrDefault("exception.stacktrace"));
    }

    // The browser-minted session correlation key inside the attributes JSON ('' when absent).
    private const string SessionExpr = "JSONExtractString(attributes, 'tamp.session.id')";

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

    private static string SpanWhere(SpanQuery query, out bool hasService)
    {
        hasService = query.ServiceId is not null;
        var where = "project_id = {projectId:UUID} AND start_unix_nano >= {start:Int64} AND start_unix_nano < {end:Int64}";
        return hasService ? where + " AND service_id = {serviceId:UUID}" : where;
    }

    private static void BindSpanParams(ClickHouseCommand cmd, SpanQuery query, bool hasService)
    {
        cmd.AddParameter("projectId", "UUID", query.ProjectId);
        cmd.AddParameter("start", "Int64", query.Window.StartUnixNano);
        cmd.AddParameter("end", "Int64", query.Window.EndUnixNano);
        if (hasService)
            cmd.AddParameter("serviceId", "UUID", query.ServiceId!.Value);
    }

    private static IngestedSpan MapSpan(DbDataReader r) => new()
    {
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
