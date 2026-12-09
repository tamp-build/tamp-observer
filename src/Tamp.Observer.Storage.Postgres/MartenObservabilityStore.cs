using Marten;
using Marten.Linq.MatchesSql;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The Postgres/Marten translator for <see cref="IObservabilityStore"/> (ADR 0006). This is the
/// baseline provider. Point and recent-slice reads translate cleanly to Marten LINQ; the analytical
/// percentile/top-N reductions are computed here for the baseline tier. A columnar provider
/// (DuckDB/ClickHouse) instead pushes these down natively (a sorted-array percentile and <c>GROUP BY</c>), which
/// is exactly why the interface is capability-based intent, not shared SQL. Every tier computes the same
/// nearest-rank percentile (<see cref="NearestRank"/>, TOBS-143).
/// </summary>
public sealed class MartenObservabilityStore(IDocumentStore store, string connectionString) : IObservabilityStore
{
    private readonly IDocumentStore _store = store;
    private readonly string _connectionString = connectionString;

    /// <summary>The percentiles <see cref="GetLatencyPercentilesAsync"/> reports, in the order it reports them.</summary>
    internal static readonly int[] RawPercentiles = [50, 95, 99];

    /// <summary>The fraction Postgres's <c>percentile_disc</c> is given for a percentile: the double nearest
    /// <c>percent / 100</c>, exactly as the literal would be.</summary>
    internal static double DiscFraction(int percent) => percent / 100.0;

