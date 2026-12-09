using System.Data;
using System.Data.Common;
using DuckDB.NET.Data;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.DuckDb;

/// <summary>
/// The DuckDB on-demand analytical accelerator (ADR 0005 middle tier). Postgres stays the quiet system of
/// record; this provider spins an embedded DuckDB per query, attaches Postgres via DuckDB's postgres
/// extension, runs the heavy columnar aggregation (quantile_cont / GROUP BY) in DuckDB's engine, and goes
/// idle again. Zero standing infra, zero idle cost. Third translator of the capability interface (ADR 0006).
///
/// Note: the postgres extension and (first run) its download require network; an air-gapped deployment
/// pre-bundles the extension. The span/log fields are read out of Marten's jsonb `data` column.
/// </summary>
public sealed class DuckDbObservabilityStore(string postgresConnectionString, string schema = "observer")
    : IObservabilityStore, IDisposable
{
    private readonly string _attach = ToLibpq(postgresConnectionString);
    private readonly string _spans = $"pg.{schema}.mt_doc_ingestedspan";
    private readonly string _logs = $"pg.{schema}.mt_doc_ingestedlog";
    private readonly string _metrics = $"pg.{schema}.mt_doc_ingestedmetric";
    // The signal rollup and its backfill twin (RollupSchema on the Postgres floor): plain tables, not documents.
    private readonly string _signalRollup = $"pg.{schema}.observer_rollup_signal";
    private readonly string _signalRollupBackfill = $"pg.{schema}.observer_rollup_signal_backfill";

    // One long-lived in-process DuckDB connection with the Postgres attach held open, reused across reads
    // (TOBS-34). The connection is single-threaded, so access is serialized through the gate; with the attach
    // already established each query is fast, so serializing a handful of parallel reads is cheap. A broken
    // connection is rebuilt on the next acquire.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DuckDBConnection? _shared;

    /// <summary>The current shared connection, or null before the first read. Test seam for the gate's
    /// rebuild-on-broken path; production code never touches it.</summary>
    internal DuckDBConnection? SharedConnection => _shared;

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
        var (where, bind) = SpanWhere(query);
        var sql = $@"
SELECT count(*) AS c,
       quantile_cont(CAST(json_extract_string(data,'$.DurationNano') AS BIGINT), 0.5) AS p50,
       quantile_cont(CAST(json_extract_string(data,'$.DurationNano') AS BIGINT), 0.95) AS p95,
       quantile_cont(CAST(json_extract_string(data,'$.DurationNano') AS BIGINT), 0.99) AS p99,
       count(*) FILTER (WHERE CAST(json_extract_string(data,'$.StatusCode') AS INTEGER) = 2) AS e
FROM {_spans} WHERE {where}";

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
        // DuckDB scans the spans and could narrow this, but the other tiers serve it from the rollup, which cannot
        // (TOBS-141): every tier refuses the same query rather than disagree.
        query.RequireUnscoped(nameof(GetTopOperationsAsync));
        var (where, bind) = SpanWhere(query);
        var top = Math.Clamp(limit, 1, 10_000);
        var sql = $@"
SELECT json_extract_string(data,'$.Name') AS name,
       count(*) AS c,
       count(*) FILTER (WHERE CAST(json_extract_string(data,'$.StatusCode') AS INTEGER) = 2) AS e
FROM {_spans} WHERE {where}
GROUP BY name ORDER BY c DESC, name ASC LIMIT {top}";

        var result = new List<OperationStat>();
        await using var lease = await OpenAsync(ct);
        await ReadAsync(lease.Conn, sql, bind,
            r => result.Add(new OperationStat((string)r["name"], Convert.ToInt64(r["c"]), Convert.ToInt64(r["e"]))), ct);
        return result;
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

        var spans = new List<IngestedSpan>();
        var spanSql = $@"
SELECT json_extract_string(data,'$.ProjectId') AS project_id,
       json_extract_string(data,'$.ServiceId') AS service_id,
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
       json_extract_string(data,'$.InstanceId') AS instance_id,
       json_extract_string(data,'$.ReceiptId') AS receipt_id
FROM {_spans}
WHERE json_extract_string(data,'$.ProjectId') = $projectId AND json_extract_string(data,'$.TraceId') = $traceId";
        await ReadAsync(conn, spanSql, [("projectId", projectId.ToString()), ("traceId", traceId)], reader =>
                spans.Add(new IngestedSpan
                {
                    ProjectId = Guid.Parse((string)reader["project_id"]),
                    ServiceId = Guid.Parse((string)reader["service_id"]),
                    VersionId = Guid.Parse((string)reader["version_id"]),
                    TraceId = (string)reader["trace_id"],
                    SpanId = (string)reader["span_id"],
                    ParentSpanId = reader["parent_span_id"] as string,
                    Name = (string)reader["name"],
                    Kind = Convert.ToInt32(reader["kind"]),
                    StartUnixNano = Convert.ToInt64(reader["start_nano"]),
                    EndUnixNano = Convert.ToInt64(reader["end_nano"]),
                    DurationNano = Convert.ToInt64(reader["duration_nano"]),
                    StatusCode = Convert.ToInt32(reader["status_code"]),
                    StatusMessage = reader["status_message"] as string,
                    Attributes = ParseAttrs(reader["attributes"] as string),
                    InstanceId = (string)reader["instance_id"],
                    ReceiptId = (string)reader["receipt_id"],
                }), ct);

        var logs = new List<IngestedLog>();
        var logSql = $@"
SELECT json_extract_string(data,'$.ProjectId') AS project_id,
       json_extract_string(data,'$.ServiceId') AS service_id,
       json_extract_string(data,'$.VersionId') AS version_id,
       CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) AS time_nano,
       CAST(json_extract_string(data,'$.SeverityNumber') AS INTEGER) AS sev_num,
       json_extract_string(data,'$.SeverityText') AS sev_text,
       json_extract_string(data,'$.Body') AS body,
       json_extract_string(data,'$.TraceId') AS trace_id,
       json_extract_string(data,'$.InstanceId') AS instance_id,
       json_extract_string(data,'$.ReceiptId') AS receipt_id
