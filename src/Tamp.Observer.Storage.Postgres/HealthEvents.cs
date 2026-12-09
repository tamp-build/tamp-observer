using Npgsql;
using Tamp.Observer.Alerting;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// One row of the persisted health-event log (TOBS-33, design 7.8): a health warning on one (component, rule) with
/// when it started and, once it cleared, when it ended; or an informational record (a retention purge) whose end
/// equals its start. <see cref="Severity"/> is info, warn or crit. An open event has a null
/// <see cref="EndedAt"/>.
/// </summary>
public sealed record HealthEventRow(
    long Id, string Component, string Rule, string Severity, string Message,
    DateTimeOffset StartedAt, DateTimeOffset? EndedAt);

/// <summary>
/// The health-event log table (TOBS-33): a plain Postgres table in the system of record, whatever the telemetry
/// tier, like the rollup (<see cref="RollupSchema"/>). The API's health watcher writes warnings and their
/// resolutions; the evaluator's retention pass writes purges and prunes old rows. A partial unique index allows
/// at most one open event per (component, rule), so a restarted or racing writer can never duplicate one.
/// </summary>
public static class HealthEventSchema
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The table name, unqualified (it lives in the <c>observer</c> schema).</summary>
    public const string Table = "observer_health_event";

    // Both the API and the evaluator ensure the table at startup. A transaction-scoped advisory lock serializes
    // the DDL, since two concurrent CREATE TABLE IF NOT EXISTS can still collide on the catalog.
    private const long DdlLockKey = 0x746F62735F686531; // "tobs_he1"

    private static readonly string Create = $@"
CREATE SCHEMA IF NOT EXISTS {Schema};
CREATE TABLE IF NOT EXISTS {Schema}.{Table} (
    id         bigserial   PRIMARY KEY,
    component  text        NOT NULL,
    rule       text        NOT NULL,
    severity   text        NOT NULL,
    message    text        NOT NULL,
    started_at timestamptz NOT NULL,
    ended_at   timestamptz NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS {Table}_open ON {Schema}.{Table} (component, rule) WHERE ended_at IS NULL;
CREATE INDEX IF NOT EXISTS {Table}_started ON {Schema}.{Table} (started_at);";

    /// <summary>Create the table and its indexes if they do not exist (idempotent, safe to race).</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@k)", conn, tx))
        {
            lockCmd.Parameters.AddWithValue("k", DdlLockKey);
            await lockCmd.ExecuteNonQueryAsync(ct);
        }
        await using (var cmd = new NpgsqlCommand(Create, conn, tx))
            await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Delete closed events that ended before <paramref name="cutoff"/>. Open events are never pruned,
    /// however old. Returns the rows removed; 0 when the table does not exist yet.</summary>
    public static async Task<int> PruneAsync(string connectionString, DateTimeOffset cutoff, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        if (!await ExistsAsync(conn, ct))
            return 0;
        await using var cmd = new NpgsqlCommand(
            $"DELETE FROM {Schema}.{Table} WHERE ended_at IS NOT NULL AND ended_at < @cutoff", conn);
        cmd.Parameters.AddWithValue("cutoff", cutoff.ToUniversalTime());
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task<bool> ExistsAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn);
        cmd.Parameters.AddWithValue("t", $"{Schema}.{Table}");
        return await cmd.ExecuteScalarAsync(ct) is true;
    }
}

