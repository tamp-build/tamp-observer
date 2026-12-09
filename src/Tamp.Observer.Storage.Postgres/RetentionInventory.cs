using Npgsql;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>One retained data type as Postgres sees it: its on-disk size (table + indexes + TOAST) and the event
/// time of its oldest row in Unix nanoseconds. Null where the table does not exist yet or holds no rows.</summary>
public sealed record RetentionInventoryRow(string Type, long? SizeBytes, long? OldestUnixNano);

/// <summary>
/// What Postgres can honestly report about each data type the retention scheduler prunes (TOBS-33): size and
/// oldest record. Replay's size includes the blob payload its sessions recorded (TOBS-126), not a reading of the blob
/// volume. The oldest-row reads use the time indexes the retention deletes already rely on, so they stay
/// cheap on a large table. Volume capacity is NOT here: Postgres does not expose the filesystem it sits on.
/// </summary>
public static class RetentionInventory
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The retained types, in display order: name, the tables that hold it, and the SQL expression of its
    /// event time on the first table.</summary>
    public static readonly IReadOnlyList<(string Type, string[] Tables, string OldestExpr)> Types =
    [
        ("spans", ["mt_doc_ingestedspan"], "(data->>'StartUnixNano')::bigint"),
        ("logs", ["mt_doc_ingestedlog"], "(data->>'TimeUnixNano')::bigint"),
        ("metrics", ["mt_doc_ingestedmetric"], "(data->>'TimeUnixNano')::bigint"),
        // The backfill twins (TOBS-74) are part of the rollup's footprint and pruned with it.
        ("rollup", [.. RollupSchema.RollupTables, .. RollupSchema.RollupTables.Select(RollupSchema.Backfill)], "bucket_start"),
        // Pruned by end time (open events are kept), so the oldest record is the earliest end, an open event
        // counting as ending now.
        ("health-events", [HealthEventSchema.Table], "(extract(epoch from COALESCE(ended_at, now())) * 1000000000)::bigint"),
        // The alert history (TOBS-99), pruned by when each alert fired.
        ("alerts", [AlertHistorySchema.Table], "(extract(epoch from fired_at) * 1000000000)::bigint"),
        // Session replay (TOBS-126), pruned by when each session's last chunk arrived. Its size adds the payload the
        // sessions record in the blob store to the metadata table, since the blobs are most of it.
        (Replay, ["mt_doc_replaysession"], ReplayRetention.LastEventUnixNanoExpr),
    ];

    /// <summary>The replay row's type.</summary>
    public const string Replay = "replay";

    public static async Task<IReadOnlyList<RetentionInventoryRow>> ReadAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        var rows = new List<RetentionInventoryRow>(Types.Count);
        foreach (var (type, tables, oldestExpr) in Types)
        {
            long? size = null;
            var timeTableExists = false;
            foreach (var t in tables)
            {
                // to_regclass is NULL for a table not created yet (metrics before the first point), so the size
                // reads NULL rather than failing.
                await using var cmd = new NpgsqlCommand("SELECT pg_total_relation_size(to_regclass(@t))", conn);
                cmd.Parameters.AddWithValue("t", $"{Schema}.{t}");
                if (await cmd.ExecuteScalarAsync(ct) is not long bytes)
                    continue;
                size = (size ?? 0) + bytes;
                timeTableExists |= t == tables[0];
            }
            if (type == Replay && timeTableExists)
            {
                await using var cmd = new NpgsqlCommand(
                    $"SELECT COALESCE(sum((data ->> 'PayloadBytes')::bigint), 0)::bigint FROM {Schema}.{tables[0]}", conn);
                if (await cmd.ExecuteScalarAsync(ct) is long payload)
                    size = (size ?? 0) + payload;
            }

            long? oldest = null;
            if (timeTableExists)
            {
                await using var cmd = new NpgsqlCommand($"SELECT min({oldestExpr}) FROM {Schema}.{tables[0]}", conn);
                if (await cmd.ExecuteScalarAsync(ct) is long o)
                    oldest = o;
            }
            rows.Add(new RetentionInventoryRow(type, size, oldest));
        }
        return rows;
    }
}
