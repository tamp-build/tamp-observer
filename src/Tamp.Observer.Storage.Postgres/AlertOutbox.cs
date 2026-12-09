using System.Text.Json;
using System.Text.Json.Serialization;
using Marten;
using Npgsql;
using NpgsqlTypes;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The alert outbox table (TOBS-128): alerts written in the same transaction as the change that raised them, waiting
/// for a delivery worker. A plain Postgres table in the system of record, like the alert history it feeds
/// (<see cref="AlertHistorySchema"/>). A row is due when <c>next_attempt_at</c> has passed and it is not completed; a
/// claim pushes <c>next_attempt_at</c> out by the lease and sets a fresh <c>claim_token</c>, so a row whose worker
/// died is claimed again once the lease lapses, and only the current holder can save it. A completed row is kept for
/// the alert history's keep window, so writing the same alert id again (ON CONFLICT DO NOTHING) cannot resend it.
/// </summary>
public static class AlertOutboxSchema
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The table name, unqualified (it lives in the <c>observer</c> schema).</summary>
    public const string Table = "observer_alert_outbox";

    internal const string Qualified = $"{Schema}.{Table}";

    private const long DdlLockKey = 0x746F62735F616F31; // "tobs_ao1"

    private static readonly string Create = $@"
CREATE SCHEMA IF NOT EXISTS {Schema};
CREATE TABLE IF NOT EXISTS {Qualified} (
    id              uuid        PRIMARY KEY,
    source          text        NOT NULL,
    kind            text        NOT NULL,
    payload         jsonb       NOT NULL,
    raised_at       timestamptz NOT NULL,
    attempts        integer     NOT NULL DEFAULT 0,
    next_attempt_at timestamptz NOT NULL,
    claim_token     uuid        NULL,
    deliveries      jsonb       NOT NULL DEFAULT '[]'::jsonb,
    completed_at    timestamptz NULL
);
CREATE INDEX IF NOT EXISTS {Table}_due ON {Qualified} (source, next_attempt_at) WHERE completed_at IS NULL;
CREATE INDEX IF NOT EXISTS {Table}_completed ON {Qualified} (completed_at) WHERE completed_at IS NOT NULL;";

    /// <summary>Insert one alert, due at once, unless one with the same id exists. Marten positional parameters: id,
    /// source, kind, payload (jsonb text). Queued into an admit session so it commits with the Issues.</summary>
    internal const string EnqueueSql =
        $"INSERT INTO {Qualified} (id, source, kind, payload, raised_at, next_attempt_at) "
        + "VALUES (?, ?, ?, ?::jsonb, now(), now()) ON CONFLICT (id) DO NOTHING";

    /// <summary>Create the table and its indexes if they do not exist (idempotent, safe to race).</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await EnsureAsync(conn, ct);
    }

    /// <summary>Create the table on an open connection (the admit sink's lazy ensure).</summary>
    public static async Task EnsureAsync(NpgsqlConnection conn, CancellationToken ct = default)
    {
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

    /// <summary>Delete completed alerts finished before <paramref name="cutoff"/> (the alert history's keep window).
    /// Pending ones are never pruned. Returns the rows removed; 0 when the table does not exist yet.</summary>
    public static async Task<int> PruneAsync(string connectionString, DateTimeOffset cutoff, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn))
        {
            exists.Parameters.AddWithValue("t", Qualified);
            if (await exists.ExecuteScalarAsync(ct) is not true)
                return 0;
        }
        await using var cmd = new NpgsqlCommand(
            $"DELETE FROM {Qualified} WHERE completed_at IS NOT NULL AND completed_at < @cutoff", conn);
        cmd.Parameters.AddWithValue("cutoff", cutoff.ToUniversalTime());
        return await cmd.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>One row of the alert outbox, as <see cref="AlertOutbox.ListAsync"/> reads it (diagnostics and tests).</summary>
public sealed record AlertOutboxRow(
    Guid Id, string Source, AlertEvent Alert, DateTimeOffset RaisedAt, int Attempts, DateTimeOffset NextAttemptAt,
    IReadOnlyList<ChannelDelivery> Deliveries, DateTimeOffset? CompletedAt);

/// <summary>Writes into and reads of the alert outbox (TOBS-128).</summary>
public static class AlertOutbox
{
    private const string T = AlertOutboxSchema.Qualified;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The stored form of an alert.</summary>
    public static string Serialize(AlertEvent alert) => JsonSerializer.Serialize(alert, Json);

    /// <summary>An alert from its stored form.</summary>
    public static AlertEvent Deserialize(string json) =>
        JsonSerializer.Deserialize<AlertEvent>(json, Json) ?? throw new JsonException("An outbox alert payload is null.");

