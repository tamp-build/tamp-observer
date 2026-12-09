using System.Globalization;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Tamp.Observer.Alerting;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>One channel's outcome for a recorded alert: sent, failed, skipped or not-routed, with the reason for
/// anything but sent (TOBS-99).</summary>
public sealed record AlertDeliveryRow(string Channel, string Outcome, string? Reason);

/// <summary>
/// One row of the alert history (TOBS-99): an alert the dispatcher fanned out, when, and what each enabled channel
/// did with it. Issue alerts carry the project, service, Issue (and its short number), version and occurrence count;
/// a health alert is instance-wide, so those are null and the health fields are set. <see cref="Kind"/> is the
/// <see cref="AlertKind"/> name. <see cref="HealthEventId"/> is the logged health event that raised a health alert
/// (TOBS-101); it is read only by <see cref="AlertHistory.ForHealthEventsAsync"/>, and null elsewhere and for alerts
/// recorded before it was kept. <see cref="Manual"/> marks an alert an admin sent to one channel by hand from the
/// health-event log rather than one the dispatcher fanned out (TOBS-102), and <see cref="SentBy"/> is that admin's
/// email; both are read only by <see cref="AlertHistory.ForHealthEventsAsync"/>, like the event id.
/// </summary>
public sealed record AlertHistoryRow(
    long Id,
    DateTimeOffset FiredAt,
    string Kind,
    Guid? ProjectId,
    Guid? ServiceId,
    Guid? IssueId,
    long? IssueShortId,
    long? VersionSequence,
    string Title,
    string? ErrorType,
    long Count,
    string? HealthComponent,
    string? HealthRule,
    string? HealthSeverity,
    bool? HealthResolved,
    IReadOnlyList<AlertDeliveryRow> Deliveries,
    long? HealthEventId = null,
    bool Manual = false,
    string? SentBy = null);

/// <summary>A page of history, newest first, and the cursor for the next (older) page; null when this is the last.</summary>
public sealed record AlertHistoryPage(IReadOnlyList<AlertHistoryRow> Rows, string? NextCursor);

/// <summary>
/// The alert history table (TOBS-99): a plain Postgres table in the system of record, whatever the telemetry tier,
/// like the health-event log (<see cref="HealthEventSchema"/>). Two processes write it (the evaluator for issue
/// alerts, the API's health watcher for health alerts), every replica reads it, and the retention pass deletes by
/// time; a table with a time index serves all three with single statements and no document-store schema to keep in
/// step between hosts. The per-channel outcomes are one jsonb column, since they are only ever read with their alert.
/// </summary>
public static class AlertHistorySchema
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The table name, unqualified (it lives in the <c>observer</c> schema).</summary>
    public const string Table = "observer_alert";

    // Every process creates the table at startup (ObserverSchema, TOBS-152) and both writers ensure it before their
    // first write. A transaction-scoped advisory lock serializes the DDL, since concurrent CREATE ... IF NOT EXISTS
    // can collide. The health event id (TOBS-101) and the manual-send columns (TOBS-102) came after the table did, so
    // a table made before them gains them here; only when one is missing, since even ADD COLUMN IF NOT EXISTS takes
    // an ACCESS EXCLUSIVE lock on the table (TOBS-157).
    private const long DdlLockKey = 0x746F62735F616C31; // "tobs_al1"

    private static readonly string CreateTable = $@"