FROM {_logs}
WHERE json_extract_string(data,'$.ProjectId') = $projectId AND json_extract_string(data,'$.TraceId') = $traceId";
        await ReadAsync(conn, logSql, [("projectId", projectId.ToString()), ("traceId", traceId)], reader =>
                logs.Add(new IngestedLog
                {
                    ProjectId = Guid.Parse((string)reader["project_id"]),
                    ServiceId = Guid.Parse((string)reader["service_id"]),
                    VersionId = Guid.Parse((string)reader["version_id"]),
                    TimeUnixNano = Convert.ToInt64(reader["time_nano"]),
                    SeverityNumber = Convert.ToInt32(reader["sev_num"]),
                    SeverityText = reader["sev_text"] as string,
                    Body = reader["body"] as string,
                    TraceId = reader["trace_id"] as string,
                    InstanceId = (string)reader["instance_id"],
                    ReceiptId = (string)reader["receipt_id"],
                }), ct);

        return new TraceView(spans, logs);
    }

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
        if (query.BeforeUnixNano is long before)
        {
            where += " AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) < $before";
            bind.Add(("before", before));
        }
        if (query.AfterUnixNano is long after)
        {
            where += " AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) > $after";
            bind.Add(("after", after));
        }
        var order = query.Ascending ? "ASC" : "DESC";
        var sql = $@"
SELECT json_extract_string(data,'$.ProjectId') AS project_id,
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
       json_extract_string(data,'$.ReceiptId') AS receipt_id