    internal static string SerializeDeliveries(IReadOnlyList<ChannelDelivery> deliveries) =>
        JsonSerializer.Serialize(
            deliveries.Select(d => new AlertDeliveryRow(d.Channel, AlertHistory.OutcomeName(d.Outcome), d.Reason)).ToList(), Json);

    internal static IReadOnlyList<ChannelDelivery> DeserializeDeliveries(string json) =>
        [.. (JsonSerializer.Deserialize<List<AlertDeliveryRow>>(json, Json) ?? [])
            .Select(r => new ChannelDelivery(r.Channel, AlertHistory.ParseOutcome(r.Outcome), r.Reason))];

    /// <summary>
    /// Queue the batch's alerts into an admit <paramref name="session"/> (TOBS-128), so they commit with its Issues or
    /// not at all. Each is built from its Issue as the batch writes it, so a new Issue's alert carries the short number
    /// the same write gave it (TOBS-98): call after the numbers are assigned. An alert whose Issue is not in the batch
    /// is a caller bug and throws, failing the write rather than dropping the alert.
    /// </summary>
    public static void Enqueue(IDocumentSession session, IReadOnlyList<IssueAlertIntent> alerts, IReadOnlyList<Issue> issues)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (alerts.Count == 0)
            return;
        var byId = issues.ToDictionary(i => i.Id);
        foreach (var intent in alerts)
        {
            if (!byId.TryGetValue(intent.IssueId, out var issue))
                throw new InvalidOperationException($"Alert {intent.Id} names Issue {intent.IssueId}, which is not in the batch.");
            var kind = Enum.Parse<AlertKind>(intent.Kind);
            var alert = AlertEvent.ForIssue(kind, issue, intent.Count, intent.VersionSequence);
            session.QueueSqlCommand(AlertOutboxSchema.EnqueueSql, intent.Id, AlertSources.Evaluator, kind.ToString(), Serialize(alert));
        }
    }

    /// <summary>Insert one alert, due at once, on an open connection inside <paramref name="tx"/> (the health-event
    /// log writes its alert with the event row, TOBS-128). An alert with the same id already there is kept.</summary>
    public static async Task EnqueueAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid id, string source, AlertEvent alert, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand(
            $"INSERT INTO {T} (id, source, kind, payload, raised_at, next_attempt_at) "
            + "VALUES (@id, @source, @kind, @payload, now(), now()) ON CONFLICT (id) DO NOTHING", conn, tx);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("source", source);
        cmd.Parameters.AddWithValue("kind", alert.Kind.ToString());
        cmd.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Jsonb) { Value = Serialize(alert) });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Every outbox row of <paramref name="source"/> (or all), oldest first. Empty before the table exists.</summary>
    public static async Task<IReadOnlyList<AlertOutboxRow>> ListAsync(
        string connectionString, string? source = null, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn))
        {
            exists.Parameters.AddWithValue("t", T);
            if (await exists.ExecuteScalarAsync(ct) is not true)
                return [];
        }
        await using var cmd = new NpgsqlCommand(
            $@"SELECT id, source, payload::text, raised_at, attempts, next_attempt_at, deliveries::text, completed_at
               FROM {T} WHERE (@source::text IS NULL OR source = @source) ORDER BY raised_at, id", conn);
        cmd.Parameters.Add(new NpgsqlParameter("source", NpgsqlDbType.Text) { Value = (object?)source ?? DBNull.Value });
        var rows = new List<AlertOutboxRow>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            rows.Add(new AlertOutboxRow(
                r.GetGuid(0), r.GetString(1), Deserialize(r.GetString(2)), Utc(r.GetFieldValue<DateTime>(3)), r.GetInt32(4),
                Utc(r.GetFieldValue<DateTime>(5)), DeserializeDeliveries(r.GetString(6)),
                r.IsDBNull(7) ? null : Utc(r.GetFieldValue<DateTime>(7))));
        }
        return rows;
    }

    internal static DateTimeOffset Utc(DateTime t) => new(DateTime.SpecifyKind(t, DateTimeKind.Utc));
}

/// <summary>
/// The Postgres <see cref="IAlertOutbox"/> for one host's alerts (<paramref name="source"/>, see
/// <see cref="AlertSources"/>), TOBS-128. Claims use <c>FOR UPDATE SKIP LOCKED</c>, so any number of replicas can
/// deliver from the same table without taking the same alert. Completing an alert and appending it to the alert
/// history are one transaction, fenced by the claim token, so an alert is recorded exactly once. Ensures the outbox and
/// history tables before its first claim (and again after a failed one, in case a table was dropped).
/// </summary>
public sealed class PostgresAlertOutbox(string connectionString, string source) : IAlertOutbox
{
    private const string T = AlertOutboxSchema.Qualified;
    private volatile bool _ensured;