CREATE TABLE IF NOT EXISTS {Schema}.{Table} (
    id               bigserial   PRIMARY KEY,
    fired_at         timestamptz NOT NULL,
    kind             text        NOT NULL,
    project_id       uuid        NULL,
    service_id       uuid        NULL,
    issue_id         uuid        NULL,
    issue_short_id   bigint      NULL,
    version_sequence bigint      NULL,
    title            text        NOT NULL,
    error_type       text        NULL,
    occurrences      bigint      NOT NULL DEFAULT 0,
    health_component text        NULL,
    health_rule      text        NULL,
    health_severity  text        NULL,
    health_resolved  boolean     NULL,
    deliveries       jsonb       NOT NULL DEFAULT '[]'::jsonb,
    health_event_id  bigint      NULL,
    manual           boolean     NOT NULL DEFAULT false,
    sent_by          text        NULL
);";

    // The columns added after the table first shipped, each with the statement that adds it.
    private static readonly (string Column, string Sql)[] LaterColumns =
    [
        ("health_event_id", $"ALTER TABLE {Schema}.{Table} ADD COLUMN IF NOT EXISTS health_event_id bigint NULL;"),
        ("manual", $"ALTER TABLE {Schema}.{Table} ADD COLUMN IF NOT EXISTS manual boolean NOT NULL DEFAULT false;"),
        ("sent_by", $"ALTER TABLE {Schema}.{Table} ADD COLUMN IF NOT EXISTS sent_by text NULL;"),
    ];

    private static readonly (string Name, string Sql)[] Indexes =
    [
        ($"{Table}_project", $"CREATE INDEX IF NOT EXISTS {Table}_project ON {Schema}.{Table} (project_id, fired_at DESC, id DESC);"),
        ($"{Table}_issue", $"CREATE INDEX IF NOT EXISTS {Table}_issue ON {Schema}.{Table} (issue_id, fired_at DESC, id DESC) WHERE issue_id IS NOT NULL;"),
        ($"{Table}_fired", $"CREATE INDEX IF NOT EXISTS {Table}_fired ON {Schema}.{Table} (fired_at);"),
        ($"{Table}_health_event", $"CREATE INDEX IF NOT EXISTS {Table}_health_event ON {Schema}.{Table} (health_event_id, fired_at DESC, id DESC) WHERE health_event_id IS NOT NULL;"),
    ];

    /// <summary>Create the table, its later columns and its indexes where they do not exist (idempotent, safe to
    /// race). On an up-to-date database it only reads the catalog.</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await SchemaCatalog.EnsureAsync(conn, DdlLockKey, plan =>
        {
            plan.EnsureSchema().Table(Table, CreateTable);
            foreach (var (column, sql) in LaterColumns)
                plan.Column(Table, column, sql);
            foreach (var (name, sql) in Indexes)
                plan.Index(name, sql);
        }, ct);
    }

    /// <summary>Delete alerts fired before <paramref name="cutoff"/>. Returns the rows removed; 0 when the table does
    /// not exist yet.</summary>
    public static async Task<int> PruneAsync(string connectionString, DateTimeOffset cutoff, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        if (!await ExistsAsync(conn, ct))
            return 0;
        await using var cmd = new NpgsqlCommand($"DELETE FROM {Schema}.{Table} WHERE fired_at < @cutoff", conn);
        cmd.Parameters.AddWithValue("cutoff", cutoff.ToUniversalTime());
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task<bool> ExistsAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn);
        cmd.Parameters.AddWithValue("t", $"{Schema}.{Table}");
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    /// <summary>Which of the columns added after the table was first made it has: the health event id (TOBS-101) and
    /// the manual-send pair (TOBS-102). A table made before a column was added gains it when a writer next ensures the
    /// schema; until then a read does without it. Both false when the table does not exist.</summary>
    internal static async Task<(bool HealthEventId, bool Manual)> LaterColumnsAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT attname FROM pg_attribute WHERE attrelid = to_regclass(@t) AND attname = ANY(@names) AND NOT attisdropped",
            conn);
        cmd.Parameters.AddWithValue("t", $"{Schema}.{Table}");
        cmd.Parameters.AddWithValue("names", new[] { "health_event_id", "manual", "sent_by" });
        var found = new HashSet<string>(StringComparer.Ordinal);
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
                found.Add(r.GetString(0));
        }
        return (found.Contains("health_event_id"), found.Contains("manual") && found.Contains("sent_by"));
    }
}

