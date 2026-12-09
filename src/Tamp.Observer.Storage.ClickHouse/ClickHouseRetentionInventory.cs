using System.Globalization;
using ClickHouse.Client.ADO;
using ClickHouse.Client.Utility;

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
/// replaced is not counted twice). The oldest row is by the column the TTL keys on: <c>received_at</c> for spans and logs
/// (TOBS-137), the bucket time for the rollup (TOBS-156), read only when the table holds rows, since <c>min()</c> over
/// no rows reads 0 rather than NULL here. The tables have no partition key, so <c>system.parts</c> carries no min time
/// for them, and a plain <c>min()</c> reads that column from every part (TOBS-185). It is found in bounded steps
/// instead: the part whose TTL information (<c>delete_ttl_info_min</c>) is earliest is the one that holds the oldest
/// row, its own oldest row is read, and that time bounds a <c>min()</c> over the table whose filter the
/// <c>received_at</c> skip index (and, for the rollup, the sort key) answers by skipping the granules wholly newer
/// than it. The answer is exact even when the TTL information points at the wrong part (a part written before the
/// TTL, or under another window): the bound then only reads more. Retention on this
/// tier is MergeTree TTL, applied by a background merge, so an expired row stays readable until the next TTL merge;
/// <see cref="ClickHouseInventory.TtlMergeInterval"/> reports how far apart those are.
/// </summary>
public static class ClickHouseRetentionInventory
{
    /// <summary>The retained types, in display order: the type, its tables, the SQL over the first table that yields
    /// its oldest row in Unix nanoseconds, and the filter that keeps the rows no newer than a <c>{bound:Int64}</c>
    /// time in Unix nanoseconds.</summary>
    public static readonly IReadOnlyList<(string Type, string[] Tables, string OldestSql, string NoNewerThanSql)> Types =
    [
        ("spans", [ClickHouseSchema.SpansTable], ReceivedOldest, ReceivedNoNewer),
        ("logs", [ClickHouseSchema.LogsTable], ReceivedOldest, ReceivedNoNewer),
        // The backfill twins (TOBS-66) are part of the rollup's footprint and expire with it.
        ("rollup",
            [.. ClickHouseRollupSchema.RollupTables, .. ClickHouseRollupSchema.RollupTables.Select(ClickHouseRollupSchema.Backfill)],
            "min(bucket_start)", "bucket_start <= {bound:Int64}"),
    ];

    private const string ReceivedOldest = "toUnixTimestamp64Nano(min(received_at))";
    private const string ReceivedNoNewer = "received_at <= fromUnixTimestamp64Nano({bound:Int64}, 'UTC')";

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
        foreach (var (type, tables, oldestSql, noNewerSql) in Types)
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
                oldest = await OldestAsync(conn, tables[0], oldestSql, noNewerSql, ct);
            rows.Add(new ClickHouseTableUsage(type, bytes, count, oldest));
        }

        return new ClickHouseInventory(rows, await TtlMergeIntervalAsync(conn, ct));
    }

    // The oldest row of a table that holds rows, without reading its TTL column from every part (TOBS-185).
    private static async Task<long> OldestAsync(
        ClickHouseConnection conn, string table, string oldestSql, string noNewerSql, CancellationToken ct)
    {
        // 1) The part whose TTL information is earliest: the TTL is monotonic in the column it keys on, so that part
        //    holds the oldest row. Parts without TTL information read the epoch here and are picked first, which
        //    costs reads, never correctness. The earliest-written part breaks ties.
        string? part;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
SELECT name FROM system.parts
WHERE database = currentDatabase() AND table = {table:String} AND active AND rows > 0
ORDER BY delete_ttl_info_min, min_block_number
LIMIT 1";
            cmd.AddParameter("table", "String", table);
            part = await cmd.ExecuteScalarAsync(ct) as string;
        }

        // 2) That part's oldest row, a time the table's oldest row cannot be newer than. The part is read alone.
        long? bound = null;
        if (part is not null)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT toInt64({oldestSql}), count() FROM {table} WHERE _part = {{part:String}}";
            cmd.AddParameter("part", "String", part);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            // A merge may have replaced the part since it was listed; then it reads no rows and there is no bound.
            if (await reader.ReadAsync(ct) && Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture) > 0)
                bound = Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture);
        }

        // 3) The oldest row no newer than the bound: exact, as every older row passes the filter, and the granules
        //    wholly newer than the bound are skipped. Without a bound, the whole table.
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = bound is null
                ? $"SELECT toInt64({oldestSql}) FROM {table}"
                : $"SELECT toInt64({oldestSql}) FROM {table} WHERE {noNewerSql}";
            if (bound is { } b)
                cmd.AddParameter("bound", "Int64", b);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }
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
