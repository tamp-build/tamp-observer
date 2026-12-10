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
        var (sql, bind) = LatencyQuery(query);
        try
        {
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            bind(cmd);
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
        // Served from the operation rollup (TOBS-25) and its backfill twin (TOBS-74): calls/errors per operation over
        // the window, summed here and ranked by the order every tier shares (TOBS-172), not in the database's collation.
        // Narrowed by the query's Environment and Version, which the rollup is keyed by (TOBS-161).
        var rows = new List<(string, long, long)>();
        await RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            rows.Clear();
            var sql = "SELECT operation, SUM(count), SUM(error_count) FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.OperationTable, "operation, count, error_count", RollupScope(query), withBackfill)
                + " u GROUP BY operation";
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            AddScope(cmd, query);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                rows.Add((reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2)));
        });
        return OperationStat.Top(rows, limit);
    }

    public async Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default)
    {
        // Per (operation, rollup bucket) rows, folded into the requested output buckets by the fold every tier shares
        // (TOBS-165); the top operations by total calls.
        var fold = new OperationSeriesFold(query.Window, buckets);
        await WithLatMaxFallbackAsync(latMax => RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            fold = new OperationSeriesFold(query.Window, buckets);
            var sql = "SELECT operation, bucket_start, count, error_count, lat_hist, lat_max FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.OperationTable, "operation, bucket_start, count, error_count, lat_hist, " + latMax,
                    RollupScope(query), withBackfill)
                + " u";
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            AddScope(cmd, query);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                fold.Add(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3),
                    reader.GetFieldValue<long[]>(4), reader.GetInt64(5));
        }));
        return fold.Top(limit);
    }

    public async Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default)
    {
        // Error occurrences only: the evaluator stamps a fingerprint on exactly the spans it projected into an Issue.
        // An empty fingerprint belongs to no Issue (TOBS-76/77), so "has a fingerprint" means non-empty everywhere.
        // Grouped in the database (one row per operation and fingerprint, never one per span), so a long window on a
        // busy project costs a GROUP BY rather than a large read; the top-per-operation pick is shared with DuckDB.
        var (sql, bind) = OperationIssuesQuery(query);
        var rows = new List<(string, string, long)>();
        try
        {
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            bind(cmd);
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

    /// <summary>The SQL and parameters of <see cref="GetLatencyPercentilesAsync"/>. Exposed for the index test.</summary>
    internal static (string Sql, Action<NpgsqlCommand> Bind) LatencyQuery(SpanQuery query) =>
        ("SELECT COUNT(*), COUNT(*) FILTER (WHERE CAST(data ->> 'StatusCode' as integer) = 2), "
            + "percentile_disc(@f) WITHIN GROUP (ORDER BY CAST(data ->> 'DurationNano' as bigint)) "
            + $"FROM {SpanTable} WHERE {SpanWindowScope(query)}",
            cmd =>
            {
                cmd.Parameters.AddWithValue("f", RawPercentiles.Select(DiscFraction).ToArray());
                BindSpanWindowScope(cmd, query);
            });

    /// <summary>The SQL and parameters of <see cref="GetOperationIssuesAsync"/>. "Has a fingerprint" implies the condition of
    /// the (project, fingerprint, start) index, and the statistics on the fingerprint expression (TelemetryIndexes,
    /// TOBS-204) tell the planner how few spans it keeps, so an unnarrowed read goes through that index and visits the
    /// window's error spans rather than all of them. Exposed for the index test.</summary>
    internal static (string Sql, Action<NpgsqlCommand> Bind) OperationIssuesQuery(SpanQuery query) =>
        ($"SELECT data ->> 'Name', data ->> 'Fingerprint', COUNT(*) FROM {SpanTable} WHERE {SpanWindowScope(query)} "
            + "AND data ->> 'Fingerprint' IS NOT NULL AND data ->> 'Fingerprint' <> '' "
            + "AND data ->> 'Name' IS NOT NULL "
            + "GROUP BY 1, 2",
            cmd => BindSpanWindowScope(cmd, query));

    private const string SpanTable = ObserverStoreConfiguration.SchemaName + "." + TelemetryIndexes.SpanTable;

    /// <summary>
    /// The scope of the span document reads (the percentiles and the operation issues): the spans that started in the
    /// window, the time written as Marten's StartUnixNano index and the (project, start) index are built over it, and
    /// the project, service, environment and version compared as uuid (TOBS-202), the way Marten compares a Guid member
    /// and builds its ServiceId and VersionId indexes, so a narrowed read can use them. Compared as text, as they were,
    /// no index matched. Every stored id is a Guid Marten wrote, so the rows selected are the same. The DuckDB tier
    /// pushes the same expressions into Postgres (its PgSpanWhere).
    /// </summary>
    private static string SpanWindowScope(SpanQuery q) =>
        $"{TelemetryIndexes.SpanStart} >= @s AND {TelemetryIndexes.SpanStart} < @e AND {TelemetryIndexes.Project} = @p"
        + (q.ServiceId is not null ? $" AND {TelemetryIndexes.Uuid("ServiceId")} = @svc" : "")
        + RawDimensionScope(q.EnvironmentId, q.VersionId);

    /// <summary>
    /// The Environment and Version narrowing of a raw span, log or metric read (TOBS-141, TOBS-161), bound by
    /// <see cref="AddDimensions"/>: each compared as uuid (TOBS-202, TOBS-203), the expression Marten writes for a Guid
    /// member and builds its VersionId index over. Compared as text, no index built over the member could match. Every
    /// stored id is a Guid Marten wrote (or null, which neither comparison selects), so the rows selected are the same.
    /// The DuckDB pushdown writes the same expressions (its PgDimensions).
    /// </summary>
    private static string RawDimensionScope(Guid? environmentId, Guid? versionId) =>
        (environmentId is not null ? $" AND {TelemetryIndexes.Uuid("EnvironmentId")} = @env" : "")
        + (versionId is not null ? $" AND {TelemetryIndexes.Uuid("VersionId")} = @ver" : "");

    private static void BindSpanWindowScope(NpgsqlCommand cmd, SpanQuery q)
    {
        cmd.Parameters.AddWithValue("p", q.ProjectId);
        cmd.Parameters.AddWithValue("s", q.Window.StartUnixNano);
        cmd.Parameters.AddWithValue("e", q.Window.EndUnixNano);
        if (q.ServiceId is Guid svc) cmd.Parameters.AddWithValue("svc", svc);
        AddDimensions(cmd, q.EnvironmentId, q.VersionId);
    }

    public async Task<IReadOnlyDictionary<string, long>> GetEnvironmentFingerprintCountsAsync(
        Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default)
    {
        if (environmentIds.Count == 0)
            return new EnvironmentFingerprintCounts();
        // Grouped in the database over both signals' error occurrences, so only one row per fingerprint comes back. An
        // empty fingerprint belongs to no Issue (TOBS-76/77).
        var counts = new EnvironmentFingerprintCounts();
        await using var conn = await OpenAsync(ct);
        foreach (var table in new[] { TelemetryIndexes.SpanTable, TelemetryIndexes.LogTable })
        {
            var (sql, bind) = EnvironmentFingerprintCountsQuery(table, projectId, environmentIds);
            try
            {
                await using var cmd = new NpgsqlCommand(sql, conn);
                bind(cmd);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                    counts.Tally(reader.GetString(0), reader.GetInt64(1));
            }
            catch (PostgresException ex) when (ex.SqlState == "42P01")
            {
                // No documents of this kind written yet.
            }
        }
        return counts;
    }

    /// <summary>
    /// The SQL and parameters of <see cref="GetEnvironmentFingerprintCountsAsync"/> on one telemetry table (unqualified).
    /// The project and the environments compare as uuid (TOBS-203), as Marten compares a Guid member, so the read is a
    /// range over one of the project-leading indexes (TelemetryIndexes, TOBS-201) and visits this project's rows only.
    /// Compared as text, as they were, no project index matched. The predicate implies the condition ("has a
    /// fingerprint") of the (project, fingerprint, time) index, and the statistics on the fingerprint expression
    /// (TelemetryIndexes, TOBS-204) tell the planner how few rows that keeps, so it reads through that index and visits
    /// only the project's error occurrences. Every stored id is a Guid Marten wrote, so the rows selected are the same.
    /// Exposed for the index test.
    /// </summary>
    internal static (string Sql, Action<NpgsqlCommand> Bind) EnvironmentFingerprintCountsQuery(
        string table, Guid projectId, IReadOnlyCollection<Guid> environmentIds) =>
        ($"SELECT data ->> 'Fingerprint', COUNT(*) FROM {ObserverStoreConfiguration.SchemaName}.{table} "
            + $"WHERE {TelemetryIndexes.Project} = @p AND {TelemetryIndexes.Uuid("EnvironmentId")} = ANY(@envs) "
            + "AND data ->> 'Fingerprint' IS NOT NULL AND data ->> 'Fingerprint' <> '' GROUP BY 1",
            cmd =>
            {
                cmd.Parameters.AddWithValue("p", projectId);
                cmd.Parameters.AddWithValue("envs", environmentIds.ToArray());
            });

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

    // The window read is one project's logs in a window, newest (or oldest) first: Marten compares the project as a uuid
    // cast and the time as a bigint cast, the expressions the (project, time) index is built over (TelemetryIndexes,
    // TOBS-201), so a page is a walk along that index over this project's rows only.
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

    /// <summary>
    /// The live-tail read (TOBS-150): the project's logs received strictly after the position, in received order, then
    /// id order. Over the expressions the (project, received) index is built over (TelemetryIndexes, TOBS-188), so a poll
    /// is a walk along that index over this project's rows only, not along the ReceivedAt index every project shares.
    /// Exposed for the index test.
    /// <para>TOBS-205: the project is bounded as a range from itself to itself (<see cref="TailAfterSql"/>) rather than
    /// by an equality, and the rows are ordered by project, received and id. That selects and orders exactly what "this
    /// project, by received then id" does, and Postgres estimates the range as it estimates the equality, but it no
    /// longer treats the project as a constant. With an equality it dropped the project from the order, the ReceivedAt
    /// index then served the order as well as the project index did, and since that index follows insert order it scored
    /// cheaper: a project holding a large share of the table that had stopped sending walked every row received since its
    /// last (2515 rows visited to serve 10, LogTailSkew). Ordered by the project first, only an index leading with the
    /// project serves the order; the ReceivedAt index would have to read and sort every row received since the cursor,
    /// and is costed so. The position is one row comparison over (received, id), which the (project, received) index
    /// starts its walk at.</para>
    /// <para>Not a row comparison over (project, received, id): Postgres estimates a row comparison by its first column
    /// alone, here "project greater than this one", which is near nothing for the project with the greatest id, and the
    /// plans then flipped with where a project's id happened to sort (measured: a whole-project read instead of a page).</para>
    /// </summary>
    internal static IQueryable<IngestedLog> TailQuery(IQuerySession session, LogTailQuery query)
    {
        var (from, id) = (query.After.ReceivedAt, query.After.Id);
        var q = Narrow(session.Query<IngestedLog>()
            .Where(l => l.MatchesSql(TailAfterSql, query.ProjectId, query.ProjectId, from, id)), query.Filters);
        return q.OrderBySql(TelemetryIndexes.Project).ThenBySql(TelemetryIndexes.LogReceived).ThenBySql("d.id")
            .Take(query.Limit <= 0 ? 200 : query.Limit);
    }

    /// <summary>A tail poll's project and position (<see cref="TailQuery"/>): the project as a range from itself to
    /// itself, and after (received, id). The id compares as uuid, which orders as its lowercase text does (TOBS-143).</summary>
    private const string TailAfterSql =
        $"{TelemetryIndexes.Project} >= ? AND {TelemetryIndexes.Project} <= ? AND ({TelemetryIndexes.LogReceived}, d.id) > (?, ?)";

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

    // The occurrence reads by fingerprint or session (here, the exception and the session reads below) are served by the
    // (project, fingerprint, time) and (project, session, time) indexes (TelemetryIndexes, TOBS-201): Marten writes the
    // indexed expressions, and its predicates imply the indexes' conditions (a fingerprint and a session are present), so
    // the newest occurrence is the first entry of a range rather than a walk back over every project's rows.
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
        // Served from the materialized rollup (TOBS-25) and its backfill twin (TOBS-74): the dense 60s rollup buckets
        // folded into the requested output buckets by the fold every tier shares (TOBS-165), with the p95 per output
        // bucket from the summed latency histogram, bounded by the slowest span the bucket saw (TOBS-143). A rollup table
        // not created yet (fresh install before the evaluator's first run) leaves the series empty.
        var fold = new SeriesFold(query.Window, buckets);
        await WithLatMaxFallbackAsync(latMax => RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            fold = new SeriesFold(query.Window, buckets);
            var sql = "SELECT bucket_start, event_count, error_count, bytes, lat_hist, lat_max FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.SignalTable, "bucket_start, event_count, error_count, bytes, lat_hist, " + latMax,
                    "signal = 'span' AND " + RollupScope(query), withBackfill)
                + " u";
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(sql, conn);
            AddScope(cmd, query);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                fold.Add(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetFieldValue<long[]>(4),
                    reader.GetInt64(5), bytes: reader.GetInt64(3));
        }));
        return fold.Series();
    }

    /// <summary>Served from the signal rollup on this same Postgres (TOBS-33).</summary>
    public Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default)
        => RollupReads.IngestHealthSeriesAsync(_connectionString, window, buckets, ct);

    public async Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(
        Guid projectId, TimeWindow window, int buckets, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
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
                + RollupSchema.LiveAndBackfill(RollupSchema.IssueTable, "fingerprint, bucket_start, count",
                    RollupScope(hasService: false) + DimensionScope(environmentId, versionId), withBackfill)
                + " u", conn))
            {
                AddDimensions(cmd, environmentId, versionId);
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
                    "project_id = @p AND last_seen_nano >= @s" + DimensionScope(environmentId, versionId), withBackfill)
                + " u GROUP BY fingerprint, service_id, session_id) pairs "
                + "WHERE last_seen < @e GROUP BY fingerprint", conn))
            {
                AddDimensions(cmd, environmentId, versionId);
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
    /// falls in the window, and the sessions of every such pair are counted once. The Environment and Version narrow the
    /// sightings first (TOBS-161).</summary>
    public async Task<long?> GetIssueSessionCountAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        long count = 0;
        await RollupSchema.ReadWithBackfillFallbackAsync(async withBackfill =>
        {
            await using var conn = await OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                "SELECT COUNT(DISTINCT session_id) FROM ("
                + "SELECT fingerprint, service_id, session_id, MAX(last_seen_nano) AS last_seen FROM "
                + RollupSchema.LiveAndBackfill(RollupSchema.SessionTable, "fingerprint, service_id, session_id, last_seen_nano",
                    "project_id = @p AND last_seen_nano >= @s" + DimensionScope(environmentId, versionId), withBackfill)
                + " u GROUP BY fingerprint, service_id, session_id) pairs "
                + "WHERE last_seen < @e", conn);
            AddDimensions(cmd, environmentId, versionId);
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
        // A log's body is read too, for a Go crash dump (TOBS-248).
        return ExceptionDetail.Of(
            attrs.GetValueOrDefault("exception.type"),
            attrs.GetValueOrDefault("exception.message"),
            attrs.GetValueOrDefault("exception.stacktrace"),
            fromSpan ? null : log!.Body,
            fromSpan ? span!.ServiceId : log!.ServiceId,
            fromSpan ? span!.VersionId : log!.VersionId);
    }

    public async Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(
        Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default)
    {
        // Pushed down as a GROUP BY over the span and log documents (an issue can have many occurrences, so they are
        // never materialized here).
        var byEnv = new Dictionary<Guid, long>();
        long unassigned = 0;
        await using var conn = await OpenAsync(ct);
        foreach (var table in new[] { TelemetryIndexes.SpanTable, TelemetryIndexes.LogTable })
        {
            var (sql, bind) = IssueEnvironmentCountsQuery(table, projectId, fingerprint, window);
            try
            {
                await using var cmd = new NpgsqlCommand(sql, conn);
                bind(cmd);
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

    /// <summary>
    /// The SQL and parameters of <see cref="GetIssueEnvironmentCountsAsync"/> on one telemetry table (unqualified): the
    /// Issue's occurrences in the window, by the row's own event time. The project compares as uuid (TOBS-203) and the
    /// time as the bigint Marten's time index is built over, the expressions of the (project, fingerprint, time) index
    /// (TelemetryIndexes, TOBS-201), so the read is one range over it: the Issue's occurrences in the window and no
    /// other rows. Compared as text, as it was, the project matched no index, and the read walked every project's rows
    /// in the window. Every stored id is a Guid Marten wrote, so the rows selected are the same. Exposed for the index
    /// test.
    /// </summary>
    internal static (string Sql, Action<NpgsqlCommand> Bind) IssueEnvironmentCountsQuery(
        string table, Guid projectId, string fingerprint, TimeWindow window)
    {
        var time = table == TelemetryIndexes.SpanTable ? TelemetryIndexes.SpanStart : TelemetryIndexes.LogTime;
        return ($"SELECT data ->> 'EnvironmentId', COUNT(*) FROM {ObserverStoreConfiguration.SchemaName}.{table} "
            + $"WHERE {TelemetryIndexes.Project} = @p AND data ->> 'Fingerprint' = @fp AND {time} >= @s AND {time} < @e "
            + "GROUP BY 1",
            cmd =>
            {
                cmd.Parameters.AddWithValue("p", projectId);
                cmd.Parameters.AddWithValue("fp", fingerprint);
                cmd.Parameters.AddWithValue("s", window.StartUnixNano);
                cmd.Parameters.AddWithValue("e", window.EndUnixNano);
            });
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

    // The metric table, and the project, time and series of a row. The project and time are the expressions the
    // (project, time) index is built over (TelemetryIndexes, TOBS-167), so both reads below are a range over it rather
    // than a walk over every project's points in the window.
    private const string MetricTable = ObserverStoreConfiguration.SchemaName + "." + TelemetryIndexes.MetricTable;
    private const string MetricProject = TelemetryIndexes.MetricProject;
    private const string MetricTime = TelemetryIndexes.MetricTime;
    private const string MetricSeries = "data ->> 'ServiceId', data ->> 'EnvironmentId', data ->> 'InstanceId', data -> 'Attributes'";

    /// <summary>The rows <see cref="GetLatestMetricsAsync"/> reduces: per metric name and series, the points at its newest
    /// instant in the window, so at most one row per series unless an export was stored twice.</summary>
    internal Task<List<StoredMetricPoint>> LatestMetricPointsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        var (sql, bind) = LatestMetricQuery(projectId, window, environmentId, versionId);
        return ReadMetricPointsAsync(sql, bind, ct);
    }

    /// <summary>The SQL and parameters of <see cref="LatestMetricPointsAsync"/>. Exposed for the index test.</summary>
    internal static (string Sql, Action<NpgsqlCommand> Bind) LatestMetricQuery(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null) =>
        ($"""
            SELECT data FROM (
                SELECT data, rank() OVER (PARTITION BY data ->> 'Name', {MetricSeries} ORDER BY {MetricTime} DESC) AS r
                FROM {MetricTable}
                WHERE {MetricProject} = @p AND {MetricTime} >= @s AND {MetricTime} < @e{RawDimensionScope(environmentId, versionId)}
            ) latest WHERE r = 1
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("p", projectId);
                cmd.Parameters.AddWithValue("s", window.StartUnixNano);
                cmd.Parameters.AddWithValue("e", window.EndUnixNano);
                AddDimensions(cmd, environmentId, versionId);
            });

    /// <summary>The rows <see cref="GetMetricSeriesAsync"/> reduces: per series, the finite points at its newest finite
    /// instant in each bucket and in the staleness interval before the window (bucket -1), so at most series times
    /// (buckets + 1) rows unless an export was stored twice. A non-finite value is stored as a JSON string (TOBS-149),
    /// every finite one as a number, and a series skips non-finite points, so they are left out before ranking.</summary>
    internal Task<List<StoredMetricPoint>> MetricSeriesPointsAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        var (sql, bind) = MetricSeriesQuery(projectId, name, window, buckets, serviceId, environmentId, versionId);
        return ReadMetricPointsAsync(sql, bind, ct);
    }

    /// <summary>The SQL and parameters of <see cref="MetricSeriesPointsAsync"/>. Exposed for the index test.</summary>
    internal static (string Sql, Action<NpgsqlCommand> Bind) MetricSeriesQuery(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null)
    {
        var (count, width) = MetricReadings.Bucketing(window, buckets);
        var bucket = $"CASE WHEN {MetricTime} < @s THEN -1 ELSE LEAST(({MetricTime} - @s) / @w, @last) END";
        return ($"""
            SELECT data FROM (
                SELECT data, rank() OVER (PARTITION BY {MetricSeries}, {bucket} ORDER BY {MetricTime} DESC) AS r
                FROM {MetricTable}
                WHERE {MetricProject} = @p AND data ->> 'Name' = @name
                  AND {MetricTime} >= @from AND {MetricTime} < @e AND jsonb_typeof(data -> 'Value') = 'number'
                  {(serviceId is null ? "" : "AND CAST(data ->> 'ServiceId' as uuid) = @svc")}{RawDimensionScope(environmentId, versionId)}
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
                AddDimensions(cmd, environmentId, versionId);
            });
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

    // The rollup scope of a span query: project, window, and its optional Service, Environment and Version (TOBS-161).
    private static string RollupScope(SpanQuery q) =>
        RollupScope(q.ServiceId is not null) + DimensionScope(q.EnvironmentId, q.VersionId);

    // The Environment and Version narrowing of a rollup read (TOBS-161), bound by AddDimensions. A row the rollup wrote
    // before it carried them holds the unknown (all-zero) id, which no filter names.
    internal static string DimensionScope(Guid? environmentId, Guid? versionId) =>
        (environmentId is not null ? " AND environment_id = @env" : "") + (versionId is not null ? " AND version_id = @ver" : "");

    private static void AddDimensions(NpgsqlCommand cmd, Guid? environmentId, Guid? versionId)
    {
        if (environmentId is Guid env) cmd.Parameters.AddWithValue("env", env);
        if (versionId is Guid ver) cmd.Parameters.AddWithValue("ver", ver);
    }

    // Bind the common rollup query scope: project, window, and optional service, environment and version filters.
    private static void AddScope(NpgsqlCommand cmd, SpanQuery q)
    {
        cmd.Parameters.AddWithValue("p", q.ProjectId);
        cmd.Parameters.AddWithValue("s", q.Window.StartUnixNano);
        cmd.Parameters.AddWithValue("e", q.Window.EndUnixNano);
        if (q.ServiceId is Guid svc) cmd.Parameters.AddWithValue("svc", svc);
        AddDimensions(cmd, q.EnvironmentId, q.VersionId);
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