/// <summary>Reads and writes of the alert history (TOBS-99).</summary>
public static class AlertHistory
{
    private const string T = $"{ObserverStoreConfiguration.SchemaName}.{AlertHistorySchema.Table}";
    private const string Columns =
        "id, fired_at, kind, project_id, service_id, issue_id, issue_short_id, version_sequence, title, error_type, occurrences, "
        + "health_component, health_rule, health_severity, health_resolved, deliveries";

    /// <summary>The largest page a read returns.</summary>
    public const int MaxPage = 200;

    /// <summary>The most automatic alerts <see cref="ForHealthEventsAsync"/> returns for one health event (the newest).
    /// The watcher sends two per event, one when it opens and one when it resolves; the slack only bounds the read.
    /// Manual sends are capped on their own (<see cref="MaxManualSendsPerHealthEvent"/>), so however many an admin
    /// makes, they never push the watcher's own alerts out of the read.</summary>
    public const int MaxAlertsPerHealthEvent = 4;

    /// <summary>The most manual sends (TOBS-102) <see cref="ForHealthEventsAsync"/> returns for one health event (the
    /// newest), on top of its automatic alerts.</summary>
    public const int MaxManualSendsPerHealthEvent = 4;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The stored name of an outcome: <c>sent</c>, <c>failed</c>, <c>skipped</c> or <c>not-routed</c>.</summary>
    public static string OutcomeName(DeliveryOutcome outcome) => outcome switch
    {
        DeliveryOutcome.Sent => "sent",
        DeliveryOutcome.Failed => "failed",
        DeliveryOutcome.Skipped => "skipped",
        DeliveryOutcome.NotRouted => "not-routed",
        _ => outcome.ToString().ToLowerInvariant(),
    };

    /// <summary>The outcome a stored name stands for (<see cref="OutcomeName"/> reversed); an unknown name reads as
    /// failed, so it is retried rather than taken for delivered.</summary>
    public static DeliveryOutcome ParseOutcome(string? name) => name switch
    {
        "sent" => DeliveryOutcome.Sent,
        "skipped" => DeliveryOutcome.Skipped,
        "not-routed" => DeliveryOutcome.NotRouted,
        _ => DeliveryOutcome.Failed,
    };

    /// <summary>Append dispatched alerts, in one round trip. The table must exist (<see cref="AlertHistorySchema.EnsureAsync"/>).</summary>
    public static async Task AppendAsync(string connectionString, IReadOnlyList<DispatchedAlert> alerts, CancellationToken ct = default)
    {
        if (alerts.Count == 0)
            return;
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await AppendAsync(conn, null, alerts, ct);
    }

