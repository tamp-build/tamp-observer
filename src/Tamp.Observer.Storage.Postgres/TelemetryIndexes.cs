namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Indexes on the Marten telemetry document tables that the observer builds itself rather than through Marten
/// (TOBS-167). Marten builds a missing index with a plain <c>CREATE INDEX</c>, which blocks every write to the table for
/// the whole build; these tables are the big, write-heavy ones, so an index added after a table already holds rows is
/// built here with <c>CREATE INDEX CONCURRENTLY</c> (<see cref="RollupSchema.EnsureIndexConcurrentlyAsync"/>) and Marten
/// is told to leave it alone (<c>IgnoreIndex</c> in <see cref="ObserverStoreConfiguration"/>), so its own migration
/// neither drops it nor tries to rebuild it. Applied by <see cref="ObserverSchema"/> after Marten has created the
/// tables. On an up-to-date database the step reads the catalog and sends nothing (TOBS-157).
/// </summary>
public static class TelemetryIndexes
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>A telemetry row's project, as the reads compare it and as Marten compares a Guid member. The indexes
    /// below lead with exactly this expression, so the reads' predicate matches it.</summary>
    internal const string Project = "CAST(data ->> 'ProjectId' as uuid)";

    /// <summary>The metric document table, unqualified.</summary>
    public const string MetricTable = "mt_doc_ingestedmetric";

    /// <summary>A metric row's project, as the metric reads compare it.</summary>
    internal const string MetricProject = Project;

    /// <summary>A metric row's time, as the metric reads compare and rank it, and as Marten's own TimeUnixNano index
    /// is built.</summary>
    internal const string MetricTime = "CAST(data ->> 'TimeUnixNano' as bigint)";

    /// <summary>
    /// The (project, time) index on the metric table. Both metric reads (latest and series, TOBS-163) select one
    /// project's points in a time window; without an index leading with the project, that read walks every project's
    /// points in the window.
    /// </summary>
    public const string MetricProjectTimeIndex = MetricTable + "_idx_project_time";

    internal static readonly string MetricProjectTimeSql =
        $"CREATE INDEX CONCURRENTLY IF NOT EXISTS {MetricProjectTimeIndex} ON {Schema}.{MetricTable} ({MetricProject}, {MetricTime})";

    /// <summary>The log document table, unqualified.</summary>
    public const string LogTable = "mt_doc_ingestedlog";

    /// <summary>A log row's received time, as the live tail compares and orders it, and as Marten's own ReceivedAt
    /// index is built (a <see cref="DateTimeOffset"/> member through Marten's immutable timestamptz function).</summary>
    internal const string LogReceived = Schema + ".mt_immutable_timestamptz(data ->> 'ReceivedAt')";

    /// <summary>
    /// The (project, received) index on the log table (TOBS-188). The live tail reads one project's logs received after
    /// its cursor, in received order. Over Marten's ReceivedAt index alone, shared by every project, a quiet project's
    /// poll walks past every other project's rows received since its cursor before it fills a page; leading with the
    /// project, the walk reads that project's rows only.
    /// </summary>
    public const string LogProjectReceivedIndex = LogTable + "_idx_project_received";

    internal static readonly string LogProjectReceivedSql =
        $"CREATE INDEX CONCURRENTLY IF NOT EXISTS {LogProjectReceivedIndex} ON {Schema}.{LogTable} ({Project}, {LogReceived})";

    /// <summary>Build the indexes where they are missing (or left invalid by an interrupted build). Runs under
    /// <see cref="ObserverSchema.ApplyLockKey"/>, after Marten created the tables, on its own plain connection: a
    /// concurrent index build cannot run inside a transaction. Public so a test fixture that applies Marten's schema
    /// on its own can add these too.</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = await SessionAdvisoryLock.OpenUnpooledAsync(connectionString, ct);
        await RollupSchema.EnsureIndexConcurrentlyAsync(conn, MetricProjectTimeIndex, MetricProjectTimeSql, ct);
        await RollupSchema.EnsureIndexConcurrentlyAsync(conn, LogProjectReceivedIndex, LogProjectReceivedSql, ct);
    }
}