FROM {_logs} WHERE {where}
ORDER BY time_nano {order} LIMIT {(query.Limit <= 0 ? 200 : query.Limit)}";
        var logs = new List<IngestedLog>();
        await ReadAsync(conn, sql, bind.ToArray(), reader =>
            logs.Add(new IngestedLog
            {
                ProjectId = Guid.Parse((string)reader["project_id"]),
                ServiceId = Guid.Parse((string)reader["service_id"]),
                EnvironmentId = reader["environment_id"] is string e && Guid.TryParse(e, out var eg) ? eg : null,
                VersionId = Guid.Parse((string)reader["version_id"]),
                TimeUnixNano = Convert.ToInt64(reader["time_nano"]),
                SeverityNumber = Convert.ToInt32(reader["sev_num"]),
                SeverityText = reader["sev_text"] as string,
                Body = reader["body"] as string,
                TraceId = reader["trace_id"] as string,
                SpanId = reader["span_id"] as string,
                Attributes = ParseAttrs(reader["attributes"] as string),
                Fingerprint = reader["fingerprint"] as string,
                InstanceId = (string)reader["instance_id"],
                ReceiptId = (string)reader["receipt_id"],
            }), ct);
        return logs;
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
        query.RequireUnscoped(nameof(GetSpanSeriesAsync)); // as the rollup tiers must (TOBS-141)
        buckets = Math.Clamp(buckets, 1, 500);
        var width = Math.Max(1, (query.Window.EndUnixNano - query.Window.StartUnixNano) / buckets);
        var where = "json_extract_string(data,'$.ProjectId') = $projectId"
                  + " AND CAST(json_extract_string(data,'$.StartUnixNano') AS BIGINT) >= $start"
                  + " AND CAST(json_extract_string(data,'$.StartUnixNano') AS BIGINT) < $end";
        var bind = new List<(string, object)>
        {
            ("projectId", query.ProjectId.ToString()), ("start", query.Window.StartUnixNano),
            ("end", query.Window.EndUnixNano), ("width", width), ("lastBucket", (long)(buckets - 1)),
        };
        if (query.ServiceId is Guid svc)
        {
            where += " AND json_extract_string(data,'$.ServiceId') = $serviceId";
            bind.Add(("serviceId", svc.ToString()));
        }
        // DuckDB is the columnar accelerator: compute volume/errors AND an exact per-bucket p95 natively
        // (quantile_cont over span duration). The materialized rollup (TOBS-25) is the Postgres-floor
        // optimization; here native exact quantiles are cheaper and more precise than folding histograms.
        var sql = $@"
SELECT {Bucket("StartUnixNano")} AS b,
       count(*) AS c,
       count(*) FILTER (WHERE CAST(json_extract_string(data,'$.StatusCode') AS INTEGER) = 2) AS e,
       quantile_cont(CAST(json_extract_string(data,'$.DurationNano') AS BIGINT), 0.95) AS p95