    /// <summary>Append dispatched alerts on an open connection, inside <paramref name="tx"/> when given (the outbox
    /// records an alert in the same transaction that completes it, TOBS-128).</summary>
    internal static async Task AppendAsync(
        NpgsqlConnection conn, NpgsqlTransaction? tx, IReadOnlyList<DispatchedAlert> alerts, CancellationToken ct)
    {
        if (alerts.Count == 0)
            return;
        await using var batch = new NpgsqlBatch(conn, tx);
        foreach (var d in alerts)
        {
            var a = d.Alert;
            var health = a.Health;
            var cmd = new NpgsqlBatchCommand(
                $@"INSERT INTO {T} (fired_at, kind, project_id, service_id, issue_id, issue_short_id, version_sequence, title,
                       error_type, occurrences, health_component, health_rule, health_severity, health_resolved, deliveries,
                       health_event_id, manual, sent_by)
                   VALUES (@at, @kind, @project, @service, @issue, @short, @version, @title,
                       @etype, @count, @hc, @hr, @hs, @hres, @deliveries, @hevent, @manual, @sentby)");
            cmd.Parameters.AddWithValue("at", d.FiredAt.ToUniversalTime());
            cmd.Parameters.AddWithValue("kind", a.Kind.ToString());
            cmd.Parameters.Add(Nullable("project", NpgsqlDbType.Uuid, health is null ? a.ProjectId : null));
            cmd.Parameters.Add(Nullable("service", NpgsqlDbType.Uuid, health is null ? a.ServiceId : null));
            cmd.Parameters.Add(Nullable("issue", NpgsqlDbType.Uuid, health is null ? a.IssueId : null));
            cmd.Parameters.Add(Nullable("short", NpgsqlDbType.Bigint, health is null ? a.ShortId : null));
            cmd.Parameters.Add(Nullable("version", NpgsqlDbType.Bigint, health is null ? a.VersionSequence : null));
            cmd.Parameters.AddWithValue("title", a.Title);
            cmd.Parameters.Add(Nullable("etype", NpgsqlDbType.Text, a.ErrorType));
            cmd.Parameters.AddWithValue("count", a.Count);
            cmd.Parameters.Add(Nullable("hc", NpgsqlDbType.Text, health?.Component));
            cmd.Parameters.Add(Nullable("hr", NpgsqlDbType.Text, health?.Rule));
            cmd.Parameters.Add(Nullable("hs", NpgsqlDbType.Text, health?.Severity));
            cmd.Parameters.Add(Nullable("hres", NpgsqlDbType.Boolean, health?.Resolved));
            cmd.Parameters.Add(Nullable("hevent", NpgsqlDbType.Bigint, health?.EventId));
            cmd.Parameters.AddWithValue("manual", d.Manual);
            cmd.Parameters.Add(Nullable("sentby", NpgsqlDbType.Text, d.Manual ? d.SentBy : null));
            var deliveries = d.Deliveries.Select(x => new AlertDeliveryRow(x.Channel, OutcomeName(x.Outcome), x.Reason)).ToList();
            cmd.Parameters.Add(new NpgsqlParameter("deliveries", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(deliveries, Json) });
            batch.BatchCommands.Add(cmd);
        }
        await batch.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// A project's alerts, newest first, at most <paramref name="limit"/> (1 to <see cref="MaxPage"/>), starting
    /// after <paramref name="cursor"/> (the previous page's <see cref="AlertHistoryPage.NextCursor"/>), or only those
    /// fired before <paramref name="before"/>. Keyset paging on (fired at, id), so a page never skips or repeats a row
    /// however many are written meanwhile. Empty, not an error, before the table exists.
    /// </summary>
    public static async Task<AlertHistoryPage> ProjectPageAsync(
        string connectionString, Guid projectId, int limit, string? cursor = null, DateTimeOffset? before = null,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, MaxPage);
        var after = ParseCursor(cursor);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        if (!await AlertHistorySchema.ExistsAsync(conn, ct))
            return new AlertHistoryPage([], null);

        var where = "project_id = @project";
        await using var cmd = new NpgsqlCommand { Connection = conn };
        cmd.Parameters.AddWithValue("project", projectId);
        if (after is { } c)
        {
            where += " AND (fired_at, id) < (@cat, @cid)";
            cmd.Parameters.AddWithValue("cat", c.FiredAt);
            cmd.Parameters.AddWithValue("cid", c.Id);
        }
        if (before is { } b)
        {
            where += " AND fired_at < @before";
            cmd.Parameters.AddWithValue("before", b.ToUniversalTime());
        }
        cmd.Parameters.AddWithValue("limit", limit + 1);
        cmd.CommandText = $"SELECT {Columns} FROM {T} WHERE {where} ORDER BY fired_at DESC, id DESC LIMIT @limit";
        var rows = await ReadAsync(cmd, ct);
        if (rows.Count <= limit)
            return new AlertHistoryPage(rows, null);
        rows.RemoveAt(rows.Count - 1);
        return new AlertHistoryPage(rows, Cursor(rows[^1]));
    }