/// <summary>
/// Reads and writes of the health-event log (TOBS-33). Every write is atomic (one statement, or one transaction with
/// the event's alert, TOBS-128), so a crash between ticks leaves the log consistent: an event is either open
/// (reloaded on restart) or closed.
/// </summary>
public static class HealthEventLog
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;
    private const string T = $"{Schema}.{HealthEventSchema.Table}";
    private const string Columns = "id, component, rule, severity, message, started_at, ended_at";

    /// <summary>Open an event. Returns the new row (Created true), or the already open row for the same
    /// (component, rule) when one exists (Created false: the partial unique index makes a second open event
    /// impossible). With <paramref name="alertSource"/>, a new event's Health alert is written to the alert outbox in
    /// the same transaction (TOBS-128), so the event and its alert commit together or not at all.</summary>
    public static async Task<(HealthEventRow Row, bool Created)> OpenAsync(
        string connectionString, string component, string rule, string severity, string message,
        DateTimeOffset startedAt, string? alertSource = null, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand(
            $@"INSERT INTO {T} (component, rule, severity, message, started_at)
               VALUES (@c, @r, @s, @m, @at)
               ON CONFLICT (component, rule) WHERE ended_at IS NULL DO NOTHING
               RETURNING {Columns}", conn, tx))
        {
            cmd.Parameters.AddWithValue("c", component);
            cmd.Parameters.AddWithValue("r", rule);
            cmd.Parameters.AddWithValue("s", severity);
            cmd.Parameters.AddWithValue("m", message);
            cmd.Parameters.AddWithValue("at", startedAt.ToUniversalTime());
            var inserted = await ReadAsync(cmd, ct);
            if (inserted.Count == 1)
            {
                if (alertSource is not null)
                    await EnqueueAlertAsync(conn, tx, inserted[0], alertSource, ct);
                await tx.CommitAsync(ct);
                return (inserted[0], true);
            }
        }
        await using var existing = new NpgsqlCommand(
            $"SELECT {Columns} FROM {T} WHERE component = @c AND rule = @r AND ended_at IS NULL", conn, tx);
        existing.Parameters.AddWithValue("c", component);
        existing.Parameters.AddWithValue("r", rule);
        var row = (await ReadAsync(existing, ct)).Single();
        await tx.CommitAsync(ct);
        return (row, false);
    }

    /// <summary>Update the severity and message of an open event (an escalation, or a fresher description).</summary>
    public static async Task UpdateAsync(
        string connectionString, long id, string severity, string message, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $"UPDATE {T} SET severity = @s, message = @m WHERE id = @id AND ended_at IS NULL", conn);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("s", severity);
        cmd.Parameters.AddWithValue("m", message);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Close an open event at <paramref name="endedAt"/>. Returns the closed row, or null when it was
    /// already closed (or no longer exists). With <paramref name="alertSource"/>, the resolved event's Health alert is
    /// written to the alert outbox in the same transaction (TOBS-128).</summary>
    public static async Task<HealthEventRow?> CloseAsync(
        string connectionString, long id, DateTimeOffset endedAt, string? alertSource = null, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $"UPDATE {T} SET ended_at = GREATEST(started_at, @at) WHERE id = @id AND ended_at IS NULL RETURNING {Columns}", conn, tx);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("at", endedAt.ToUniversalTime());
        var rows = await ReadAsync(cmd, ct);
        if (rows.Count == 1 && alertSource is not null)
            await EnqueueAlertAsync(conn, tx, rows[0], alertSource, ct);
        await tx.CommitAsync(ct);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>The Health alert payload for a logged event (TOBS-33). It carries the event's id, so the alert history
    /// records which event raised it and the event log can show its delivery outcomes (TOBS-101).</summary>
    public static HealthAlert Alert(HealthEventRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new(row.Component, row.Rule, row.Severity, row.Message, row.StartedAt, row.EndedAt, row.Id);
    }

    private static Task EnqueueAlertAsync(NpgsqlConnection conn, NpgsqlTransaction tx, HealthEventRow row, string source, CancellationToken ct) =>
        AlertOutbox.EnqueueAsync(conn, tx, AlertIntentIds.ForHealth(row.Id, resolved: row.EndedAt is not null), source,
            AlertEvent.ForHealth(Alert(row)), ct);

    /// <summary>Record an informational event (instant: it ends when it starts). Idempotent on
    /// (component, rule, started_at), so recording the same purge twice keeps one row.</summary>
    public static async Task<bool> InfoAsync(
        string connectionString, string component, string rule, string message, DateTimeOffset at, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $@"INSERT INTO {T} (component, rule, severity, message, started_at, ended_at)
               SELECT @c, @r, 'info', @m, @at, @at
               WHERE NOT EXISTS (SELECT 1 FROM {T} WHERE component = @c AND rule = @r AND started_at = @at)", conn);
        cmd.Parameters.AddWithValue("c", component);
        cmd.Parameters.AddWithValue("r", rule);
        cmd.Parameters.AddWithValue("m", message);
        cmd.Parameters.AddWithValue("at", at.ToUniversalTime());
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>
    /// Record or refresh the informational event of one UTC day: the first call on a day inserts an instant at
    /// <paramref name="at"/>; later calls that day rewrite its message and move its end to <paramref name="at"/>,
    /// so a recurring activity (the hourly retention pass) leaves one row a day instead of one per run. One
    /// statement, so a crash leaves either the old or the new row.
    /// </summary>
    public static async Task DailyInfoAsync(
        string connectionString, string component, string rule, string message, DateTimeOffset at, CancellationToken ct = default)
    {
        var utc = at.ToUniversalTime();
        var day = new DateTimeOffset(utc.Year, utc.Month, utc.Day, 0, 0, 0, TimeSpan.Zero);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $@"WITH today AS (
                   SELECT id FROM {T}
                   WHERE component = @c AND rule = @r AND severity = 'info' AND started_at >= @day AND started_at < @next
                   ORDER BY started_at DESC, id DESC LIMIT 1),
               upd AS (
                   UPDATE {T} SET message = @m, ended_at = GREATEST(ended_at, @at)
                   WHERE id IN (SELECT id FROM today) RETURNING id)
               INSERT INTO {T} (component, rule, severity, message, started_at, ended_at)
               SELECT @c, @r, 'info', @m, @at, @at WHERE NOT EXISTS (SELECT 1 FROM upd)", conn);
        cmd.Parameters.AddWithValue("c", component);
        cmd.Parameters.AddWithValue("r", rule);
        cmd.Parameters.AddWithValue("m", message);
        cmd.Parameters.AddWithValue("at", utc);
        cmd.Parameters.AddWithValue("day", day);
        cmd.Parameters.AddWithValue("next", day.AddDays(1));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Every open event, for the watcher to resume from after a restart or a lock hand-over.</summary>
    public static async Task<IReadOnlyList<HealthEventRow>> OpenEventsAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand($"SELECT {Columns} FROM {T} WHERE ended_at IS NULL ORDER BY started_at", conn);
        return await ReadAsync(cmd, ct);
    }

    /// <summary>Events touching the window since <paramref name="since"/> (started, ended or still open in it),
    /// newest first: every open event, however old and however many, plus at most <paramref name="limit"/> of the
    /// closed and informational ones. The cap never hides an ongoing incident.</summary>
    public static async Task<IReadOnlyList<HealthEventRow>> RecentAsync(
        string connectionString, DateTimeOffset since, int limit, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        if (!await HealthEventSchema.ExistsAsync(conn, ct))
            return [];
        await using var cmd = new NpgsqlCommand(
            $@"SELECT {Columns} FROM (
                   SELECT {Columns} FROM {T} WHERE ended_at IS NULL
                   UNION ALL
                   (SELECT {Columns} FROM {T}
                    WHERE ended_at IS NOT NULL AND (ended_at >= @since OR started_at >= @since)
                    ORDER BY started_at DESC, id DESC LIMIT @limit)
               ) e
               ORDER BY started_at DESC, id DESC", conn);
        cmd.Parameters.AddWithValue("since", since.ToUniversalTime());
        cmd.Parameters.AddWithValue("limit", limit);
        return await ReadAsync(cmd, ct);
    }

    /// <summary>One event by id, or null.</summary>
    public static async Task<HealthEventRow?> GetAsync(string connectionString, long id, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        if (!await HealthEventSchema.ExistsAsync(conn, ct))
            return null;
        await using var cmd = new NpgsqlCommand($"SELECT {Columns} FROM {T} WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", id);
        var rows = await ReadAsync(cmd, ct);
        return rows.Count == 1 ? rows[0] : null;
    }

    private static async Task<List<HealthEventRow>> ReadAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var rows = new List<HealthEventRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            rows.Add(new HealthEventRow(
                r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                Utc(r.GetFieldValue<DateTime>(5)),
                r.IsDBNull(6) ? null : Utc(r.GetFieldValue<DateTime>(6))));
        }
        return rows;
    }

    private static DateTimeOffset Utc(DateTime t) => new(DateTime.SpecifyKind(t, DateTimeKind.Utc));
}

