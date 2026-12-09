using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The bytes of quarantined raw items and resources, kept for replay (TOBS-133). One row per
/// <see cref="QuarantinedEvent"/> that kept its payload, under the record's id: the whole raw item, or a standalone OTLP
/// payload (<c>TracesData</c>, <c>LogsData</c> or <c>MetricsData</c>, as the record's signal says) holding only the
/// rejected resource. Kept apart from the record so the record stays small to list and count, and so the bytes can be
/// pruned on their own while the record stays.
/// <para>
/// Bounded two ways by the retention pass (<see cref="PruneAsync"/>): a row older than the keep window is removed, and
/// when the rows left still hold more than the size cap, the oldest go until they fit. A record whose bytes are gone
/// keeps its reason, claimed project and size.
/// </para>
/// </summary>
public static class QuarantinePayloadSchema
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The table name, unqualified (it lives in the <c>observer</c> schema).</summary>
    public const string Table = "observer_quarantine_payload";

    internal const string Qualified = $"{Schema}.{Table}";

    private const long DdlLockKey = 0x746F62735F717031; // "tobs_qp1"

    private static readonly string Create = $@"
CREATE SCHEMA IF NOT EXISTS {Schema};
CREATE TABLE IF NOT EXISTS {Qualified} (
    id             uuid        PRIMARY KEY,
    quarantined_at timestamptz NOT NULL,
    signal         text        NOT NULL,
    size_bytes     integer     NOT NULL,
    payload        bytea       NOT NULL
);
CREATE INDEX IF NOT EXISTS {Table}_at ON {Qualified} (quarantined_at);";

    /// <summary>Insert one payload unless one with the same id exists (a retried write). Marten positional parameters:
    /// id, quarantined at, signal, size, payload. Queued into the session that stores the record.</summary>
    internal const string InsertSql =
        $"INSERT INTO {Qualified} (id, quarantined_at, signal, size_bytes, payload) VALUES (?, ?, ?, ?, ?) "
        + "ON CONFLICT (id) DO NOTHING";

    /// <summary>Create the table if it does not exist (idempotent, safe to race).</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await EnsureAsync(conn, ct);
    }

    /// <summary>Create the table on an open connection (the writers' lazy ensure).</summary>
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

    /// <summary>
    /// Remove payloads quarantined before <paramref name="cutoff"/>, then, while the rest hold more than
    /// <paramref name="maxTotalBytes"/>, the oldest of them. The records stay. Returns the rows removed; 0 when the
    /// table does not exist yet.
    /// </summary>
    public static async Task<long> PruneAsync(
        string connectionString, DateTimeOffset cutoff, long maxTotalBytes, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn))
        {
            exists.Parameters.AddWithValue("t", Qualified);
            if (await exists.ExecuteScalarAsync(ct) is not true)
                return 0;
        }

        long removed;
        await using (var byAge = new NpgsqlCommand($"DELETE FROM {Qualified} WHERE quarantined_at < @cutoff", conn))
        {
            byAge.Parameters.AddWithValue("cutoff", cutoff.ToUniversalTime());
            removed = await byAge.ExecuteNonQueryAsync(ct);
        }

        // Newest first, keep rows while the running total fits under the cap; the rest go.
        await using (var bySize = new NpgsqlCommand($@"
DELETE FROM {Qualified} p
USING (
    SELECT id, sum(size_bytes::bigint) OVER (ORDER BY quarantined_at DESC, id DESC) AS running
    FROM {Qualified}
) r
WHERE p.id = r.id AND r.running > @cap", conn))
        {
            bySize.Parameters.AddWithValue("cap", Math.Max(0, maxTotalBytes));
            removed += await bySize.ExecuteNonQueryAsync(ct);
        }
        return removed;
    }
}

/// <summary>One kept quarantine payload, as <see cref="QuarantinePayloads.ReadAsync"/> returns it.</summary>
public sealed record QuarantinePayload(Guid Id, DateTimeOffset QuarantinedAt, string Signal, byte[] Payload);

/// <summary>Writes and reads of quarantined records with their payloads (TOBS-133).</summary>
public static class QuarantinePayloads
{
    /// <summary>Store each record in <paramref name="session"/>, and queue its payload, when it has one, into the same
    /// transaction. Both are idempotent by the record's id. The caller ensures the table first.</summary>
    public static void Enqueue(IDocumentSession session, IEnumerable<QuarantinedResource> quarantined)
    {
        ArgumentNullException.ThrowIfNull(session);
        foreach (var q in quarantined)
        {
            session.Store(q.Record);
            if (q.Payload is { } payload)
                session.QueueSqlCommand(QuarantinePayloadSchema.InsertSql,
                    q.Record.Id, q.Record.QuarantinedAt.ToUniversalTime(), q.Record.Signal, payload.Length, payload);
        }
    }

    /// <summary>The kept payload of the quarantine record <paramref name="id"/>, or null when none is kept (it was
    /// not kept, or retention removed it). For replay and diagnostics.</summary>
    public static async Task<QuarantinePayload?> ReadAsync(string connectionString, Guid id, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn))
        {
            exists.Parameters.AddWithValue("t", QuarantinePayloadSchema.Qualified);
            if (await exists.ExecuteScalarAsync(ct) is not true)
                return null;
        }
        await using var cmd = new NpgsqlCommand(
            $"SELECT id, quarantined_at, signal, payload FROM {QuarantinePayloadSchema.Qualified} WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct))
            return null;
        return new QuarantinePayload(
            r.GetGuid(0), new DateTimeOffset(r.GetDateTime(1), TimeSpan.Zero), r.GetString(2), (byte[])r.GetValue(3));
    }
}