    public async Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default)
    {
        // Nearest-rank (TOBS-143), computed in the database (TOBS-176): one aggregate row comes back however many spans
        // the window holds, rather than every span document. percentile_disc(f) returns the value at 1-based rank
        // ceil(f * n) (at least 1) in double arithmetic. For 0.5, 0.95 and 0.99 that is exactly NearestRank.Rank's
        // integer ceil(percent * n / 100): each double sits at or just below its decimal, so f * n never rounds up
        // past an integer, and the error is far too small to cross one from above. PercentileDiscRankTests holds the
        // two definitions to the same rank for every count up to ten million.
        // The time predicate is written as Marten's computed index on the time field is.
        var sql = "SELECT COUNT(*), COUNT(*) FILTER (WHERE CAST(data ->> 'StatusCode' as integer) = 2), "
            + "percentile_disc(@f) WITHIN GROUP (ORDER BY CAST(data ->> 'DurationNano' as bigint)) "
            + $"FROM {ObserverStoreConfiguration.SchemaName}.mt_doc_ingestedspan "
            + "WHERE CAST(data ->> 'StartUnixNano' as bigint) >= @s AND CAST(data ->> 'StartUnixNano' as bigint) < @e "
            + "AND data ->> 'ProjectId' = @p "
            + (query.ServiceId is not null ? "AND data ->> 'ServiceId' = @svc " : "")
            + (query.EnvironmentId is not null ? "AND data ->> 'EnvironmentId' = @env " : "")
            + (query.VersionId is not null ? "AND data ->> 'VersionId' = @ver " : "");
        try
        {
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("f", RawPercentiles.Select(DiscFraction).ToArray());
            cmd.Parameters.AddWithValue("p", query.ProjectId.ToString());
            cmd.Parameters.AddWithValue("s", query.Window.StartUnixNano);
            cmd.Parameters.AddWithValue("e", query.Window.EndUnixNano);
            if (query.ServiceId is Guid svc) cmd.Parameters.AddWithValue("svc", svc.ToString());
            if (query.EnvironmentId is Guid env) cmd.Parameters.AddWithValue("env", env.ToString());
            if (query.VersionId is Guid ver) cmd.Parameters.AddWithValue("ver", ver.ToString());
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct) || reader.GetInt64(0) == 0)
                return new LatencyPercentiles(0, 0, 0, 0);
            var values = reader.GetFieldValue<long[]>(2);
            return new LatencyPercentiles(reader.GetInt64(0), values[0], values[1], values[2], reader.GetInt64(1));
        }
        catch (PostgresException ex) when (ex.SqlState == "42P01")
        {
            // No span documents written yet: nothing to rank.
            return new LatencyPercentiles(0, 0, 0, 0);
        }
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
        var byOp = new Dictionary<string, (long[] Counts, long[] Errors, long[][] Lat, long[] Max, long Total)>(StringComparer.Ordinal);
        await WithLatMaxFallbackAsync(latMax => RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            byOp.Clear();
            var sql = "SELECT operation, bucket_start, count, error_count, lat_hist, lat_max FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.OperationTable, "operation, bucket_start, count, error_count, lat_hist, " + latMax,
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
                    agg = (new long[buckets], new long[buckets], new long[buckets][], new long[buckets], 0);
                    for (var i = 0; i < buckets; i++) agg.Lat[i] = LatencyHistogram.Empty();
                    byOp[op] = agg;
                }
                agg.Counts[b] += count;
                agg.Errors[b] += reader.GetInt64(3);
                LatencyHistogram.AddInto(agg.Lat[b], reader.GetFieldValue<long[]>(4));
                agg.Max[b] = Math.Max(agg.Max[b], reader.GetInt64(5));
                byOp[op] = agg with { Total = agg.Total + count };
            }
        }));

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
        // The same order on every tier (TOBS-143): spans by start, then span id, then document id; logs by time, then
        // document id. A uuid sorts as its canonical text does, so the order is the one the other tiers produce.
        await using var session = _store.QuerySession();
        var spans = await session.Query<IngestedSpan>()
            .Where(s => s.ProjectId == projectId && s.TraceId == traceId)
            .OrderBy(s => s.StartUnixNano).ThenBy(s => s.SpanId).ThenBy(s => s.Id)
            .ToListAsync(ct);
        var logs = await session.Query<IngestedLog>()
            .Where(l => l.ProjectId == projectId && l.TraceId == traceId)
            .OrderBy(l => l.TimeUnixNano).ThenBy(l => l.Id)
            .ToListAsync(ct);
        return new TraceView(spans, logs);
    }

    public async Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var q = Narrow(session.Query<IngestedLog>()
            .Where(l => l.ProjectId == query.ProjectId
                && l.TimeUnixNano >= query.Window.StartUnixNano
                && l.TimeUnixNano < query.Window.EndUnixNano), query);
        if (query.Before is { } before)
        {
            // Keyset on (time, id) (TOBS-150): strictly before the last row served, so rows sharing its nanosecond are
            // neither skipped nor repeated. The plain time bound keeps the time index in play.
            var (t, id) = (before.TimeUnixNano, before.Id);
            q = q.Where(l => l.TimeUnixNano <= t);
            q = q.Where(l => l.TimeUnixNano < t || l.MatchesSql("d.id < ?", id));
        }
        // Ties on time break on the document id, the same way on every tier (TOBS-143).
        var ordered = query.Ascending
            ? q.OrderBy(l => l.TimeUnixNano).ThenBy(l => l.Id)
            : q.OrderByDescending(l => l.TimeUnixNano).ThenByDescending(l => l.Id);
        return await ordered.Take(query.Limit <= 0 ? 200 : query.Limit).ToListAsync(ct);
    }

    public async Task<LogTailPage> TailLogsAsync(LogTailQuery query, CancellationToken ct = default)
    {
        await using var session = _store.QuerySession();
        var logs = await TailQuery(session, query).ToListAsync(ct);
        if (logs.Count == 0)
            return new LogTailPage(logs, null);
        // The last row's received time as Postgres holds it: timestamptz keeps microseconds and rounds anything finer,
        // so the value the document carries may sit a fraction of a microsecond away from the one the order used.
        var last = logs[^1];
        var table = session.DocumentStore.Options.FindOrResolveDocumentType(typeof(IngestedLog)).TableName.QualifiedName;
        await using var conn = await OpenAsync(ct);
        await using var cmd = new NpgsqlCommand($"SELECT (data ->> 'ReceivedAt')::timestamptz FROM {table} WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", last.Id);
        var received = (DateTime)(await cmd.ExecuteScalarAsync(ct))!;
        return new LogTailPage(logs, new LogReceipt((received.Ticks - DateTime.UnixEpoch.Ticks) / 10, last.Id));
    }

    /// <summary>The live-tail read (TOBS-150): received strictly after the position, in received order. Marten compares
    /// and sorts a <see cref="DateTimeOffset"/> member as timestamptz through the same expression its index on
    /// ReceivedAt is built over, so the bound is an index range. Exposed for the index test.</summary>
    internal static IQueryable<IngestedLog> TailQuery(IQuerySession session, LogTailQuery query)
    {
        var (from, id) = (query.After.ReceivedAt, query.After.Id);
        var q = Narrow(session.Query<IngestedLog>().Where(l => l.ProjectId == query.ProjectId && l.ReceivedAt >= from),
            query.Filters);
        q = q.Where(l => l.ReceivedAt > from || l.MatchesSql("d.id > ?", id));
        return q.OrderBy(l => l.ReceivedAt).ThenBy(l => l.Id).Take(query.Limit <= 0 ? 200 : query.Limit);
    }

    // The explorer's narrowing filters, shared by the window read and the tail.
    private static IQueryable<IngestedLog> Narrow(IQueryable<IngestedLog> q, LogQuery query)
    {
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
        return q;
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

        // Served from the issue/session dedup set the rollup maintains (TOBS-25) and its backfill twin (TOBS-74):
        // distinct fingerprints per session. The same set backs the issue list's per-issue session count, which adds
        // the twin too, so the two views agree once history is backfilled (TOBS-143).
        async Task Read(bool withBackfill)
        {
            counts.Clear();
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                "SELECT session_id, COUNT(DISTINCT fingerprint) FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.SessionTable, "session_id, fingerprint",
                    "project_id = @p AND session_id = ANY(@ids)", withBackfill)
                + " u GROUP BY session_id", conn);
            cmd.Parameters.AddWithValue("p", projectId);
            cmd.Parameters.AddWithValue("ids", sessionIds.ToArray());
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                counts[reader.GetString(0)] = (int)reader.GetInt64(1);
        }

        try
        {
            await Read(withBackfill: true);
        }
        catch (PostgresException ex) when (ex.SqlState == "42P01")
        {
            // The twin is missing (TOBS-79): count from the live set alone. If that is missing too, the rollup schema
            // is not created yet (fresh install before the evaluator ran): the count is unknown, not zero.
            try { await Read(withBackfill: false); }
            catch (PostgresException ex2) when (ex2.SqlState == "42P01") { return null; }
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
        var max = new long[buckets];

        // Served from the materialized rollup (TOBS-25) and its backfill twin (TOBS-74): fold the dense 60s rollup
        // buckets into the requested output buckets and derive p95 per output bucket from the summed latency histogram,
        // bounded by the slowest span the bucket saw (TOBS-143).
        await WithLatMaxFallbackAsync(latMax => RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            Array.Clear(counts);
            Array.Clear(errors);
            Array.Clear(bytes);
            Array.Clear(max);
            for (var i = 0; i < buckets; i++) lat[i] = LatencyHistogram.Empty();
            var sql = "SELECT bucket_start, event_count, error_count, bytes, lat_hist, lat_max FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.SignalTable, "bucket_start, event_count, error_count, bytes, lat_hist, " + latMax,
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
                max[b] = Math.Max(max[b], reader.GetInt64(5));
            }
        }));
        // A rollup table not created yet (fresh install before the evaluator's first run) leaves the series empty.

        var list = new List<SeriesBucket>(buckets);
        for (var i = 0; i < buckets; i++)
            list.Add(new SeriesBucket(
                query.Window.StartUnixNano + (long)i * width, counts[i], errors[i],
                (long)LatencyHistogram.Percentile(lat[i], 0.95, max[i]), bytes[i]));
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

    // Both metric reads reduce with MetricReadings, the definition every tier shares (TOBS-155, TOBS-158), so instances
    // and attribute sets combine the same here as on DuckDB. The database hands over only the rows the reduction uses
    // (TOBS-163): each series' newest points, per bucket for the series read, every point tied at that instant kept
    // (rank, not DISTINCT ON, so a redelivery still averages). The series read starts the staleness interval early, so a
    // series live at the window start counts in the first buckets. The filter bar's Environment and Version (TOBS-141)
    // narrow the rows before they are ranked, so the newest point is the newest one in scope.
    public async Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) =>
        MetricReadings.Latest(await LatestMetricPointsAsync(projectId, window, environmentId, versionId, ct));

    public async Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) =>
        MetricReadings.Series(
            await MetricSeriesPointsAsync(projectId, name, window, buckets, serviceId, environmentId, versionId, ct), window, buckets);

    // The Environment and Version narrowing of a metric read (TOBS-141), as text compared with the stored ids.
    private static string MetricScopeSql(Guid? environmentId, Guid? versionId) =>
        (environmentId is null ? "" : " AND data ->> 'EnvironmentId' = @env")
        + (versionId is null ? "" : " AND data ->> 'VersionId' = @ver");

    private static void BindMetricScope(NpgsqlCommand cmd, Guid? environmentId, Guid? versionId)
    {
        if (environmentId is Guid env) cmd.Parameters.AddWithValue("env", env.ToString());
        if (versionId is Guid ver) cmd.Parameters.AddWithValue("ver", ver.ToString());
    }

    // The metric table, and the time and series of a row as Marten's computed indexes write them.
    private const string MetricTable = ObserverStoreConfiguration.SchemaName + ".mt_doc_ingestedmetric";
    private const string MetricTime = "CAST(data ->> 'TimeUnixNano' as bigint)";
    private const string MetricSeries = "data ->> 'ServiceId', data ->> 'EnvironmentId', data ->> 'InstanceId', data -> 'Attributes'";

    /// <summary>The rows <see cref="GetLatestMetricsAsync"/> reduces: per metric name and series, the points at its newest
    /// instant in the window, so at most one row per series unless an export was stored twice.</summary>
    internal Task<List<StoredMetricPoint>> LatestMetricPointsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default) =>
        ReadMetricPointsAsync($"""
            SELECT data FROM (
                SELECT data, rank() OVER (PARTITION BY data ->> 'Name', {MetricSeries} ORDER BY {MetricTime} DESC) AS r
                FROM {MetricTable}
                WHERE CAST(data ->> 'ProjectId' as uuid) = @p AND {MetricTime} >= @s AND {MetricTime} < @e{MetricScopeSql(environmentId, versionId)}
            ) latest WHERE r = 1
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("p", projectId);
                cmd.Parameters.AddWithValue("s", window.StartUnixNano);
                cmd.Parameters.AddWithValue("e", window.EndUnixNano);
                BindMetricScope(cmd, environmentId, versionId);
            }, ct);

    /// <summary>The rows <see cref="GetMetricSeriesAsync"/> reduces: per series, the finite points at its newest finite
    /// instant in each bucket and in the staleness interval before the window (bucket -1), so at most series times
    /// (buckets + 1) rows unless an export was stored twice. A non-finite value is stored as a JSON string (TOBS-149),
    /// every finite one as a number, and a series skips non-finite points, so they are left out before ranking.</summary>
    internal Task<List<StoredMetricPoint>> MetricSeriesPointsAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        var (count, width) = MetricReadings.Bucketing(window, buckets);
        var bucket = $"CASE WHEN {MetricTime} < @s THEN -1 ELSE LEAST(({MetricTime} - @s) / @w, @last) END";
        return ReadMetricPointsAsync($"""
            SELECT data FROM (
                SELECT data, rank() OVER (PARTITION BY {MetricSeries}, {bucket} ORDER BY {MetricTime} DESC) AS r
                FROM {MetricTable}
                WHERE CAST(data ->> 'ProjectId' as uuid) = @p AND data ->> 'Name' = @name
                  AND {MetricTime} >= @from AND {MetricTime} < @e AND jsonb_typeof(data -> 'Value') = 'number'
                  {(serviceId is null ? "" : "AND CAST(data ->> 'ServiceId' as uuid) = @svc")}{MetricScopeSql(environmentId, versionId)}
            ) latest WHERE r = 1
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("p", projectId);
                cmd.Parameters.AddWithValue("name", name);
                cmd.Parameters.AddWithValue("from", window.StartUnixNano - MetricReadings.StalenessNano);
                cmd.Parameters.AddWithValue("s", window.StartUnixNano);
                cmd.Parameters.AddWithValue("e", window.EndUnixNano);
                cmd.Parameters.AddWithValue("w", width);
                cmd.Parameters.AddWithValue("last", (long)count - 1);
                if (serviceId is Guid svc) cmd.Parameters.AddWithValue("svc", svc);
                BindMetricScope(cmd, environmentId, versionId);
            }, ct);
    }

    // The documents are read back through Marten's own serializer, exactly as a LINQ query reads them.
    private async Task<List<StoredMetricPoint>> ReadMetricPointsAsync(string sql, Action<NpgsqlCommand> bind, CancellationToken ct)
    {
        var serializer = _store.Options.Serializer();
        var points = new List<StoredMetricPoint>();
        try
        {
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            bind(cmd);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                points.Add(Stored(serializer.FromJson<IngestedMetric>(reader, 0)));
        }
        catch (PostgresException ex) when (ex.SqlState == "42P01")
        {
            // No metric written yet (Marten creates the table on first write): nothing to read.
        }
        return points;
    }

    // Read the latency maximum (TOBS-143) where the rollup has it. An API upgraded before the evaluator's schema
    // ensure added the column (TOBS-79) reads it as 0, "not recorded", which never clamps a percentile. The missing
    // column is reported while the statement is planned, before any row is read.
    private static async Task WithLatMaxFallbackAsync(Func<string, Task> read)
    {
        try { await read("lat_max"); }
        catch (PostgresException ex) when (ex.SqlState == "42703")
        {
            await read("0::bigint AS lat_max");
        }
    }

    private static StoredMetricPoint Stored(IngestedMetric m) => new(
        m.Name, m.ServiceId, m.Value, m.TimeUnixNano, m.Kind,
        MetricReadings.SeriesKey(m.EnvironmentId?.ToString(), m.InstanceId, m.Attributes));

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
}
