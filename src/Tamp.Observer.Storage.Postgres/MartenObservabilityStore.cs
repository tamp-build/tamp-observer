using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The Postgres/Marten translator for <see cref="IObservabilityStore"/> (ADR 0006). This is the
/// baseline provider. Point and recent-slice reads translate cleanly to Marten LINQ; the analytical
/// percentile/top-N reductions are computed here for the baseline tier. A columnar provider
/// (DuckDB/ClickHouse) would instead push these down as native <c>percentile_cont</c> / <c>quantile</c>
/// and <c>GROUP BY</c>, which is exactly why the interface is capability-based intent, not shared SQL.
/// </summary>
public sealed class MartenObservabilityStore(IDocumentStore store, string connectionString) : IObservabilityStore
{
    private readonly IDocumentStore _store = store;
    private readonly string _connectionString = connectionString;

    public async Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var spans = await WindowedSpans(session, query).ToListAsync(ct);
        var durations = spans
            .Select(s => s.DurationNano)
            .OrderBy(d => d)
            .ToArray();

        if (durations.Length == 0)
            return new LatencyPercentiles(0, 0, 0, 0);

        return new LatencyPercentiles(
            durations.Length,
            Percentile(durations, 50),
            Percentile(durations, 95),
            Percentile(durations, 99),
            spans.Count(s => s.StatusCode == 2));
    }

    public async Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default)
    {
        // Served from the operation rollup (TOBS-25) and its backfill twin (TOBS-74): sum calls/errors per
        // operation over the window. The rollup has no environment or version dimension (TOBS-141).
        query.RequireUnscoped(nameof(GetTopOperationsAsync));
        var result = new List<OperationStat>();
        await RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            var sql = "SELECT operation, SUM(count), SUM(error_count) FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.OperationTable, "operation, count, error_count", RollupScope(query.ServiceId is not null), withBackfill)
                + " u GROUP BY operation ORDER BY SUM(count) DESC, operation LIMIT @lim";
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            AddScope(cmd, query);
            cmd.Parameters.AddWithValue("lim", limit <= 0 ? 10 : limit);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                result.Add(new OperationStat(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2)));
        });
        return result;
    }

    public async Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default)
    {
        query.RequireUnscoped(nameof(GetOperationSeriesAsync));
        buckets = Math.Clamp(buckets, 1, 500);
        var width = BucketWidth(query.Window, buckets);
        limit = limit <= 0 ? 10 : limit;

        // Per (operation, rollup bucket) rows, folded into the requested output buckets; top operations by total calls.
        var byOp = new Dictionary<string, (long[] Counts, long[] Errors, long[][] Lat, long Total)>(StringComparer.Ordinal);
        await RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            var sql = "SELECT operation, bucket_start, count, error_count, lat_hist FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.OperationTable, "operation, bucket_start, count, error_count, lat_hist",
                    RollupScope(query.ServiceId is not null), withBackfill)
                + " u";
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            AddScope(cmd, query);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var op = reader.GetString(0);
                var b = BucketIndex(reader.GetInt64(1), query.Window.StartUnixNano, width, buckets);
                var count = reader.GetInt64(2);
                if (!byOp.TryGetValue(op, out var agg))
                {
                    agg = (new long[buckets], new long[buckets], new long[buckets][], 0);
                    for (var i = 0; i < buckets; i++) agg.Lat[i] = LatencyHistogram.Empty();
                    byOp[op] = agg;
                }
                agg.Counts[b] += count;
                agg.Errors[b] += reader.GetInt64(3);
                LatencyHistogram.AddInto(agg.Lat[b], reader.GetFieldValue<long[]>(4));
                byOp[op] = agg with { Total = agg.Total + count };
            }
        });

        return byOp
            .OrderByDescending(kv => kv.Value.Total)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(limit)
            .Select(kv =>
            {
                var all = LatencyHistogram.Empty();
                var series = new List<SeriesBucket>(buckets);
                long total = 0, errs = 0;
                for (var i = 0; i < buckets; i++)
                {
                    LatencyHistogram.AddInto(all, kv.Value.Lat[i]);
                    total += kv.Value.Counts[i];
                    errs += kv.Value.Errors[i];
                    series.Add(new SeriesBucket(
                        query.Window.StartUnixNano + (long)i * width, kv.Value.Counts[i], kv.Value.Errors[i],
                        (long)LatencyHistogram.Percentile(kv.Value.Lat[i], 0.95)));
                }
                return new OperationSeries(kv.Key, total, errs, (long)LatencyHistogram.Percentile(all, 0.95), series);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default)
    {
        // Error occurrences only: the evaluator stamps a fingerprint on exactly the spans it projected into an Issue.
        // An empty fingerprint belongs to no Issue (TOBS-76/77), so "has a fingerprint" means non-empty everywhere.
        // Grouped in the database (one row per operation and fingerprint, never one per span), so a long window on a
        // busy project costs a GROUP BY rather than a large read; the top-per-operation pick is shared with DuckDB.
        // The time predicate is written as Marten's computed index on the time field is.
        var sql = "SELECT data ->> 'Name', data ->> 'Fingerprint', COUNT(*) FROM "
            + $"{ObserverStoreConfiguration.SchemaName}.mt_doc_ingestedspan "
            + "WHERE CAST(data ->> 'StartUnixNano' as bigint) >= @s AND CAST(data ->> 'StartUnixNano' as bigint) < @e "
            + "AND data ->> 'ProjectId' = @p "
            + (query.ServiceId is not null ? "AND data ->> 'ServiceId' = @svc " : "")
            + (query.EnvironmentId is not null ? "AND data ->> 'EnvironmentId' = @env " : "")
            + (query.VersionId is not null ? "AND data ->> 'VersionId' = @ver " : "")
            + "AND data ->> 'Fingerprint' IS NOT NULL AND data ->> 'Fingerprint' <> '' "
            + "AND data ->> 'Name' IS NOT NULL "
            + "GROUP BY 1, 2";
        var rows = new List<(string, string, long)>();
        try
        {
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("p", query.ProjectId.ToString());
            cmd.Parameters.AddWithValue("s", query.Window.StartUnixNano);
            cmd.Parameters.AddWithValue("e", query.Window.EndUnixNano);
            if (query.ServiceId is Guid svc) cmd.Parameters.AddWithValue("svc", svc.ToString());
            if (query.EnvironmentId is Guid env) cmd.Parameters.AddWithValue("env", env.ToString());
            if (query.VersionId is Guid ver) cmd.Parameters.AddWithValue("ver", ver.ToString());
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                rows.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2)));
        }
        catch (PostgresException ex) when (ex.SqlState == "42P01")
        {
            // No span documents written yet: nothing to group.
        }
        return OperationIssue.TopPerOperation(rows);
    }

    public async Task<IReadOnlyList<string>> GetEnvironmentFingerprintsAsync(
        Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default)
    {
        if (environmentIds.Count == 0)
            return [];
        // Distinct in the database over both signals' error occurrences, so only the fingerprint set comes back. An
        // empty fingerprint belongs to no Issue (TOBS-76/77).
        var fingerprints = new SortedSet<string>(StringComparer.Ordinal);
        await using var conn = await OpenAsync(ct);
        foreach (var table in new[] { "mt_doc_ingestedspan", "mt_doc_ingestedlog" })
        {
            var sql = $"SELECT DISTINCT data ->> 'Fingerprint' FROM {ObserverStoreConfiguration.SchemaName}.{table} "
                + "WHERE data ->> 'ProjectId' = @p AND data ->> 'EnvironmentId' = ANY(@envs) "
                + "AND data ->> 'Fingerprint' IS NOT NULL AND data ->> 'Fingerprint' <> ''";
            try
            {
                await using var cmd = new NpgsqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("p", projectId.ToString());
                cmd.Parameters.AddWithValue("envs", environmentIds.Select(e => e.ToString()).ToArray());
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    fingerprints.Add(reader.GetString(0));
            }
            catch (PostgresException ex) when (ex.SqlState == "42P01")
            {
                // No documents of this kind written yet.
            }
        }
        return fingerprints.ToList();
    }

    public async Task<TraceView> GetTraceAsync(Guid projectId, string traceId, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var spans = await session.Query<IngestedSpan>()
            .Where(s => s.ProjectId == projectId && s.TraceId == traceId)
            .ToListAsync(ct);
        var logs = await session.Query<IngestedLog>()
            .Where(l => l.ProjectId == projectId && l.TraceId == traceId)
            .ToListAsync(ct);
        return new TraceView(spans, logs);
    }

    public async Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var q = session.Query<IngestedLog>()
            .Where(l => l.ProjectId == query.ProjectId
                && l.TimeUnixNano >= query.Window.StartUnixNano
                && l.TimeUnixNano < query.Window.EndUnixNano);
        if (query.ServiceId is Guid serviceId)
            q = q.Where(l => l.ServiceId == serviceId);
        if (query.EnvironmentId is Guid envId)
            q = q.Where(l => l.EnvironmentId == envId);
        if (query.VersionId is Guid verId)
            q = q.Where(l => l.VersionId == verId);
        if (query.MinSeverityNumber is int min)
            q = q.Where(l => l.SeverityNumber >= min);
        if (query.TraceId is { Length: > 0 } traceId)
            q = q.Where(l => l.TraceId == traceId);
        if (query.Category is { Length: > 0 } category)
            q = q.Where(l => l.Attributes["log.category"] == category);
        if (query.SessionId is { Length: > 0 } sessionId)
            q = q.Where(l => l.Attributes["tamp.session.id"] == sessionId);
        if (query.Search is { Length: > 0 } search)
        {
            // Case-insensitive substring over the body (Marten -> lower(body) LIKE '%search%'). The text is literal
            // (TOBS-124): Marten escapes '\', '%' and '_' in the pattern with a backslash, Postgres's default LIKE
            // escape, so it matches what DuckDB's contains() and ClickHouse's position functions match.
            var lowered = search.ToLowerInvariant();
            q = q.Where(l => l.Body != null && l.Body.ToLower().Contains(lowered));
        }
        if (query.BeforeUnixNano is long before)
            q = q.Where(l => l.TimeUnixNano < before);
        if (query.AfterUnixNano is long after)
            q = q.Where(l => l.TimeUnixNano > after);
        var ordered = query.Ascending ? q.OrderBy(l => l.TimeUnixNano) : q.OrderByDescending(l => l.TimeUnixNano);
        return await ordered.Take(query.Limit <= 0 ? 200 : query.Limit).ToListAsync(ct);
    }

    public async Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var span = await session.Query<IngestedSpan>()
            .Where(s => s.ProjectId == projectId && s.Fingerprint == fingerprint)
            .OrderByDescending(s => s.StartUnixNano)
            .FirstOrDefaultAsync(ct);
        var log = await session.Query<IngestedLog>()
            .Where(l => l.ProjectId == projectId && l.Fingerprint == fingerprint)
            .OrderByDescending(l => l.TimeUnixNano)
            .FirstOrDefaultAsync(ct);

        var spanOcc = span is null ? null : FromSpan(span);
        var logOcc = log is null ? null : FromLog(log);

        if (spanOcc is null) return logOcc;
        if (logOcc is null) return spanOcc;
        return spanOcc.AtUnixNano >= logOcc.AtUnixNano ? spanOcc : logOcc;
    }

    public async Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var span = await session.Query<IngestedSpan>()
            .Where(s => s.ProjectId == projectId && s.Fingerprint != null && s.Fingerprint != "" && s.Attributes["tamp.session.id"] == sessionId)
            .OrderByDescending(s => s.StartUnixNano)
            .FirstOrDefaultAsync(ct);
        var log = await session.Query<IngestedLog>()
            .Where(l => l.ProjectId == projectId && l.Fingerprint != null && l.Fingerprint != "" && l.Attributes["tamp.session.id"] == sessionId)
            .OrderByDescending(l => l.TimeUnixNano)
            .FirstOrDefaultAsync(ct);

        var spanOcc = span is null ? null : FromSpan(span);
        var logOcc = log is null ? null : FromLog(log);
        if (spanOcc is null) return logOcc;
        if (logOcc is null) return spanOcc;
        return spanOcc.AtUnixNano >= logOcc.AtUnixNano ? spanOcc : logOcc;
    }

    public async Task<IReadOnlyList<IssueOccurrence>> GetOccurrencesBySessionAsync(
        Guid projectId, string sessionId, int limit = 100, CancellationToken ct = default)
    {
        // Every error occurrence (it carries a fingerprint) stamped with this session id, from both signals,
        // merged oldest-first so the replay timeline can lay them out in order.
        var take = limit <= 0 ? 100 : Math.Min(limit, 1000);
        await using var session = _store.QuerySession();
        var spans = await session.Query<IngestedSpan>()
            .Where(s => s.ProjectId == projectId && s.Fingerprint != null && s.Fingerprint != "" && s.Attributes["tamp.session.id"] == sessionId)
            .OrderBy(s => s.StartUnixNano)
            .Take(take)
            .ToListAsync(ct);
        var logs = await session.Query<IngestedLog>()
            .Where(l => l.ProjectId == projectId && l.Fingerprint != null && l.Fingerprint != "" && l.Attributes["tamp.session.id"] == sessionId)
            .OrderBy(l => l.TimeUnixNano)
            .Take(take)
            .ToListAsync(ct);

        return spans.Select(FromSpan).Concat(logs.Select(FromLog))
            .OrderBy(o => o.AtUnixNano)
            .Take(take)
            .ToList();
    }

    public async Task<IReadOnlyDictionary<string, int>?> GetSessionIssueCountsAsync(
        Guid projectId, IReadOnlyCollection<string> sessionIds, CancellationToken ct = default)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (sessionIds.Count == 0)
            return counts;

        // Served from the issue/session dedup set the rollup maintains (TOBS-25): distinct fingerprints per
        // session. The same set backs the issue list's per-issue session count, so the two views agree.
        try
        {
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                "SELECT session_id, COUNT(DISTINCT fingerprint) FROM observer.observer_rollup_issue_session "
                + "WHERE project_id = @p AND session_id = ANY(@ids) GROUP BY session_id", conn);
            cmd.Parameters.AddWithValue("p", projectId);
            cmd.Parameters.AddWithValue("ids", sessionIds.ToArray());
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                counts[reader.GetString(0)] = (int)reader.GetInt64(1);
        }
        catch (PostgresException ex) when (ex.SqlState == "42P01")
        {
            // The rollup schema is not created yet (fresh install before the evaluator ran): the count is
            // unknown, not zero.
            return null;
        }
        return counts;
    }

    public async Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default)
    {
        query.RequireUnscoped(nameof(GetSpanSeriesAsync));
        buckets = Math.Clamp(buckets, 1, 500);
        var width = BucketWidth(query.Window, buckets);
        var counts = new long[buckets];
        var errors = new long[buckets];
        var bytes = new long[buckets];
        var lat = new long[buckets][];
        for (var i = 0; i < buckets; i++) lat[i] = LatencyHistogram.Empty();

        // Served from the materialized rollup (TOBS-25) and its backfill twin (TOBS-74): fold the dense 60s rollup
        // buckets into the requested output buckets and derive p95 per output bucket from the summed latency histogram.
        await RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            var sql = "SELECT bucket_start, event_count, error_count, bytes, lat_hist FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.SignalTable, "bucket_start, event_count, error_count, bytes, lat_hist",
                    "signal = 'span' AND " + RollupScope(query.ServiceId is not null), withBackfill)
                + " u";
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("p", query.ProjectId);
            cmd.Parameters.AddWithValue("s", query.Window.StartUnixNano);
            cmd.Parameters.AddWithValue("e", query.Window.EndUnixNano);
            if (query.ServiceId is Guid svc) cmd.Parameters.AddWithValue("svc", svc);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var bucketStart = reader.GetInt64(0);
                var b = BucketIndex(bucketStart, query.Window.StartUnixNano, width, buckets);
                counts[b] += reader.GetInt64(1);
                errors[b] += reader.GetInt64(2);
                bytes[b] += reader.GetInt64(3);
                LatencyHistogram.AddInto(lat[b], reader.GetFieldValue<long[]>(4));
            }
        });
        // A rollup table not created yet (fresh install before the evaluator's first run) leaves the series empty.

        var list = new List<SeriesBucket>(buckets);
        for (var i = 0; i < buckets; i++)
            list.Add(new SeriesBucket(
                query.Window.StartUnixNano + (long)i * width, counts[i], errors[i],
                (long)LatencyHistogram.Percentile(lat[i], 0.95), bytes[i]));
        return list;
    }

    /// <summary>Served from the signal rollup on this same Postgres (TOBS-33).</summary>
    public Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default)
        => RollupReads.IngestHealthSeriesAsync(_connectionString, window, buckets, ct);

    public async Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(Guid projectId, TimeWindow window, int buckets, CancellationToken ct = default)
    {
        buckets = Math.Clamp(buckets, 1, 500);
        var width = BucketWidth(window, buckets);
        var byFp = new Dictionary<string, long[]>(StringComparer.Ordinal);
        var sessions = new Dictionary<string, int>(StringComparer.Ordinal);
        // Per-fingerprint occurrence buckets from the issue rollup and its backfill twin.
        await RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            await using var conn = await OpenAsync(ct);
            await using (var cmd = new NpgsqlCommand(
                "SELECT fingerprint, bucket_start, count FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.IssueTable, "fingerprint, bucket_start, count", RollupScope(hasService: false), withBackfill)
                + " u", conn))
            {
                cmd.Parameters.AddWithValue("p", projectId);
                cmd.Parameters.AddWithValue("s", window.StartUnixNano);
                cmd.Parameters.AddWithValue("e", window.EndUnixNano);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var fp = reader.GetString(0);
                    if (!byFp.TryGetValue(fp, out var arr)) byFp[fp] = arr = new long[buckets];
                    arr[BucketIndex(reader.GetInt64(1), window.StartUnixNano, width, buckets)] += reader.GetInt64(2);
                }
            }
        });
        await RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            await using var conn = await OpenAsync(ct);
            // Distinct sessions per fingerprint from the session dedup set (by last-seen in the window). A pair can be
            // in both the live set and the backfill twin: its last-seen is the later of the two, exactly as if the
            // twin's row had been upserted into the live set. Rows before the window cannot move a pair's latest
            // sighting into it, so they are skipped before grouping.
            await using (var cmd = new NpgsqlCommand(
                "SELECT fingerprint, COUNT(DISTINCT session_id) FROM ("
                + "SELECT fingerprint, service_id, session_id, MAX(last_seen_nano) AS last_seen FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.SessionTable, "fingerprint, service_id, session_id, last_seen_nano",
                    "project_id = @p AND last_seen_nano >= @s", withBackfill)
                + " u GROUP BY fingerprint, service_id, session_id) pairs "
                + "WHERE last_seen < @e GROUP BY fingerprint", conn))
            {
                cmd.Parameters.AddWithValue("p", projectId);
                cmd.Parameters.AddWithValue("s", window.StartUnixNano);
                cmd.Parameters.AddWithValue("e", window.EndUnixNano);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    sessions[reader.GetString(0)] = (int)reader.GetInt64(1);
            }
        });

        return byFp.Select(kv => new IssueSeries(kv.Key, kv.Value, sessions.GetValueOrDefault(kv.Key))).ToList();
    }

    /// <summary>Distinct sessions over the session dedup set, with the per-Issue windowing of
    /// <see cref="GetIssueSeriesAsync"/>: each (fingerprint, service, session) pair counts when its latest sighting
    /// falls in the window, and the sessions of every such pair are counted once.</summary>
    public async Task<long?> GetIssueSessionCountAsync(Guid projectId, TimeWindow window, CancellationToken ct = default)
    {
        long count = 0;
        await RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                "SELECT COUNT(DISTINCT session_id) FROM ("
                + "SELECT fingerprint, service_id, session_id, MAX(last_seen_nano) AS last_seen FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.SessionTable, "fingerprint, service_id, session_id, last_seen_nano",
                    "project_id = @p AND last_seen_nano >= @s", withBackfill)
                + " u GROUP BY fingerprint, service_id, session_id) pairs "
                + "WHERE last_seen < @e", conn);
            cmd.Parameters.AddWithValue("p", projectId);
            cmd.Parameters.AddWithValue("s", window.StartUnixNano);
            cmd.Parameters.AddWithValue("e", window.EndUnixNano);
            count = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
        });
        return count;
    }

    public async Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var span = await session.Query<IngestedSpan>()
            .Where(s => s.ProjectId == projectId && s.Fingerprint == fingerprint)
            .OrderByDescending(s => s.StartUnixNano).FirstOrDefaultAsync(ct);
        var log = await session.Query<IngestedLog>()
            .Where(l => l.ProjectId == projectId && l.Fingerprint == fingerprint)
            .OrderByDescending(l => l.TimeUnixNano).FirstOrDefaultAsync(ct);

        var spanAt = span?.StartUnixNano ?? -1;
        var logAt = log?.TimeUnixNano ?? -1;
        var fromSpan = spanAt >= logAt;
        var attrs = fromSpan ? span?.Attributes : log?.Attributes;
        if (attrs is null) return null;
        return new ExceptionDetail(
            attrs.GetValueOrDefault("exception.type"),
            attrs.GetValueOrDefault("exception.message"),
            attrs.GetValueOrDefault("exception.stacktrace"),
            fromSpan ? span!.ServiceId : log!.ServiceId,
            fromSpan ? span!.VersionId : log!.VersionId);
    }

    public async Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(
        Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default)
    {
        // Pushed down as a GROUP BY over the span and log documents (an issue can have many occurrences, so they are
        // never materialized here). The time predicate is written exactly as Marten's computed index on the time
        // field is, so the window narrows through that index before the fingerprint is compared.
        var byEnv = new Dictionary<Guid, long>();
        long unassigned = 0;
        await using var conn = await OpenAsync(ct);
        foreach (var (table, timeField) in new[] { ("mt_doc_ingestedspan", "StartUnixNano"), ("mt_doc_ingestedlog", "TimeUnixNano") })
        {
            var sql = $"SELECT data ->> 'EnvironmentId', COUNT(*) FROM {ObserverStoreConfiguration.SchemaName}.{table} "
                + $"WHERE CAST(data ->> '{timeField}' as bigint) >= @s AND CAST(data ->> '{timeField}' as bigint) < @e "
                + "AND data ->> 'ProjectId' = @p AND data ->> 'Fingerprint' = @fp "
                + "GROUP BY 1";
            try
            {
                await using var cmd = new NpgsqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("p", projectId.ToString());
                cmd.Parameters.AddWithValue("fp", fingerprint);
                cmd.Parameters.AddWithValue("s", window.StartUnixNano);
                cmd.Parameters.AddWithValue("e", window.EndUnixNano);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var n = reader.GetInt64(1);
                    if (!reader.IsDBNull(0) && Guid.TryParse(reader.GetString(0), out var env))
                        byEnv[env] = byEnv.GetValueOrDefault(env) + n;
                    else
                        unassigned += n;
                }
            }
            catch (PostgresException ex) when (ex.SqlState == "42P01")
            {
                // No documents of this kind written yet.
            }
        }

        var result = byEnv.Select(kv => new EnvironmentCount(kv.Key, kv.Value)).ToList();
        if (unassigned > 0)
            result.Add(new EnvironmentCount(null, unassigned));
        return result.OrderByDescending(c => c.Count).ThenBy(c => c.EnvironmentId is null).ThenBy(c => c.EnvironmentId).ToList();
    }

    public async Task<IReadOnlyList<string>?> GetExceptionStacktracesAsync(Guid projectId, Guid versionId, int limit = 200, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 1000);
        // Distinct stacks, newest first, deduplicated in the database so one noisy error cannot crowd out the
        // rest, and occurrences without a captured stack never count against the limit. The VersionId cast
        // matches the Marten computed index on that field.
        const string sql = """
            SELECT estack FROM (
              SELECT data -> 'Attributes' ->> 'exception.stacktrace' AS estack, (data ->> 'StartUnixNano')::bigint AS at_nano
              FROM observer.mt_doc_ingestedspan
              WHERE CAST(data ->> 'VersionId' as uuid) = @v AND CAST(data ->> 'ProjectId' as uuid) = @p
              UNION ALL
              SELECT data -> 'Attributes' ->> 'exception.stacktrace' AS estack, (data ->> 'TimeUnixNano')::bigint AS at_nano
              FROM observer.mt_doc_ingestedlog
              WHERE CAST(data ->> 'VersionId' as uuid) = @v AND CAST(data ->> 'ProjectId' as uuid) = @p
            ) t
            WHERE estack IS NOT NULL AND btrim(estack) <> ''
            GROUP BY estack
            ORDER BY max(at_nano) DESC
            LIMIT @n
            """;
        var stacks = new List<string>();
        try
        {
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("p", projectId);
            cmd.Parameters.AddWithValue("v", versionId);
            cmd.Parameters.AddWithValue("n", limit);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                stacks.Add(reader.GetString(0));
        }
        catch (PostgresException ex) when (ex.SqlState == "42P01")
        {
            // A telemetry table not created yet (Marten creates it on first write): nothing captured.
        }
        return stacks;
    }

    public async Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var q = session.Query<IngestedMetric>()
            .Where(m => m.ProjectId == projectId
                && m.TimeUnixNano >= window.StartUnixNano && m.TimeUnixNano < window.EndUnixNano);
        if (environmentId is Guid env) q = q.Where(m => m.EnvironmentId == env);
        if (versionId is Guid ver) q = q.Where(m => m.VersionId == ver);
        var points = await q.ToListAsync(ct);
        return points
            .GroupBy(m => (m.Name, m.ServiceId))
            .Select(g => g.OrderByDescending(m => m.TimeUnixNano).First())
            .Select(m => new MetricLatest(m.Name, m.ServiceId, m.Value, m.TimeUnixNano))
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        buckets = Math.Clamp(buckets, 1, 500);
        await using var session = _store.QuerySession();
        var q = session.Query<IngestedMetric>()
            .Where(m => m.ProjectId == projectId && m.Name == name
                && m.TimeUnixNano >= window.StartUnixNano && m.TimeUnixNano < window.EndUnixNano);
        if (serviceId is Guid svc) q = q.Where(m => m.ServiceId == svc);
        if (environmentId is Guid env) q = q.Where(m => m.EnvironmentId == env);
        if (versionId is Guid ver) q = q.Where(m => m.VersionId == ver);
        var points = await q.ToListAsync(ct);

        var width = BucketWidth(window, buckets);
        var last = new double?[buckets];
        var lastAt = new long[buckets];
        foreach (var m in points)
        {
            // A non-finite point (NaN, +/-Infinity) has no place on a chart: it is skipped, never the bucket's value
            // (TOBS-149). The latest read still reports it as the newest value.
            if (!double.IsFinite(m.Value))
                continue;
            var b = BucketIndex(m.TimeUnixNano, window.StartUnixNano, width, buckets);
            if (last[b] is null || m.TimeUnixNano >= lastAt[b]) { last[b] = m.Value; lastAt[b] = m.TimeUnixNano; }
        }
        var series = new List<MetricBucket>(buckets);
        for (var i = 0; i < buckets; i++)
            series.Add(new MetricBucket(window.StartUnixNano + (long)i * width, last[i] ?? 0));
        return series;
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }

    // The common rollup query scope (project, bucket window, optional service), bound by AddScope.
    internal static string RollupScope(bool hasService) =>
        "project_id = @p AND bucket_start >= @s AND bucket_start < @e" + (hasService ? " AND service_id = @svc" : "");

    // Bind the common rollup query scope: project, window, and optional service filter.
    private static void AddScope(NpgsqlCommand cmd, SpanQuery q)
    {
        cmd.Parameters.AddWithValue("p", q.ProjectId);
        cmd.Parameters.AddWithValue("s", q.Window.StartUnixNano);
        cmd.Parameters.AddWithValue("e", q.Window.EndUnixNano);
        if (q.ServiceId is Guid svc) cmd.Parameters.AddWithValue("svc", svc);
    }

    internal static long BucketWidth(TimeWindow w, int buckets) => Math.Max(1, (w.EndUnixNano - w.StartUnixNano) / buckets);
    internal static int BucketIndex(long t, long start, long width, int buckets) =>
        (int)Math.Clamp((t - start) / width, 0, buckets - 1);

    public async Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var span = await session.Query<IngestedSpan>()
            .Where(s => s.ProjectId == projectId && s.Fingerprint != null && s.Fingerprint != "" && s.TraceId == traceId)
            .OrderByDescending(s => s.StartUnixNano)
            .FirstOrDefaultAsync(ct);
        var log = await session.Query<IngestedLog>()
            .Where(l => l.ProjectId == projectId && l.Fingerprint != null && l.Fingerprint != "" && l.TraceId == traceId)
            .OrderByDescending(l => l.TimeUnixNano)
            .FirstOrDefaultAsync(ct);

        var spanOcc = span is null ? null : FromSpan(span);
        var logOcc = log is null ? null : FromLog(log);
        if (spanOcc is null) return logOcc;
        if (logOcc is null) return spanOcc;
        return spanOcc.AtUnixNano >= logOcc.AtUnixNano ? spanOcc : logOcc;
    }

    private static IssueOccurrence FromSpan(IngestedSpan s) => new(
        "span", s.StartUnixNano, s.TraceId, s.SpanId, Session(s.Attributes), s.ServiceId, s.Fingerprint);

    private static IssueOccurrence FromLog(IngestedLog l) => new(
        "log", l.TimeUnixNano, l.TraceId, l.SpanId, Session(l.Attributes), l.ServiceId, l.Fingerprint);

    // The browser-minted correlation key, when present on the occurrence.
    private static string? Session(IReadOnlyDictionary<string, string> attrs) =>
        attrs.TryGetValue("tamp.session.id", out var v) ? v : null;

    private static IQueryable<IngestedSpan> WindowedSpans(IQuerySession session, SpanQuery query)
    {
        var q = session.Query<IngestedSpan>()
            .Where(s => s.ProjectId == query.ProjectId
                && s.StartUnixNano >= query.Window.StartUnixNano
                && s.StartUnixNano < query.Window.EndUnixNano);
        if (query.ServiceId is Guid serviceId)
            q = q.Where(s => s.ServiceId == serviceId);
        if (query.EnvironmentId is Guid envId)
            q = q.Where(s => s.EnvironmentId == envId);
        if (query.VersionId is Guid verId)
            q = q.Where(s => s.VersionId == verId);
        return q;
    }

    /// <summary>Nearest-rank percentile over an ascending-sorted array.</summary>
    private static double Percentile(long[] sortedAscending, double percentile)
    {
        var rank = (int)Math.Ceiling(percentile / 100.0 * sortedAscending.Length);
        var index = Math.Clamp(rank - 1, 0, sortedAscending.Length - 1);
        return sortedAscending[index];
    }
}