/// <summary>
/// The single-writer guard for the health watcher (TOBS-33): a <see cref="HeldAdvisoryLock"/> on the key every API
/// replica shares. Each tick the watcher asks <see cref="TryHoldAsync"/>; the replica that holds the lock keeps it for
/// as long as its connection lives, every other replica gets false and skips the tick. When the holder dies its
/// connection closes, Postgres releases the lock, and the next replica to try takes over.
/// </summary>
public sealed class HealthWatcherLock(string connectionString, long key = HealthWatcherLock.DefaultKey) : IAsyncDisposable
{
    /// <summary>The advisory lock key shared by every API replica ("tobs_hw1").</summary>
    public const long DefaultKey = 0x746F62735F687731;

    private readonly HeldAdvisoryLock _lock = new(connectionString, key);

    /// <summary>True while this instance holds the lock (as of the last <see cref="TryHoldAsync"/>).</summary>
    public bool Held => _lock.Held;

    /// <summary>See <see cref="HeldAdvisoryLock.TryHoldAsync"/>.</summary>
    public Task<(bool Held, bool AcquiredNow)> TryHoldAsync(CancellationToken ct = default) => _lock.TryHoldAsync(ct);

    public ValueTask DisposeAsync() => _lock.DisposeAsync();
}

/// <summary>
/// A session-level Postgres advisory lock held on a dedicated connection: the health watcher's single-writer guard
/// (TOBS-33) and the evaluator's (TOBS-136). The lock lives exactly as long as the connection, so a holder that dies
/// releases it with its session, and the next process to try takes over. Advisory locks are per database, so two
/// installations sharing one Postgres server do not contend. It tries and holds, where <see cref="SessionAdvisoryLock"/>
/// waits for a lock around one piece of DDL.
/// </summary>
public sealed class HeldAdvisoryLock(string connectionString, long key) : IAsyncDisposable
{
    private NpgsqlConnection? _conn;
    private bool _held;

