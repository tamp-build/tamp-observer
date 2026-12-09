using System.Globalization;
using ClickHouse.Client.ADO;

namespace Tamp.Observer.Storage.ClickHouse;

/// <summary>One retained data type as the ClickHouse tier holds it: the bytes its active parts take on disk, the rows
/// in them, and the time its TTL is measured from for its oldest row, in Unix nanoseconds (null when it holds no
/// rows).</summary>
public sealed record ClickHouseTableUsage(string Type, long SizeBytes, long Rows, long? OldestUnixNano);

/// <summary>What <see cref="ClickHouseRetentionInventory.ReadAsync"/> found: a row per retained type whose tables
/// exist, and how often the server runs the merges that apply TTL, which is how late an expired row may still be
/// read.</summary>
public sealed record ClickHouseInventory(IReadOnlyList<ClickHouseTableUsage> Types, TimeSpan TtlMergeInterval);

/// <summary>
/// The Storage and health page's retention rows for the data the ClickHouse tier holds (TOBS-173): spans, logs and the
/// rollup's columnar copy. Sizes and row counts come from <c>system.parts</c> (active parts only, so a part a merge has
/// replaced is not counted twice). The tables have no partition key, so the oldest row is a <c>min()</c> over the column
/// the TTL keys on: <c>received_at</c> for spans and logs (TOBS-137), the bucket time for the rollup (TOBS-156), read
/// only when the table holds rows, since <c>min()</c> over no rows reads 0 rather than NULL here. Retention on this
/// tier is MergeTree TTL, applied by a background merge, so an expired row stays readable until the next TTL merge;
/// <see cref="ClickHouseInventory.TtlMergeInterval"/> reports how far apart those are.
/// </summary>
public static class ClickHouseRetentionInventory
{
    /// <summary>The retained types, in display order: the type, its tables, and the SQL over the first table that
    /// yields its oldest row in Unix nanoseconds.</summary>
    public static readonly IReadOnlyList<(string Type, string[] Tables, string OldestSql)> Types =
    [
        ("spans", [ClickHouseSchema.SpansTable], "toUnixTimestamp64Nano(min(received_at))"),
        ("logs", [ClickHouseSchema.LogsTable], "toUnixTimestamp64Nano(min(received_at))"),
        // The backfill twins (TOBS-66) are part of the rollup's footprint and expire with it.
        ("rollup",
            [.. ClickHouseRollupSchema.RollupTables, .. ClickHouseRollupSchema.RollupTables.Select(ClickHouseRollupSchema.Backfill)],
            "min(bucket_start)"),
    ];

    /// <summary>ClickHouse's own default for <c>merge_with_ttl_timeout</c>, used when the server does not report it.</summary>
    public static readonly TimeSpan DefaultTtlMergeInterval = TimeSpan.FromHours(4);

    public static async Task<ClickHouseInventory> ReadAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);

        var existing = new HashSet<string>(StringComparer.Ordinal);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM system.tables WHERE database = currentDatabase()";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                existing.Add(reader.GetString(0));
        }

        var parts = new Dictionary<string, (long Bytes, long Rows)>(StringComparer.Ordinal);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
SELECT table, toInt64(sum(bytes_on_disk)), toInt64(sum(rows))
FROM system.parts
WHERE database = currentDatabase() AND active
GROUP BY table";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                parts[reader.GetString(0)] = (reader.GetInt64(1), reader.GetInt64(2));
        }

        var rows = new List<ClickHouseTableUsage>(Types.Count);
        foreach (var (type, tables, oldestSql) in Types)
        {
            if (!tables.Any(existing.Contains))
                continue;
            long bytes = 0, count = 0;
            foreach (var t in tables)
            {
                if (parts.TryGetValue(t, out var p))
                    (bytes, count) = (bytes + p.Bytes, count + p.Rows);
            }
            long? oldest = null;
            if (existing.Contains(tables[0]) && parts.TryGetValue(tables[0], out var first) && first.Rows > 0)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT toInt64({oldestSql}) FROM {tables[0]}";
                oldest = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
            }
            rows.Add(new ClickHouseTableUsage(type, bytes, count, oldest));
        }

        return new ClickHouseInventory(rows, await TtlMergeIntervalAsync(conn, ct));
    }

    private static async Task<TimeSpan> TtlMergeIntervalAsync(ClickHouseConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM system.merge_tree_settings WHERE name = 'merge_with_ttl_timeout'";
        return await cmd.ExecuteScalarAsync(ct) is string value
            && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
                ? TimeSpan.FromSeconds(seconds)
                : DefaultTtlMergeInterval;
    }
}