FROM {_spans} WHERE {where} GROUP BY b";
        var counts = new long[buckets];
        var errors = new long[buckets];
        var p95 = new long[buckets];
        await using (var lease = await OpenAsync(ct))
        {
            await ReadAsync(lease.Conn, sql, bind.ToArray(), r =>
            {
                var b = Math.Clamp(Convert.ToInt32(r["b"]), 0, buckets - 1);
                counts[b] += Convert.ToInt64(r["c"]);
                errors[b] += Convert.ToInt64(r["e"]);
                p95[b] = (long)Dbl(r["p95"]);
            }, ct);
        }
        var list = new List<SeriesBucket>(buckets);
        for (var i = 0; i < buckets; i++)
            list.Add(new SeriesBucket(query.Window.StartUnixNano + (long)i * width, counts[i], errors[i], p95[i]));
        return list;
    }

    public async Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default)
    {
        query.RequireUnscoped(nameof(GetOperationSeriesAsync)); // as the rollup tiers must (TOBS-141)
        buckets = Math.Clamp(buckets, 1, 500);
        limit = limit <= 0 ? 10 : limit;
        var width = Math.Max(1, (query.Window.EndUnixNano - query.Window.StartUnixNano) / buckets);
        var (where, bind) = SpanWhere(query);
        var bindW = bind.Append(("width", (object)width)).Append(("lastBucket", (object)(long)(buckets - 1))).ToArray();
        const string dur = "CAST(json_extract_string(data,'$.DurationNano') AS BIGINT)";
        const string isErr = "CAST(json_extract_string(data,'$.StatusCode') AS INTEGER) = 2";

        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;

        // Top operations with exact overall p95.
        var top = new List<(string Op, long Count, long Err, long P95)>();
        var topSql = $@"
SELECT json_extract_string(data,'$.Name') AS op, count(*) AS c,
       count(*) FILTER (WHERE {isErr}) AS e, quantile_cont({dur}, 0.95) AS p95
FROM {_spans} WHERE {where} GROUP BY op ORDER BY c DESC, op LIMIT {limit}";
        await ReadAsync(conn, topSql, bind,
            r => top.Add(((string)r["op"], Convert.ToInt64(r["c"]), Convert.ToInt64(r["e"]), (long)Dbl(r["p95"]))), ct);

        // Per-(operation, bucket) call volume for the sparklines.
        var series = new Dictionary<string, (long[] C, long[] E)>(StringComparer.Ordinal);
        var seriesSql = $@"
SELECT json_extract_string(data,'$.Name') AS op,
       {Bucket("StartUnixNano")} AS b,
       count(*) AS c, count(*) FILTER (WHERE {isErr}) AS e
FROM {_spans} WHERE {where} GROUP BY op, b";
        await ReadAsync(conn, seriesSql, bindW, r =>
        {
            var op = (string)r["op"];
            if (!series.TryGetValue(op, out var agg)) series[op] = agg = (new long[buckets], new long[buckets]);
            var b = Math.Clamp(Convert.ToInt32(r["b"]), 0, buckets - 1);
            agg.C[b] += Convert.ToInt64(r["c"]);
            agg.E[b] += Convert.ToInt64(r["e"]);
        }, ct);

        return top.Select(t =>
        {
            var (cc, ee) = series.GetValueOrDefault(t.Op, (new long[buckets], new long[buckets]));
            var sb = new List<SeriesBucket>(buckets);
            for (var i = 0; i < buckets; i++)
                sb.Add(new SeriesBucket(query.Window.StartUnixNano + (long)i * width, cc[i], ee[i]));
            return new OperationSeries(t.Op, t.Count, t.Err, t.P95, sb);
        }).ToList();
    }

    // Metric reads fetch rows and reduce in C# (like the issue series): the gauge count is low-volume, and it
    // avoids DuckDB window/arg_max and DOUBLE-cast quirks over the Postgres json scanner. Value is read as text
    // and parsed invariantly, which also reads the "NaN", "Infinity" and "-Infinity" strings a non-finite point is
    // stored as (TOBS-149) back to the same doubles the Marten reads return.
    public async Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        var (scope, scopeBind) = MetricScope(environmentId, versionId);
        var sql = $@"
SELECT json_extract_string(data,'$.Name') AS name,
       json_extract_string(data,'$.ServiceId') AS svc,
       json_extract_string(data,'$.Value') AS val,
       CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) AS t
FROM {_metrics}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) >= $start
  AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) < $end{scope}";
        // A metric table Marten has not created yet reads as no rows (ReadAsync); an unreachable Postgres throws.
        var latest = new Dictionary<(string, string), (double Val, long T)>();
        await using (var lease = await OpenAsync(ct))
        {
            await ReadAsync(lease.Conn, sql,
                [("projectId", projectId.ToString()), ("start", window.StartUnixNano), ("end", window.EndUnixNano), .. scopeBind], r =>
                {
                    var key = ((string)r["name"], (string)r["svc"]);
                    var t = Convert.ToInt64(r["t"]);
                    if (!latest.TryGetValue(key, out var cur) || t >= cur.T) latest[key] = (ParseDouble(r["val"]), t);
                }, ct);
        }
        return latest
            .Select(kv => new MetricLatest(kv.Key.Item1, Guid.Parse(kv.Key.Item2), kv.Value.Val, kv.Value.T))
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        buckets = Math.Clamp(buckets, 1, 500);
        var width = Math.Max(1, (window.EndUnixNano - window.StartUnixNano) / buckets);
        var where = "json_extract_string(data,'$.ProjectId') = $projectId"
            + " AND json_extract_string(data,'$.Name') = $name"
            + " AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) >= $start"
            + " AND CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) < $end";
        var bind = new List<(string, object)>
        {
            ("projectId", projectId.ToString()), ("name", name),
            ("start", window.StartUnixNano), ("end", window.EndUnixNano),
        };
        if (serviceId is Guid svc)
        {
            where += " AND json_extract_string(data,'$.ServiceId') = $serviceId";
            bind.Add(("serviceId", svc.ToString()));
        }
        var (scope, scopeBind) = MetricScope(environmentId, versionId);
        where += scope;
        bind.AddRange(scopeBind);
        var sql = $@"
