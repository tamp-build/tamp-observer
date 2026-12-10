using Marten;
using Npgsql;
using System.Text.Json.Serialization;
using StackExchange.Redis;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api;

// The Storage & health aggregation (ADR 0014, README 7.8): gathers live stats from the real pipeline components
// the API can reach without extra infrastructure. Postgres (pg_stat_*) and Valkey (INFO + stream introspection)
// are gathered live; the quarantine count is real from Marten. Ingest rate, freshness and the throughput,
// freshness and raw-bucket lag history come from the materialized rollup (TOBS-25, TOBS-33); the retention
// section from the scheduler's own status report plus Postgres table sizes and, on the ClickHouse tier, ClickHouse's
// part sizes (TOBS-24, TOBS-33, TOBS-173); per-pod
// CPU/memory/restarts from the k8s metrics API. Anything with no honest source (volume capacity, the replay
// throughput) comes back null or with a note, which the page renders as "not collected" rather than fabricated
// numbers. The decisions live in HealthLogic; this file is the I/O. The persisted health-event log is kept by
// HealthWatcher, which evaluates this same report on an interval (TOBS-33).

public sealed record HealthView(
    string OverallStatus, string? OverallMessage,
    HealthKpis Kpis,
    IReadOnlyList<PipelineStage> Pipeline,
    ValkeyHealth? Valkey,
    PgTier? Postgres,
    StorageTiers Tiers,
    IReadOnlyList<ComponentHealth> Components,
    HealthHistory? History,
    RetentionView Retention);

/// <summary>
/// The KPI tiles. <see cref="Rejected24h"/> is how many events the evaluator quarantined in the last 24 hours (an
/// unknown or missing project key, a missing service name, an unparseable payload); <see cref="DeadLetters"/> is
/// how many quarantined events are held in all: those inside the quarantine keep window, which retention never sets
/// under a day, so the 24-hour count is never cut short (TOBS-154). Every event the evaluator reads is either stored
/// or quarantined, so rejected events are kept for inspection, not lost; nothing counts events lost before the
/// evaluator, so no "dropped" figure is reported (TOBS-147). A quarantine record is a whole raw item, or one rejected
/// resource of an item whose other resources were admitted (TOBS-133); <see cref="RejectedRecords24h"/> counts the
/// spans, log records and metric points in the records of the last 24 hours.
/// </summary>
public sealed record HealthKpis(
    double? IngestRatePerSec, double? FreshnessP95Sec, long BufferedPending, string? DominantStream,
    long Rejected24h, long DeadLetters, long RejectedRecords24h = 0);
/// <summary>
/// One ingest pipeline stage. <paramref name="Reason"/> says why the stage is in its state, as one of the
/// <see cref="StageReasons"/> codes the page maps to its label (TOBS-119): a warn stage is not always lagging.
/// Null when the stage is ok, or when no reason is known; the page then falls back to a generic label for the status.
/// </summary>
public sealed record PipelineStage(string Name, string Status, IReadOnlyList<string> Facts, string? Tag, string? Reason = null);

/// <summary>
/// The reason codes a pipeline stage can carry (TOBS-119). Codes, not labels, so the page owns the wording; a page
/// that meets a code it does not know shows a generic label for the status instead. Add a code here when a stage
/// gains a new way to warn or fail.
/// </summary>
public static class StageReasons
{
    /// <summary>An optional tier that is not configured (status off).</summary>
    public const string NotConfigured = "not-configured";

    /// <summary>A configured component the API cannot reach (status crit).</summary>
    public const string Unreachable = "unreachable";

    /// <summary>A stream whose consumer group is falling behind (status warn).</summary>
    public const string Lagging = "lagging";

    /// <summary>Consumed events the evaluator could not remove from the raw bucket (status warn, TOBS-116).</summary>
    public const string DeleteFailing = "delete-failing";

    /// <summary>Removal is failing and the reader holds as many as it can track, so it admits nothing new (status crit).</summary>
    public const string AdmissionPaused = "admission-paused";

    /// <summary>Spool files the evaluator could not read; their events are skipped until a pass reads them (status
    /// warn, TOBS-118).</summary>
    public const string ReadFailing = "read-failing";

