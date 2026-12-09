using Npgsql;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Instance-wide reads over the materialized signal rollup on the Postgres floor (TOBS-33). The evaluator keeps
/// the rollup in Postgres whatever the read tier is (CompositeTieredEventSink routes rollups there). The Postgres
/// floor serves its ingest-health read from here, and so does the ClickHouse store through the floor (TOBS-135);
/// DuckDB reads the same tables through its attach.
/// </summary>
public static class RollupReads
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    // Counts per (output bucket, signal). The output bucket index is computed server-side so the row count is
    // bounded by buckets x signals, not by rollup rows x services. Volume adds the backfill twin (TOBS-74), which
    // holds only what the live rollup never counted, exactly as the other rollup reads do.
    private static string CountsSql(bool withBackfill) => $@"
SELECT (bucket_start - @s) / @w AS b, signal,
       sum(event_count)::bigint, sum(error_count)::bigint, sum(bytes)::bigint, max(admit_max)::bigint
FROM {RollupSchema.LiveAndBackfill(RollupSchema.SignalTable,
    "bucket_start, signal, event_count, error_count, bytes, admit_max", "bucket_start >= @s AND bucket_start < @e", withBackfill)} r
GROUP BY 1, 2";

    // The raw-bucket wait histogram summed element-wise per output bucket. Rows written before the wait was
    // measured have a NULL admit_hist and contribute nothing. The backfill twin is not read: a backfill rebuilds
    // counts from stored documents and has no raw-bucket wait to report.
    private static readonly string AdmitSql = $@"
SELECT b, array_agg(total ORDER BY i)
FROM (
    SELECT (r.bucket_start - @s) / @w AS b, h.i, sum(h.v)::bigint AS total
    FROM {Schema}.observer_rollup_signal r, unnest(r.admit_hist) WITH ORDINALITY AS h(v, i)
    WHERE r.bucket_start >= @s AND r.bucket_start < @e AND r.admit_hist IS NOT NULL
    GROUP BY 1, 2
) x
GROUP BY b";

    /// <summary>The ingest-health history over <paramref name="window"/>, or null when the rollup table (or its
    /// raw-bucket wait columns) does not exist yet: a fresh install before the evaluator first booted, or an
    /// evaluator older than the API.</summary>
    public static async Task<IReadOnlyList<IngestHealthBucket>?> IngestHealthSeriesAsync(
        string connectionString, TimeWindow window, int buckets, CancellationToken ct = default)
    {
        // The twin may not exist yet (TOBS-79: API upgraded before the evaluator's schema ensure): read the live
        // rollup alone rather than reporting the whole history as unavailable.
        try { return await ReadAsync(connectionString, window, buckets, withBackfill: true, ct); }
        catch (PostgresException ex) when (ex.SqlState == "42P01")
        {
            try { return await ReadAsync(connectionString, window, buckets, withBackfill: false, ct); }
            catch (PostgresException ex2) when (ex2.SqlState is "42P01" or "42703") { return null; }
        }
        catch (PostgresException ex) when (ex.SqlState == "42703")
        {
            return null; // undefined column: no rollup to read yet.
        }
    }

    private static async Task<IReadOnlyList<IngestHealthBucket>> ReadAsync(
        string connectionString, TimeWindow window, int buckets, bool withBackfill, CancellationToken ct)
    {
        var folder = new IngestHealthFolder(window, buckets);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        var admit = new Dictionary<long, long[]>();
        await using (var cmd = Command(conn, AdmitSql, window, folder.WidthNano))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                admit[r.GetInt64(0)] = r.GetFieldValue<long[]>(1);

        await using (var cmd = Command(conn, CountsSql(withBackfill), window, folder.WidthNano))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                var b = r.GetInt64(0);
                // The wait histogram is per output bucket, not per signal: hand it over once per bucket.
                admit.Remove(b, out var hist);
                folder.Add(r.GetString(1), window.StartUnixNano + b * folder.WidthNano,
                    r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), hist, r.GetInt64(5));
            }
        return folder.Build();
    }

    private static NpgsqlCommand Command(NpgsqlConnection conn, string sql, TimeWindow window, long width)
    {
        var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("s", window.StartUnixNano);
        cmd.Parameters.AddWithValue("e", window.EndUnixNano);
        cmd.Parameters.AddWithValue("w", width);
        return cmd;
    }
}