    /// <summary>The latest alert recorded for one Issue of a project, or null.</summary>
    public static async Task<AlertHistoryRow?> LatestForIssueAsync(
        string connectionString, Guid projectId, Guid issueId, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        if (!await AlertHistorySchema.ExistsAsync(conn, ct))
            return null;
        await using var cmd = new NpgsqlCommand(
            $"SELECT {Columns} FROM {T} WHERE issue_id = @issue AND project_id = @project ORDER BY fired_at DESC, id DESC LIMIT 1", conn);
        cmd.Parameters.AddWithValue("issue", issueId);
        cmd.Parameters.AddWithValue("project", projectId);
        var rows = await ReadAsync(cmd, ct);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>The instance-wide health alerts, newest first, at most <paramref name="limit"/>.</summary>
    public static async Task<IReadOnlyList<AlertHistoryRow>> HealthAsync(string connectionString, int limit, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        if (!await AlertHistorySchema.ExistsAsync(conn, ct))
            return [];
        await using var cmd = new NpgsqlCommand(
            $"SELECT {Columns} FROM {T} WHERE project_id IS NULL AND kind = @kind ORDER BY fired_at DESC, id DESC LIMIT @limit", conn);
        cmd.Parameters.AddWithValue("kind", nameof(AlertKind.Health));
        cmd.Parameters.AddWithValue("limit", Math.Clamp(limit, 1, MaxPage));
        return await ReadAsync(cmd, ct);
    }

    // The per-event reads behind ForHealthEventsAsync, newest first within each event. The automatic alerts and the
    // manual sends are limited apart, so manual sends never crowd the watcher's own alerts out. A table that predates
    // the manual-send columns has only automatic alerts.
    private const string PerEvent = $"SELECT {Columns}, health_event_id";
    private const string OfEvent = $"FROM {T} WHERE health_event_id = e.event_id AND kind = @kind";
    private const string NewestFirst = "ORDER BY fired_at DESC, id DESC";

    private const string ForHealthEventsSql = $@"SELECT {Columns}, health_event_id, manual, sent_by
        FROM unnest(@ids) AS e(event_id)
        CROSS JOIN LATERAL (
            ({PerEvent}, manual, sent_by {OfEvent} AND NOT manual {NewestFirst} LIMIT @per)
            UNION ALL
            ({PerEvent}, manual, sent_by {OfEvent} AND manual {NewestFirst} LIMIT @manualPer)) a
        ORDER BY fired_at, id";

    private const string ForHealthEventsSqlBeforeManual = $@"SELECT {Columns}, health_event_id, manual, sent_by
        FROM unnest(@ids) AS e(event_id)
        CROSS JOIN LATERAL (
            {PerEvent}, false AS manual, NULL::text AS sent_by {OfEvent} {NewestFirst} LIMIT @per) a
        ORDER BY fired_at, id";

    /// <summary>
    /// The health alerts raised by the logged health events <paramref name="eventIds"/> (TOBS-101), oldest first, each
    /// with its <see cref="AlertHistoryRow.HealthEventId"/> set: per event, at most the newest
    /// <see cref="MaxAlertsPerHealthEvent"/> automatic alerts and the newest <see cref="MaxManualSendsPerHealthEvent"/>
    /// manual sends (TOBS-102, <see cref="AlertHistoryRow.Manual"/>). One indexed lookup per event, so the read is
    /// bounded by the ids asked for. Empty, not an error, before the table or its event id column exists; on a table
    /// that predates the manual-send columns every alert reads as automatic.
    /// </summary>
    public static async Task<IReadOnlyList<AlertHistoryRow>> ForHealthEventsAsync(
        string connectionString, IReadOnlyCollection<long> eventIds, CancellationToken ct = default)
    {
        if (eventIds.Count == 0)
            return [];
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        var (hasEventId, hasManual) = await AlertHistorySchema.LaterColumnsAsync(conn, ct);
        if (!hasEventId)
            return [];
        await using var cmd = new NpgsqlCommand(hasManual ? ForHealthEventsSql : ForHealthEventsSqlBeforeManual, conn);
        cmd.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = eventIds.Distinct().ToArray() });
        cmd.Parameters.AddWithValue("kind", nameof(AlertKind.Health));
        cmd.Parameters.AddWithValue("per", MaxAlertsPerHealthEvent);
        cmd.Parameters.AddWithValue("manualPer", MaxManualSendsPerHealthEvent);
        return await ReadAsync(cmd, ct);
    }

    /// <summary>The opaque cursor that resumes after <paramref name="row"/>: its fired-at in Unix microseconds (the
    /// column's precision) and its id.</summary>
    public static string Cursor(AlertHistoryRow row)
    {
        var micros = (row.FiredAt.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10;
        return string.Create(CultureInfo.InvariantCulture, $"{micros}.{row.Id}");
    }

    /// <summary>Parse a cursor made by <see cref="Cursor"/>; null for null, empty or malformed input (which reads
    /// from the newest).</summary>
    public static (DateTimeOffset FiredAt, long Id)? ParseCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
            return null;
        var parts = cursor.Split('.');
        if (parts.Length != 2
            || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var micros)
            || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            return null;
        try
        {
            return (DateTimeOffset.UnixEpoch.AddTicks(checked(micros * 10)), id);
        }
        catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static NpgsqlParameter Nullable(string name, NpgsqlDbType type, object? value) =>
        new(name, type) { Value = value ?? DBNull.Value };

    private static async Task<List<AlertHistoryRow>> ReadAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var rows = new List<AlertHistoryRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            rows.Add(new AlertHistoryRow(
                r.GetInt64(0),
                Utc(r.GetFieldValue<DateTime>(1)),
                r.GetString(2),
                r.IsDBNull(3) ? null : r.GetGuid(3),
                r.IsDBNull(4) ? null : r.GetGuid(4),
                r.IsDBNull(5) ? null : r.GetGuid(5),
                r.IsDBNull(6) ? null : r.GetInt64(6),
                r.IsDBNull(7) ? null : r.GetInt64(7),
                r.GetString(8),
                r.IsDBNull(9) ? null : r.GetString(9),
                r.GetInt64(10),
                r.IsDBNull(11) ? null : r.GetString(11),
                r.IsDBNull(12) ? null : r.GetString(12),
                r.IsDBNull(13) ? null : r.GetString(13),
                r.IsDBNull(14) ? null : r.GetBoolean(14),
                JsonSerializer.Deserialize<List<AlertDeliveryRow>>(r.GetString(15), Json) ?? [],
                r.FieldCount > 16 && !r.IsDBNull(16) ? r.GetInt64(16) : null,
                r.FieldCount > 17 && r.GetBoolean(17),
                r.FieldCount > 18 && !r.IsDBNull(18) ? r.GetString(18) : null));
        }
        return rows;
    }

    private static DateTimeOffset Utc(DateTime t) => new(DateTime.SpecifyKind(t, DateTimeKind.Utc));
}

/// <summary>
/// The Postgres alert recorder (TOBS-99): ensures the table before its first write (and again after a failed one,
/// in case the table was dropped), then appends. Throws on failure; the dispatcher catches and logs it, so a
/// recording failure never reaches ingest or the health watcher.
/// </summary>
public sealed class PostgresAlertRecorder(string connectionString) : IAlertRecorder
{
    private volatile bool _ensured;

    public async Task RecordAsync(IReadOnlyList<DispatchedAlert> alerts, CancellationToken ct = default)
    {
        if (alerts.Count == 0)
            return;
        if (!_ensured)
        {
            await AlertHistorySchema.EnsureAsync(connectionString, ct);
            _ensured = true;
        }
        try
        {
            await AlertHistory.AppendAsync(connectionString, alerts, ct);
        }
        catch
        {
            _ensured = false;
            throw;
        }
    }
}