    /// <summary>Orphaned spool files past their grace period the evaluator could not remove (status warn, TOBS-118).</summary>
    public const string OrphansUndeletable = "orphans-undeletable";

    /// <summary>The evaluator cannot list the spool directory, so nothing is read or admitted (status crit,
    /// TOBS-123).</summary>
    public const string SpoolUnlistable = "spool-unlistable";

    /// <summary>Malformed spool envelopes, never admitted and removed once past the orphan grace (status warn,
    /// TOBS-123).</summary>
    public const string MalformedEnvelopes = "malformed-envelopes";

    /// <summary>Spool envelopes whose payload path is rooted or outside the spool directory; the payload is never read
    /// or removed and the envelope waits for an operator (status warn, TOBS-123).</summary>
    public const string PayloadPathRejected = "payload-path-rejected";
}
public sealed record ValkeyHealth(ValkeyServer Server, IReadOnlyList<StreamStat> Streams, int LaggingCount);
public sealed record ValkeyServer(
    long UsedMemoryBytes, long MaxMemoryBytes, string EvictionPolicy, string Persistence,
    long OpsPerSec, int Clients, string Version, double UptimeDays);
public sealed record StreamStat(
    string Name, long Length, long Pending, double? LagSeconds, int Consumers, int ConsumersExpected, string Status);
public sealed record PgTier(
    int Connections, int MaxConnections, long DbSizeBytes, double CacheHitRatio, string Version,
    IReadOnlyList<TableSize> LargestTables);
public sealed record TableSize(string Name, long Bytes);
/// <summary>
/// Which storage tiers this instance runs (TOBS-147): the one source of truth every panel of the Storage page
/// derives from (pipeline, KPI tiles, tier cards, components), so no two panels can disagree about what is
/// configured. <see cref="ReadStore"/> is the read dial (postgres, duckdb or clickhouse); <see cref="DuckDb"/> is
/// true when DuckDB is that read store; <see cref="ClickHouse"/> when ClickHouse is configured; <see cref="Valkey"/>
/// when the raw bucket is Valkey rather than the file spool. Postgres is always the write store.
/// <see cref="Evaluator"/> is what the evaluator itself reports it runs with (TOBS-206), which can differ from what the
/// API is configured for; null until an evaluator that reports it has run a retention pass.
/// </summary>
public sealed record StorageTiers(bool Valkey, string ReadStore, bool DuckDb, bool ClickHouse, EvaluatorTiers? Evaluator = null);

/// <summary>
/// The tiers the evaluator reports it runs with (TOBS-206), from its last retention pass (<see cref="ReportedAt"/>).
/// <see cref="Sink"/> is where it writes (postgres, or clickhouse for spans and logs) and <see cref="RawBucket"/> what
/// it drains (file or valkey). <see cref="TelemetryWritesOwed"/> is how many admitted receipts still owed their
/// telemetry tier write then (null: not reported). <see cref="Status"/> is warn when <see cref="Warnings"/> has
/// anything: telemetry abandoned because the evaluator runs without the tier it was owed to, or the evaluator and the
/// API disagree about a tier. <see cref="Note"/> is information that is not a fault (writes waiting for the tier).
/// </summary>
public sealed record EvaluatorTiers(
    string Sink, string RawBucket, long? TelemetryWritesOwed, DateTimeOffset? ReportedAt, string Status,
    IReadOnlyList<string> Warnings, string? Note);
public sealed record ComponentHealth(
    string Name, string Subtitle, string Status, string? RunningDesired,
    double? CpuMillicores, long? MemoryBytes, int? Restarts, string? Uptime)
{
    /// <summary>
    /// The status this row would have without the raw-bucket fault, set only on a row that fault degrades (the
    /// Evaluator); null otherwise. The fault raises its own health event, so the health watcher judges the row by
    /// this instead and opens one event per fault (TOBS-119). Internal to the watcher: not part of the API contract.
    /// </summary>
    [JsonIgnore]
    public string? StatusWithoutRawBucketFault { get; init; }
}

/// <summary>One signal's throughput small multiple: events/s per bucket, or null with a note when the signal has
/// no history to draw.</summary>
public sealed record SignalThroughput(string Signal, string Label, IReadOnlyList<double>? PerSecond, string? Note);