    public async Task<ClaimedAlert?> ClaimAsync(TimeSpan lease, CancellationToken ct = default)
    {
        if (!_ensured)
        {
            await AlertOutboxSchema.EnsureAsync(connectionString, ct);
            await AlertHistorySchema.EnsureAsync(connectionString, ct);
            _ensured = true;
        }
        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            var token = Guid.NewGuid();
            await using var cmd = new NpgsqlCommand(
                $@"UPDATE {T} o SET claim_token = @token, next_attempt_at = now() + @lease
                   FROM (SELECT id FROM {T}
                         WHERE source = @source AND completed_at IS NULL AND next_attempt_at <= now()
                         ORDER BY next_attempt_at, raised_at, id LIMIT 1 FOR UPDATE SKIP LOCKED) due
                   WHERE o.id = due.id
                   RETURNING o.id, o.payload::text, o.raised_at, o.attempts, o.deliveries::text", conn);
            cmd.Parameters.AddWithValue("token", token);
            cmd.Parameters.AddWithValue("lease", lease);
            cmd.Parameters.AddWithValue("source", source);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct))
                return null;
            return new ClaimedAlert(
                r.GetGuid(0), token, AlertOutbox.Deserialize(r.GetString(1)), AlertOutbox.Utc(r.GetFieldValue<DateTime>(2)),
                r.GetInt32(3), AlertOutbox.DeserializeDeliveries(r.GetString(4)));
        }
        catch
        {
            _ensured = false;
            throw;
        }
    }

    public async Task<bool> SaveProgressAsync(ClaimedAlert claim, IReadOnlyList<ChannelDelivery> deliveries, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $"UPDATE {T} SET deliveries = @d WHERE id = @id AND claim_token = @token AND completed_at IS NULL", conn);
        Fence(cmd, claim);
        cmd.Parameters.Add(new NpgsqlParameter("d", NpgsqlDbType.Jsonb) { Value = AlertOutbox.SerializeDeliveries(deliveries) });
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> RetryLaterAsync(
        ClaimedAlert claim, int attempts, IReadOnlyList<ChannelDelivery> deliveries, TimeSpan delay, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $@"UPDATE {T} SET deliveries = @d, attempts = @attempts, next_attempt_at = now() + @delay, claim_token = NULL
               WHERE id = @id AND claim_token = @token AND completed_at IS NULL", conn);
        Fence(cmd, claim);
        cmd.Parameters.Add(new NpgsqlParameter("d", NpgsqlDbType.Jsonb) { Value = AlertOutbox.SerializeDeliveries(deliveries) });
        cmd.Parameters.AddWithValue("attempts", attempts);
        cmd.Parameters.AddWithValue("delay", delay);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> CompleteAsync(ClaimedAlert claim, int attempts, DispatchedAlert record, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand(
            $@"UPDATE {T} SET deliveries = @d, attempts = @attempts, completed_at = now(), claim_token = NULL
               WHERE id = @id AND claim_token = @token AND completed_at IS NULL", conn, tx))
        {
            Fence(cmd, claim);
            cmd.Parameters.Add(new NpgsqlParameter("d", NpgsqlDbType.Jsonb) { Value = AlertOutbox.SerializeDeliveries(record.Deliveries) });
            cmd.Parameters.AddWithValue("attempts", attempts);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1)
            {
                await tx.RollbackAsync(ct);
                return false;
            }
        }
        await AlertHistory.AppendAsync(conn, tx, [record], ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static void Fence(NpgsqlCommand cmd, ClaimedAlert claim)
    {
        cmd.Parameters.AddWithValue("id", claim.Id);
        cmd.Parameters.AddWithValue("token", claim.ClaimToken);
    }
}

/// <summary>Resolves the channels an outbox alert is delivered through, fresh for every attempt (TOBS-128): the saved
/// <see cref="ChannelSettings"/> (with <paramref name="fallback"/> when they enable none, see
/// <see cref="ChannelFactory.Live"/>) and the enforcement gate from the saved <see cref="InstanceSettings"/>, so admin
/// edits apply to the next attempt without a restart.</summary>
public static class AlertChannels
{
    public static Func<CancellationToken, Task<AlertChannelSet>> Resolver(
        IDocumentStore store, HttpClient http, IReadOnlyList<INotificationChannel> fallback) =>
        async ct =>
        {
            await using var session = store.QuerySession();
            var settings = await session.LoadAsync<ChannelSettings>(ChannelSettings.SingletonId, ct);
            var instance = await session.LoadAsync<InstanceSettings>(InstanceSettings.SingletonId, ct) ?? new InstanceSettings();
            var (channels, routing) = ChannelFactory.Live(settings, http, fallback);
            return new AlertChannelSet(channels, routing, EnforcementGate.Resolve(instance, null));
        };
}