    /// <summary>The advisory lock key.</summary>
    public long Key => key;

    /// <summary>True while this instance holds the lock (as of the last <see cref="TryHoldAsync"/>).</summary>
    public bool Held => _held;

    /// <summary>Hold the lock, or confirm it is still held. Returns (held, acquiredNow): acquiredNow is true on the
    /// call the lock was (re)taken, when the caller must resync its state from the database. A held lock is confirmed
    /// by a round trip on its connection, so a session that died since the last call reports (false, false).</summary>
    public async Task<(bool Held, bool AcquiredNow)> TryHoldAsync(CancellationToken ct = default)
    {
        try
        {
            if (_conn is { State: System.Data.ConnectionState.Open } && _held)
            {
                // Still holding: prove the session (and so the lock) is alive.
                await using var ping = new NpgsqlCommand("SELECT 1", _conn);
                await ping.ExecuteScalarAsync(ct);
                return (true, false);
            }
            await ResetAsync();
            // Unpooled: a pooled connection returned to the pool would keep the session, and so the lock, alive
            // after this instance gave it up.
            _conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
            await _conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(@k)", _conn);
            cmd.Parameters.AddWithValue("k", key);
            _held = await cmd.ExecuteScalarAsync(ct) is true;
            if (!_held)
                await ResetAsync();
            return (_held, _held);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A broken session has lost the lock with it; try again next time.
            await ResetAsync();
            return (false, false);
        }
    }

    private async Task ResetAsync()
    {
        var held = _held;
        _held = false;
        if (_conn is not null)
        {
            // Unlock before closing (TOBS-152). Closing alone only asks the server to end the session, and the lock
            // goes when the server process gets round to exiting, so a replica trying straight after a graceful stop
            // could still be refused. A broken session lost the lock with it; closing covers it either way.
            if (held && _conn.State == System.Data.ConnectionState.Open)
                await SessionAdvisoryLock.ReleaseAsync(_conn, key);
            try { await _conn.DisposeAsync(); }
            catch (Exception) { /* already broken */ }
            _conn = null;
        }
    }

    /// <summary>Release the lock by closing its connection.</summary>
    public async ValueTask DisposeAsync() => await ResetAsync();
}