/// <summary>The health history over the chart window (TOBS-33). Every array has one value per bucket starting at
/// <see cref="StartUnixNano"/>, <see cref="BucketSeconds"/> apart. Freshness p95 is received to queryable;
/// raw-bucket wait is the longest any event waited between landing in the raw bucket and being admitted. Both are
/// bucketed by event time and read null for a bucket with no recorded wait.</summary>
public sealed record HealthHistory(
    string Window, long StartUnixNano, int BucketSeconds,
    IReadOnlyList<SignalThroughput> Throughput,
    IReadOnlyList<double?> FreshnessP95Sec,
    IReadOnlyList<double?> RawBucketWaitMaxSec,
    double FreshnessTargetSec, double LagThresholdSec);

/// <summary>The retention section (TOBS-33): the scheduler's status and per-type keep / size / oldest.
/// <see cref="Status"/> is ok, warn or off (not reported yet).</summary>
public sealed record RetentionView(
    string Status, string? Note, int? IntervalMinutes, DateTimeOffset? LastPurgeAt, DateTimeOffset? NextPurgeAt,
    long? LastPurgeRemoved, IReadOnlyList<RetentionRow> Types, string VolumeNote);

/// <summary>One retained data type: keep window (days, null until reported), size, oldest record and status.
/// <see cref="Store"/> is where it is held, postgres or clickhouse (TOBS-173): on the ClickHouse tier a type can have a
/// row in each. <see cref="CapBytes"/> is the total size the type is also capped at, when it has one (the kept
/// quarantine bytes); null otherwise.</summary>
public sealed record RetentionRow(
    string Type, string Label, int? KeepDays, long? SizeBytes, DateTimeOffset? Oldest, string Status, string? Note,
    string Store = HealthLogic.PostgresStore, long? CapBytes = null);

public static class HealthReport
{
    private const long PendingWarnThreshold = 5000; // raw-bucket backlog that counts as lagging

    public static async Task<HealthView> BuildAsync(
        string pgConn, string? valkeyConn, string storeTier, string? clickHouseConn, IDocumentStore docs,
        IObservabilityStore store, string? window, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var clickHouse = !string.IsNullOrWhiteSpace(clickHouseConn);
        var pg = await TryPostgresAsync(pgConn, ct);
        // Valkey is optional (the floor tier spools the raw bucket to files): unset reads as not configured, never
        // as down, so neither the page nor the health watcher treats a default install as failing.
        var valkeyConfigured = !string.IsNullOrWhiteSpace(valkeyConn);
        var valkey = valkeyConfigured ? await TryValkeyAsync(valkeyConn!, ct) : null;
        var (rejected24h, rejectedRecords24h, quarantineTotal) = await QuarantineAsync(docs, ct);
        var rawBucket = await RawBucketStatusAsync(docs, ct);
        var pods = await K8sMetrics.TryReadAsync(ct);
        var thresholds = HealthLogic.Thresholds(
            Environment.GetEnvironmentVariable("OBSERVER_HEALTH_FRESHNESS_TARGET_SEC"),
            Environment.GetEnvironmentVariable("OBSERVER_HEALTH_LAG_THRESHOLD_SEC"));

        var buffered = valkey?.Streams.Sum(s => s.Pending) ?? 0;
        var dominant = valkey?.Streams.OrderByDescending(s => s.Pending).FirstOrDefault();

        // Ingest rate, freshness and their history from the signal rollup (TOBS-25, TOBS-33), read through the
        // store. Every tier serves it (TOBS-135): the evaluator keeps the rollup in Postgres whatever the read tier,
        // and the DuckDB and ClickHouse stores read it from there.
        var (ingestRate, freshnessP95Sec) = HealthLogic.Kpis(
            await IngestSeriesAsync(store, HealthLogic.CompleteWindow(now, HealthLogic.KpiWindow), 1, ct),
            HealthLogic.KpiWindow);
        var historyWindow = HealthLogic.Window(window);
        var history = HealthLogic.History(
            await IngestSeriesAsync(store, HealthLogic.CompleteWindow(now, historyWindow.Span), historyWindow.Buckets, ct),
            historyWindow, thresholds);
        // With ClickHouse configured, the evaluator writes spans and logs there instead of Postgres, and keeps a copy of
        // the rollup there (TOBS-173): its rows are read from ClickHouse itself, alongside what Postgres still holds.
        var retentionStatus = await RetentionStatusAsync(docs, ct);
        var retention = HealthLogic.Retention(
            await InventoryAsync(pgConn, ct), retentionStatus, now, await ReplayRetentionStatusAsync(docs, ct),
            clickHouseTier: clickHouse, clickHouse: clickHouse ? await ClickHouseInventoryAsync(clickHouseConn!, ct) : null);

        var kpis = new HealthKpis(
            IngestRatePerSec: ingestRate, FreshnessP95Sec: freshnessP95Sec,
            BufferedPending: buffered, DominantStream: dominant?.Pending > 0 ? dominant.Name : null,
            Rejected24h: rejected24h, DeadLetters: quarantineTotal, RejectedRecords24h: rejectedRecords24h);

        var pgOk = pg is not null;
        var tiers = HealthLogic.Tiers(valkeyConfigured, storeTier, clickHouse, retentionStatus);
        var pipeline = HealthLogic.Pipeline(valkey, valkeyConfigured, pgOk, storeTier, clickHouse, quarantineTotal, rawBucket);
        var (overall, overallMsg) = HealthLogic.Overall(
            valkey, valkeyConfigured, pgOk, rawBucket, freshnessP95Sec, thresholds.FreshnessTargetSec);
        var components = HealthLogic.Components(valkey, valkeyConfigured, pgOk, pods, now, rawBucket, storeTier);

        return new HealthView(overall, overallMsg, kpis, pipeline, valkey, pg, tiers, components, history, retention);
    }

