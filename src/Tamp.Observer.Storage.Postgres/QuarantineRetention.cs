using Npgsql;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Time-based pruning of the quarantine records themselves (TOBS-154). Their bytes have their own, shorter window
/// (<see cref="QuarantinePayloadSchema.PruneAsync"/>, TOBS-133), but without this the records were kept forever, so a
/// misconfigured sender that keeps sending to an unknown project grew the table without bound.
/// <para>
/// A record goes once it was quarantined longer ago than the keep window, and any bytes still kept for it go in the
/// same statement, so a payload never outlives its record whatever the two windows are. The delete is batched: each
/// statement removes at most a bounded number of records, picked off the computed index Marten keeps over
/// <c>QuarantinedAt</c> (<see cref="ObserverStoreConfiguration"/>), so a first pass over a large backlog never holds
/// one long transaction over the whole table, and every batch is an index range scan.
/// </para>
/// </summary>
public static class QuarantineRetention
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The Marten table of <see cref="QuarantinedEvent"/>, unqualified.</summary>
    public const string Table = "mt_doc_quarantinedevent";

    /// <summary>The most records one delete statement removes.</summary>
    public const int DefaultBatchSize = 5000;

    /// <summary>A record's quarantine time as a <c>timestamptz</c>, written exactly as Marten writes its computed index
    /// over <see cref="QuarantinedEvent.QuarantinedAt"/>, so predicates, ordering and <c>min()</c> over it are
    /// served by that index.</summary>
    public static string QuarantinedAtExpr => $"{Schema}.mt_immutable_timestamptz(data ->> 'QuarantinedAt')";

    /// <summary>One batch of the delete, with <c>@cutoff</c> (timestamptz) and <c>@batch</c> (int) parameters: the
    /// oldest records quarantined before the cutoff, at most a batch of them, and the bytes kept for them when
    /// <paramref name="withPayloads"/>. Yields the records removed.</summary>
    public static string PruneBatchSql(bool withPayloads)
    {
        var records = $@"
    DELETE FROM {Schema}.{Table}
    WHERE id IN (
        SELECT id FROM {Schema}.{Table}
        WHERE {QuarantinedAtExpr} < @cutoff
        ORDER BY {QuarantinedAtExpr}
        LIMIT @batch)
    RETURNING id";
        // A data-modifying WITH runs to completion whether or not the query reads it.
        var payloads = withPayloads
            ? $@",
payloads AS (
    DELETE FROM {QuarantinePayloadSchema.Qualified} p USING gone WHERE p.id = gone.id)"
            : "";
        return $"WITH gone AS ({records}){payloads}\nSELECT count(*) FROM gone";
    }

    /// <summary>
    /// Remove quarantine records quarantined before <paramref name="cutoff"/>, and the bytes kept for them, at most
    /// <paramref name="batchSize"/> records per statement until none is left. Returns the records removed; 0 when the
    /// table does not exist yet.
    /// </summary>
    public static async Task<long> PruneAsync(
        string connectionString, DateTimeOffset cutoff, int batchSize = DefaultBatchSize, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        if (!await ExistsAsync(conn, $"{Schema}.{Table}", ct))
            return 0;
        var sql = PruneBatchSql(await ExistsAsync(conn, QuarantinePayloadSchema.Qualified, ct));

        long removed = 0;
        while (true)
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("cutoff", cutoff.ToUniversalTime());
            cmd.Parameters.AddWithValue("batch", batchSize);
            var batch = await cmd.ExecuteScalarAsync(ct) is long n ? n : 0;
            removed += batch;
            if (batch < batchSize)
                return removed;
        }
    }

    private static async Task<bool> ExistsAsync(NpgsqlConnection conn, string qualified, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn);
        cmd.Parameters.AddWithValue("t", qualified);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }
}