SELECT CAST(json_extract_string(data,'$.TimeUnixNano') AS BIGINT) AS t, json_extract_string(data,'$.Value') AS val
FROM {_metrics} WHERE {where}";
        var last = new double[buckets];
        var lastAt = new long[buckets];
        var seen = new bool[buckets];
        await using (var lease = await OpenAsync(ct))
        {
            await ReadAsync(lease.Conn, sql, bind.ToArray(), r =>
            {
                // A non-finite point is skipped, never the bucket's value, as on the Marten floor (TOBS-149).
                var value = ParseDouble(r["val"]);
                if (!double.IsFinite(value))
                    return;
                var t = Convert.ToInt64(r["t"]);
                var b = (int)Math.Clamp((t - window.StartUnixNano) / width, 0, buckets - 1);
                if (!seen[b] || t >= lastAt[b]) { last[b] = value; lastAt[b] = t; seen[b] = true; }
            }, ct);
        }
        var series = new List<MetricBucket>(buckets);
        for (var i = 0; i < buckets; i++)
            series.Add(new MetricBucket(window.StartUnixNano + (long)i * width, last[i]));
        return series;
    }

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

    public async Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(Guid projectId, TimeWindow window, int buckets, CancellationToken ct = default)
    {
        buckets = Math.Clamp(buckets, 1, 500);
        var width = Math.Max(1, (window.EndUnixNano - window.StartUnixNano) / buckets);
        var byFp = new Dictionary<string, long[]>();
        await using var lease = await OpenAsync(ct);
        var conn = lease.Conn;

        async Task Bucketize(string table, string timeField)
        {
            var sql = $@"
SELECT json_extract_string(data,'$.Fingerprint') AS fp,
       {Bucket(timeField)} AS b,
       count(*) AS c
FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND {HasIssueFingerprint}
  AND CAST(json_extract_string(data,'$.{timeField}') AS BIGINT) >= $start
  AND CAST(json_extract_string(data,'$.{timeField}') AS BIGINT) < $end
GROUP BY fp, b";
            await ReadAsync(conn, sql,
                [("projectId", projectId.ToString()), ("start", window.StartUnixNano), ("end", window.EndUnixNano), ("width", width),
                 ("lastBucket", (long)(buckets - 1))], r =>
                {
                    var fp = (string)r["fp"];
                    if (!byFp.TryGetValue(fp, out var arr)) byFp[fp] = arr = new long[buckets];
                    arr[Math.Clamp(Convert.ToInt32(r["b"]), 0, buckets - 1)] += Convert.ToInt64(r["c"]);
                }, ct);
        }

        await Bucketize(_spans, "StartUnixNano");
        await Bucketize(_logs, "TimeUnixNano");

        var sessions = (await SessionsInWindowAsync(conn, projectId, window, ct))
            .GroupBy(k => k.Fp, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(k => k.Sid).Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);
        return byFp.Select(kv => new IssueSeries(kv.Key, kv.Value, sessions.GetValueOrDefault(kv.Key))).ToList();
    }

    /// <summary>Distinct sessions across every Issue (TOBS-140): the (fingerprint, service, session) set that
    /// <see cref="GetIssueSeriesAsync"/> counts per fingerprint, with each session counted once.</summary>
    public async Task<long?> GetIssueSessionCountAsync(Guid projectId, TimeWindow window, CancellationToken ct = default)
    {
        await using var lease = await OpenAsync(ct);
        return (await SessionsInWindowAsync(lease.Conn, projectId, window, ct))
            .Select(k => k.Sid).Distinct(StringComparer.Ordinal).LongCount();
    }

    /// <summary>The (fingerprint, service, session) triples whose LAST occurrence (spans and logs together) falls in
    /// the window: the windowing of the Postgres provider's session dedup set.</summary>
    private async Task<List<(string Fp, string Svc, string Sid)>> SessionsInWindowAsync(
        DuckDBConnection conn, Guid projectId, TimeWindow window, CancellationToken ct)
    {
        var lastSeen = new Dictionary<(string Fp, string Svc, string Sid), long>();

        async Task LastSeen(string table, string timeField)
        {
            var sql = $@"
SELECT json_extract_string(data,'$.Fingerprint') AS fp,
       json_extract_string(data,'$.ServiceId') AS svc,
       json_extract_string(data,'$.Attributes.""tamp.session.id""') AS sid,
       max(CAST(json_extract_string(data,'$.{timeField}') AS BIGINT)) AS last_seen
FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND {HasIssueFingerprint}
  AND json_extract_string(data,'$.Attributes.""tamp.session.id""') <> ''
GROUP BY fp, svc, sid";
            await ReadAsync(conn, sql, [("projectId", projectId.ToString())], r =>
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

    public async Task<IReadOnlyList<string>> GetEnvironmentFingerprintsAsync(
        Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default)
    {
        if (environmentIds.Count == 0)
            return [];
        var envs = environmentIds.Distinct().ToList();
        var inList = string.Join(", ", envs.Select((_, i) => $"$env{i}"));
        var bind = envs.Select((e, i) => ($"env{i}", (object)e.ToString()))
            .Prepend(("projectId", projectId.ToString()))
            .ToArray();
        var fingerprints = new SortedSet<string>(StringComparer.Ordinal);
        await using var lease = await OpenAsync(ct);
        // One read per signal, so a table not written yet reads as no rows without hiding the other (ReadAsync).
        foreach (var table in new[] { _spans, _logs })
        {
            var sql = $@"
SELECT DISTINCT json_extract_string(data,'$.Fingerprint') AS fp FROM {table}
WHERE json_extract_string(data,'$.ProjectId') = $projectId
  AND json_extract_string(data,'$.EnvironmentId') IN ({inList})
  AND {HasIssueFingerprint}";
            await ReadAsync(lease.Conn, sql, bind, r => fingerprints.Add((string)r["fp"]), ct);
        }
        return fingerprints.ToList();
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

    // The bucket a row falls in: floor((t - start) / width), clamped to the last bucket so rows past the final
    // even-width boundary fold into it before aggregation (keeping per-bucket quantiles exact). Same rule as the
    // Postgres provider's BucketIndex. DuckDB's "/" is float division and CAST rounds to nearest, so the integer
    // "//" is required: "/" pushed every row in the upper half of a bucket into the next one (TOBS-58).
    private static string Bucket(string timeField) =>
        $"least((CAST(json_extract_string(data,'$.{timeField}') AS BIGINT) - $start) // $width, $lastBucket)";

    private (string Where, (string Name, object Value)[] Bind) SpanWhere(SpanQuery query)
    {
        var where = "json_extract_string(data,'$.ProjectId') = $projectId"
                  + " AND CAST(json_extract_string(data,'$.StartUnixNano') AS BIGINT) >= $start"
                  + " AND CAST(json_extract_string(data,'$.StartUnixNano') AS BIGINT) < $end";
        var bind = new List<(string, object)>
        {
            ("projectId", query.ProjectId.ToString()),
            ("start", query.Window.StartUnixNano),
            ("end", query.Window.EndUnixNano),
        };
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

    // The Environment / Version narrowing of a metric read (TOBS-141), appended to its WHERE clause.
    private static (string Where, (string Name, object Value)[] Bind) MetricScope(Guid? environmentId, Guid? versionId)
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