    // The rollup series through the store abstraction. Null (no rollup yet) and any failure both read as "no
    // rollup", so the page shows "not collected" instead of failing.
    private static async Task<IReadOnlyList<IngestHealthBucket>?> IngestSeriesAsync(
        IObservabilityStore store, TimeWindow window, int buckets, CancellationToken ct)
    {
        try
        {
            return await store.GetIngestHealthSeriesAsync(window, buckets, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<RetentionInventoryRow>?> InventoryAsync(string pgConn, CancellationToken ct)
    {
        try
        {
            return await RetentionInventory.ReadAsync(pgConn, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>How long the report waits for the ClickHouse tier's retention rows. The client's own HTTP timeout is two
    /// minutes, and an address that drops packets would hold the page and every health watcher tick that long.</summary>
    public static readonly TimeSpan ClickHouseInventoryTimeout = TimeSpan.FromSeconds(10);

    // The ClickHouse tier's retained types, or null when it cannot be read in time: the page marks its rows unreadable.
    private static async Task<ClickHouseInventory?> ClickHouseInventoryAsync(string clickHouseConn, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ClickHouseInventoryTimeout);
        try
        {
            return await ClickHouseRetentionInventory.ReadAsync(clickHouseConn, timeout.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>The retention scheduler's last report, or null when absent or unreadable.</summary>
    public static async Task<RetentionStatus?> RetentionStatusAsync(IDocumentStore docs, CancellationToken ct)
    {
        try
        {
            await using var s = docs.QuerySession();
            return await s.LoadAsync<RetentionStatus>(RetentionStatus.SingletonId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>The API replay retention pass's last report (TOBS-126), or null when absent or unreadable.</summary>
    public static async Task<ReplayRetentionStatus?> ReplayRetentionStatusAsync(IDocumentStore docs, CancellationToken ct)
    {
        try
        {
            await using var s = docs.QuerySession();
            return await s.LoadAsync<ReplayRetentionStatus>(ReplayRetentionStatus.SingletonId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>The open health events (TOBS-147), or none when the log cannot be read: the overview still loads, judged
    /// on the live report alone.</summary>
    public static async Task<IReadOnlyList<HealthEventRow>> OpenEventsAsync(IHealthEventReader log, CancellationToken ct)
    {
        try
        {
            return await log.OpenAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>The evaluator's raw-bucket fault report (TOBS-116, TOBS-118), or null when absent or unreadable.</summary>
    public static async Task<RawBucketStatus?> RawBucketStatusAsync(IDocumentStore docs, CancellationToken ct)
    {
        try
        {
            await using var s = docs.QuerySession();
            return await s.LoadAsync<RawBucketStatus>(RawBucketStatus.SingletonId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    // Quarantine records in the last 24 hours (one per rejected item or resource, TOBS-133) and the records in them,
    // and all quarantine records kept.
    private static async Task<(long Rejected24h, long RejectedRecords24h, long Total)> QuarantineAsync(IDocumentStore docs, CancellationToken ct)
    {
        try
        {
            await using var s = docs.QuerySession();
            var since = DateTimeOffset.UtcNow.AddHours(-24);
            var recentQuery = s.Query<QuarantinedEvent>().Where(q => q.QuarantinedAt >= since);
            var recent = await recentQuery.CountAsync(ct);
            var records = recent == 0 ? 0 : await recentQuery.SumAsync(q => q.RecordCount, ct);
            var total = await s.Query<QuarantinedEvent>().CountAsync(ct);
            return (recent, records, total);
        }
        catch
        {
            return (0, 0, 0);
        }
    }

    private static async Task<PgTier?> TryPostgresAsync(string connString, CancellationToken ct)
    {
        try
        {
            await using var conn = new NpgsqlConnection(connString);
            await conn.OpenAsync(ct);

            var connections = await ScalarInt(conn, "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database()", ct);
            var maxConns = await ScalarInt(conn, "SELECT setting::int FROM pg_settings WHERE name = 'max_connections'", ct);
            var dbSize = await ScalarLong(conn, "SELECT pg_database_size(current_database())", ct);
            var cacheHit = await ScalarDouble(conn,
                "SELECT COALESCE(sum(blks_hit)::float / NULLIF(sum(blks_hit) + sum(blks_read), 0), 1) FROM pg_stat_database WHERE datname = current_database()", ct);
            var version = await ScalarString(conn, "SHOW server_version", ct) ?? "?";

            var tables = new List<TableSize>();
            await using (var cmd = new NpgsqlCommand(
                @"SELECT c.relname, pg_total_relation_size(c.oid) AS bytes
                  FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                  WHERE n.nspname = 'observer' AND c.relkind = 'r'
                  ORDER BY bytes DESC LIMIT 5", conn))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
            {
                while (await r.ReadAsync(ct))
                {
                    var name = r.GetString(0).Replace("mt_doc_ingested", "").Replace("mt_doc_", "");
                    tables.Add(new TableSize(name, r.GetInt64(1)));
                }
            }

            return new PgTier(connections, maxConns, dbSize, cacheHit, version, tables);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<ValkeyHealth?> TryValkeyAsync(string connString, CancellationToken ct)
    {
        try
        {
            var options = ConfigurationOptions.Parse(connString);
            // A health read wants a fast yes/no: let ConnectAsync establish (or throw -> null) rather than
            // returning early on a not-yet-connected multiplexer.
            options.AbortOnConnectFail = true;
            options.AllowAdmin = true; // required for the INFO command (read-only server stats)
            options.ConnectTimeout = 3000;
            options.ConnectRetry = 1;
            await using var mux = await ConnectionMultiplexer.ConnectAsync(options);

            var db = mux.GetDatabase();
            var server = mux.GetServers().FirstOrDefault(s => s.IsConnected);
            var info = await ReadInfoAsync(server);

            var streamKey = "tamp.observer.raw";
            var streams = new List<StreamStat>();
            long length = 0, pending = 0;
            var status = "ok";
            try
            {
                length = await db.StreamLengthAsync(streamKey);
                var groups = await db.StreamGroupInfoAsync(streamKey);
                var evalGroup = groups.FirstOrDefault(g => g.Name == "evaluator");
                pending = evalGroup.PendingMessageCount;
                // "N of M": active consumers of total registered. The raw ConsumerCount counts stale members a
                // crashed/replaced evaluator left behind, which is what produced the nonsensical "3 of 1"; count
                // only consumers with recent activity as active, and show the registered total as the denominator.
                var (active, total) = await ConsumersAsync(db, streamKey);
                status = pending > PendingWarnThreshold ? "warn" : "ok";
                streams.Add(new StreamStat(streamKey, length, pending, null, active, total, status));
            }
            catch
            {
                // Stream/group not created yet (no ingest): show it empty rather than failing the whole page.
                streams.Add(new StreamStat(streamKey, 0, 0, null, 0, 0, "ok"));
            }

            var srv = new ValkeyServer(
                UsedMemoryBytes: InfoLong(info, "used_memory"),
                MaxMemoryBytes: InfoLong(info, "maxmemory"),
                EvictionPolicy: InfoStr(info, "maxmemory_policy") ?? "?",
                Persistence: await PersistenceAsync(info, server),
                OpsPerSec: InfoLong(info, "instantaneous_ops_per_sec"),
                Clients: (int)InfoLong(info, "connected_clients"),
                Version: InfoStr(info, "redis_version") ?? InfoStr(info, "valkey_version") ?? "?",
                UptimeDays: InfoLong(info, "uptime_in_seconds") / 86400.0);

            var lagging = streams.Count(s => s.Status == "warn");
            return new ValkeyHealth(srv, streams, lagging);
        }
        catch
        {
            return null;
        }
    }

    private const long StaleConsumerIdleMs = 60_000; // a consumer idle longer than this is treated as dropped.

    // Active (recently seen) vs total registered consumers in the evaluator group. XINFO CONSUMERS gives per
    // consumer idle time; a long-idle one is a stale member left by a crashed/replaced evaluator.
    private static async Task<(int Active, int Total)> ConsumersAsync(IDatabase db, string streamKey)
    {
        try
        {
            var consumers = await db.StreamConsumerInfoAsync(streamKey, "evaluator");
            var active = consumers.Count(c => c.IdleTimeInMilliseconds < StaleConsumerIdleMs);
            return (active, consumers.Length);
        }
        catch
        {
            return (0, 0);
        }
    }

    // Honest persistence posture: AOF if enabled; otherwise RDB only when snapshot points are configured, else
    // "persistence off" (the pod runs with no durability, which "RDB only" wrongly implied).
    private static async Task<string> PersistenceAsync(Dictionary<string, string> info, IServer? server)
    {
        if (InfoStr(info, "aof_enabled") == "1")
            return "AOF enabled";
        try
        {
            if (server is not null)
            {
                var save = await server.ConfigGetAsync("save");
                var saveVal = save.Length > 0 ? save[0].Value : null;
                return string.IsNullOrWhiteSpace(saveVal) ? "persistence off" : "RDB snapshots";
            }
        }
        catch
        {
            // CONFIG GET unavailable: fall through to the conservative label below.
        }
        return "RDB only";
    }

    private static async Task<Dictionary<string, string>> ReadInfoAsync(IServer? server)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (server is null)
            return dict;
        var groups = await server.InfoAsync();
        foreach (var grp in groups)
            foreach (var kv in grp)
                dict[kv.Key] = kv.Value;
        return dict;
    }

    private static long InfoLong(Dictionary<string, string> info, string key) =>
        info.TryGetValue(key, out var v) && long.TryParse(v, out var n) ? n : 0;
    private static string? InfoStr(Dictionary<string, string> info, string key) =>
        info.TryGetValue(key, out var v) ? v : null;

    private static async Task<int> ScalarInt(NpgsqlConnection c, string sql, CancellationToken ct) =>
        Convert.ToInt32(await Scalar(c, sql, ct) ?? 0);
    private static async Task<long> ScalarLong(NpgsqlConnection c, string sql, CancellationToken ct) =>
        Convert.ToInt64(await Scalar(c, sql, ct) ?? 0L);
    private static async Task<double> ScalarDouble(NpgsqlConnection c, string sql, CancellationToken ct) =>
        Convert.ToDouble(await Scalar(c, sql, ct) ?? 0.0);
    private static async Task<string?> ScalarString(NpgsqlConnection c, string sql, CancellationToken ct) =>
        (await Scalar(c, sql, ct))?.ToString();
    private static async Task<object?> Scalar(NpgsqlConnection c, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, c);
        return await cmd.ExecuteScalarAsync(ct);
    }
}
