using Npgsql;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Indexes on the Marten telemetry document tables that the observer builds itself rather than through Marten
/// (TOBS-167). Marten builds a missing index with a plain <c>CREATE INDEX</c>, which blocks every write to the table for
/// the whole build; these tables are the big, write-heavy ones, so an index added after a table already holds rows is
/// built here with <c>CREATE INDEX CONCURRENTLY</c> (<see cref="RollupSchema.EnsureIndexConcurrentlyAsync"/>) and Marten
/// is told to leave it alone (<c>IgnoreIndex</c> in <see cref="ObserverStoreConfiguration"/>), so its own migration
/// neither drops it nor tries to rebuild it. Applied by <see cref="ObserverSchema"/> after Marten has created the
/// tables. On an up-to-date database the step reads the catalog and sends nothing (TOBS-157).
/// <para>Each index is built over exactly the expressions its reads compare and order by (the ones Marten writes for a
/// LINQ query, and the ones the raw SQL reads and the DuckDB pushdown write to match them), since Postgres matches an
/// expression index only to the identical expression. Every index costs every write to its table one more b-tree insert
/// (a partial one only for the rows it holds) and the table's disk and vacuum work grow with it, so one is added only
/// where a plan check measured a read walking other projects' rows without it (TOBS-201, RawTableIndexTests on both
/// tiers); the cost of each is noted beside it and in docs/deployment.md.</para>
/// <para>It also creates the statistics objects on the fingerprint expression (TOBS-204), without which the planner
/// cannot cost the partial fingerprint indexes for a read that only asks for "has a fingerprint".</para>
/// </summary>
public static class TelemetryIndexes
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>A telemetry row's project, as the reads compare it and as Marten compares a Guid member. The indexes
    /// below lead with exactly this expression, so the reads' predicate matches it.</summary>
    internal const string Project = "CAST(data ->> 'ProjectId' as uuid)";

    /// <summary>A Guid member of a telemetry row as Marten compares it and builds a computed index over it (its ServiceId
    /// and VersionId indexes).</summary>
    internal static string Uuid(string member) => $"CAST(data ->> '{member}' as uuid)";

    /// <summary>A row's Issue fingerprint, as Marten compares a string member. Null on every row that is not an error
    /// occurrence.</summary>
    internal const string Fingerprint = "(data ->> 'Fingerprint')";

    /// <summary>A row's browser session id, as Marten reads a dictionary member. Null on every row no browser sent.</summary>
    internal const string Session = "(data -> 'Attributes' ->> 'tamp.session.id')";

    /// <summary>A row's received time, as the live tail and retention compare and order it, and as Marten's own
    /// ReceivedAt index is built (a <see cref="DateTimeOffset"/> member through Marten's immutable timestamptz function).</summary>
    internal const string Received = Schema + ".mt_immutable_timestamptz(data ->> 'ReceivedAt')";

    // ---- spans ----

    /// <summary>The span document table, unqualified.</summary>
    public const string SpanTable = "mt_doc_ingestedspan";

    /// <summary>A span's start time, as the span reads compare and order it, and as Marten's own StartUnixNano index is
    /// built.</summary>
    internal const string SpanStart = "CAST(data ->> 'StartUnixNano' as bigint)";

    /// <summary>
    /// The (project, start) index on the span table (TOBS-201). The percentiles and the operation issues (and on the
    /// DuckDB tier the span and issue series) select one project's spans in a window; over Marten's StartUnixNano index
    /// alone, shared by every project, each read walked every project's spans in the window. Write cost: one b-tree
    /// insert per span, like Marten's own StartUnixNano index beside it.
    /// </summary>
    public const string SpanProjectStartIndex = SpanTable + "_idx_project_start";

    /// <summary>
    /// The (project, received) index on the span table (TOBS-201). Only the DuckDB tier reads it: its span and issue
    /// series and its issue sessions select one project's spans whose event time or received time is near the window
    /// (the chart time, TOBS-156), and with only <see cref="SpanProjectStartIndex"/> the received half of that
    /// condition left Postgres walking the project's whole history rather than two ranges. The floor reads those series
    /// from the rollup and never uses it. Write cost: one b-tree insert per span, on every tier, like Marten's own
    /// ReceivedAt index beside it.
    /// </summary>
    public const string SpanProjectReceivedIndex = SpanTable + "_idx_project_received";

    /// <summary>
    /// The (project, fingerprint, start) index on the span table (TOBS-201), over the error occurrences only. The latest
    /// occurrence and exception of an Issue are one project's spans with its fingerprint, newest first: without it the
    /// read walked the StartUnixNano index back from the newest span of every project until it met one, the whole table
    /// for an Issue last seen long ago. Write cost: one b-tree insert per error span; a span with no fingerprint (every
    /// one that is not an error) is not in it.
    /// </summary>
    public const string SpanFingerprintIndex = SpanTable + "_idx_project_fingerprint";

    /// <summary>
    /// The (project, session, start) index on the span table (TOBS-201), over the error occurrences that carry a session.
    /// The session reads (the latest occurrence, the replay timeline's occurrences and, on the DuckDB tier, the session
    /// list's issue counts) select one project's error occurrences with a session id; without it they walked the whole
    /// table. Write cost: one b-tree insert per error span sent from a browser; no other span is in it.
    /// </summary>
    public const string SpanSessionIndex = SpanTable + "_idx_project_session";

    // ---- logs ----

    /// <summary>The log document table, unqualified.</summary>
    public const string LogTable = "mt_doc_ingestedlog";

    /// <summary>A log row's event time, as the window read compares and orders it, and as Marten's own TimeUnixNano index
    /// is built.</summary>
    internal const string LogTime = "CAST(data ->> 'TimeUnixNano' as bigint)";

    /// <summary>A log row's received time (<see cref="Received"/>).</summary>
    internal const string LogReceived = Received;

    /// <summary>
    /// The (project, received) index on the log table (TOBS-188). The live tail reads one project's logs received after
    /// its cursor, in received order. Over Marten's ReceivedAt index alone, shared by every project, a quiet project's
    /// poll walks past every other project's rows received since its cursor before it fills a page; leading with the
    /// project, the walk reads that project's rows only.
    /// </summary>
    public const string LogProjectReceivedIndex = LogTable + "_idx_project_received";

    /// <summary>
    /// The (project, time) index on the log table (TOBS-201). The log explorer's window read takes a page of one
    /// project's logs in a window, newest (or oldest) first: over Marten's TimeUnixNano index, shared by every project, it
    /// walked past every other project's rows in the window to fill the page; over the (project, received) index it
    /// walked the project's whole history. Write cost: one b-tree insert per log row, like Marten's own TimeUnixNano
    /// index beside it.
    /// </summary>
    public const string LogProjectTimeIndex = LogTable + "_idx_project_time";

    /// <summary>The (project, fingerprint, time) index on the log table (TOBS-201): <see cref="SpanFingerprintIndex"/>
    /// for the log occurrences. Write cost: one b-tree insert per error log row.</summary>
    public const string LogFingerprintIndex = LogTable + "_idx_project_fingerprint";

    /// <summary>The (project, session, time) index on the log table (TOBS-201): <see cref="SpanSessionIndex"/> for the
    /// log occurrences. Write cost: one b-tree insert per error log row sent from a browser.</summary>
    public const string LogSessionIndex = LogTable + "_idx_project_session";

    // ---- metrics ----

    /// <summary>The metric document table, unqualified.</summary>
    public const string MetricTable = "mt_doc_ingestedmetric";

    /// <summary>A metric row's project, as the metric reads compare it.</summary>
    internal const string MetricProject = Project;

    /// <summary>A metric row's time, as the metric reads compare and rank it, and as Marten's own TimeUnixNano index is
    /// built.</summary>
    internal const string MetricTime = "CAST(data ->> 'TimeUnixNano' as bigint)";

    /// <summary>
    /// The (project, time) index on the metric table. Both metric reads (latest and series, TOBS-163) select one
    /// project's points in a time window; without an index leading with the project, that read walks every project's
    /// points in the window.
    /// </summary>
    public const string MetricProjectTimeIndex = MetricTable + "_idx_project_time";

    /// <summary>Every index built here, by name, with the statement that builds it. The partial indexes' conditions are
    /// implied by the reads' own predicates (an equality on the fingerprint or the session, and "has a fingerprint"),
    /// so the planner can use them for those reads with any value.</summary>
    internal static readonly IReadOnlyList<(string Name, string Sql)> All =
    [
        (MetricProjectTimeIndex, Create(MetricProjectTimeIndex, MetricTable, $"{MetricProject}, {MetricTime}")),
        (LogProjectReceivedIndex, Create(LogProjectReceivedIndex, LogTable, $"{Project}, {LogReceived}")),
        (LogProjectTimeIndex, Create(LogProjectTimeIndex, LogTable, $"{Project}, {LogTime}")),
        (LogFingerprintIndex, Create(LogFingerprintIndex, LogTable, $"{Project}, {Fingerprint}, {LogTime}",
            $"{Fingerprint} IS NOT NULL")),
        (LogSessionIndex, Create(LogSessionIndex, LogTable, $"{Project}, {Session}, {LogTime}",
            $"{Fingerprint} IS NOT NULL AND {Session} IS NOT NULL")),
        (SpanProjectStartIndex, Create(SpanProjectStartIndex, SpanTable, $"{Project}, {SpanStart}")),
        (SpanProjectReceivedIndex, Create(SpanProjectReceivedIndex, SpanTable, $"{Project}, {Received}")),
        (SpanFingerprintIndex, Create(SpanFingerprintIndex, SpanTable, $"{Project}, {Fingerprint}, {SpanStart}",
            $"{Fingerprint} IS NOT NULL")),
        (SpanSessionIndex, Create(SpanSessionIndex, SpanTable, $"{Project}, {Session}, {SpanStart}",
            $"{Fingerprint} IS NOT NULL AND {Session} IS NOT NULL")),
    ];

    /// <summary>The names of every index built here.</summary>
    public static IEnumerable<string> Names => All.Select(i => i.Name);

    // ---- statistics ----

    /// <summary>
    /// The statistics on the span table's fingerprint expression (TOBS-204). Postgres keeps statistics per column, and per
    /// expression only for an expression a full index is built over; the fingerprint is an expression over the document
    /// and only partial indexes are built over it, so the planner had nothing to tell it that "has a fingerprint" keeps
    /// only the error occurrences, and costed the partial <see cref="SpanFingerprintIndex"/> like the whole-project
    /// indexes. The operation issues and an environment's fingerprint counts then visited every row of the project's
    /// window (or of the project) rather than its errors. With these statistics, gathered by ANALYZE (autovacuum's, in
    /// production), it estimates that condition from the error share it samples and goes through the partial index.
    /// Cost: none on a write; each ANALYZE of the table evaluates the expression once per sampled row and stores its most
    /// common values and histogram, a few kilobytes.
    /// </summary>
    public const string SpanFingerprintStatistics = SpanTable + "_stat_fingerprint";

    /// <summary><see cref="SpanFingerprintStatistics"/> for the log table and <see cref="LogFingerprintIndex"/>.</summary>
    public const string LogFingerprintStatistics = LogTable + "_stat_fingerprint";

    /// <summary>Every statistics object created here, by name, with the statement that creates it. Over exactly the
    /// expression the reads compare (<see cref="Fingerprint"/>), which is how Postgres matches one to a predicate.</summary>
    internal static readonly IReadOnlyList<(string Name, string Sql)> AllStatistics =
    [
        (SpanFingerprintStatistics, CreateStatistics(SpanFingerprintStatistics, SpanTable, Fingerprint)),
        (LogFingerprintStatistics, CreateStatistics(LogFingerprintStatistics, LogTable, Fingerprint)),
    ];

    /// <summary>The names of every statistics object created here.</summary>
    public static IEnumerable<string> StatisticsNames => AllStatistics.Select(s => s.Name);

    // A single expression, already parenthesized: Postgres then builds the expression's own statistics only.
    private static string CreateStatistics(string name, string table, string expression) =>
        $"CREATE STATISTICS IF NOT EXISTS {Schema}.{name} ON {expression} FROM {Schema}.{table}";

    private static string Create(string name, string table, string columns, string? where = null) =>
        $"CREATE INDEX CONCURRENTLY IF NOT EXISTS {name} ON {Schema}.{table} ({columns})" + (where is null ? "" : $" WHERE {where}");

    /// <summary>Build the indexes where they are missing (or left invalid by an interrupted build), then create the
    /// statistics objects where they are missing. Runs under <see cref="ObserverSchema.ApplyLockKey"/>, after Marten
    /// created the tables, on its own plain connection: a concurrent index build cannot run inside a transaction. Public
    /// so a test fixture that applies Marten's schema on its own can add these too.</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = await SessionAdvisoryLock.OpenUnpooledAsync(connectionString, ct);
        foreach (var (name, sql) in All)
            await RollupSchema.EnsureIndexConcurrentlyAsync(conn, name, sql, ct);
        foreach (var (name, sql) in AllStatistics)
            await EnsureStatisticsAsync(conn, name, sql, ct);
    }

    /// <summary>Create a statistics object unless the catalog already has one by its name. CREATE STATISTICS takes a
    /// SHARE UPDATE EXCLUSIVE lock on the table (which waits for no reader or writer, only for DDL and vacuum), even with
    /// IF NOT EXISTS when the object exists, so an existing one is found in the catalog and nothing is sent (TOBS-157).
    /// Marten manages no statistics objects, so its schema migration neither sees nor drops these.</summary>
    private static async Task EnsureStatisticsAsync(NpgsqlConnection conn, string name, string createSql, CancellationToken ct)
    {
        const string existsSql = @"
SELECT EXISTS (SELECT 1 FROM pg_statistic_ext s JOIN pg_namespace n ON n.oid = s.stxnamespace
               WHERE n.nspname = @schema AND s.stxname = @name)";
        await using (var check = new NpgsqlCommand(existsSql, conn))
        {
            check.Parameters.AddWithValue("schema", Schema);
            check.Parameters.AddWithValue("name", name);
            if (await check.ExecuteScalarAsync(ct) is true)
                return;
        }
        await using var create = new NpgsqlCommand(createSql, conn);
        await create.ExecuteNonQueryAsync(ct);
    }
}
