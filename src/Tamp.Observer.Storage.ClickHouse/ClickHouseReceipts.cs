using ClickHouse.Client.ADO;
using ClickHouse.Client.Utility;

namespace Tamp.Observer.Storage.ClickHouse;

/// <summary>
/// Which receipts' telemetry the ClickHouse tier already holds (TOBS-214). Every span and log row carries the receipt
/// of the raw item it was admitted from, so a receipt with rows here had its write land, at least that far. The
/// quarantine re-admission asks before it writes: the tier's insert deduplication only remembers the last
/// <see cref="ClickHouseSchema.DedupWindow"/> blocks of each table, and quarantined telemetry is usually older than
/// that, so without this a write that had landed before the item was quarantined would be stored twice.
/// </summary>
public static class ClickHouseReceipts
{
    // Receipts per query, so the array parameter stays a modest size.
    private const int Chunk = 1000;

    // The rows are looked for within this much of the received times asked about, which the received_at minmax index
    // turns into a read of only the parts that can hold them.
    private static readonly TimeSpan Slack = TimeSpan.FromMinutes(1);

    /// <summary>The (receipt, project) pairs among <paramref name="receipts"/> that the spans or logs table holds a
    /// row for. Each receipt is given with when it was received, which its rows carry.</summary>
    public static async Task<IReadOnlySet<(string ReceiptId, Guid ProjectId)>> LandedAsync(
        string connectionString, IReadOnlyCollection<(string ReceiptId, DateTimeOffset ReceivedAt)> receipts,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receipts);
        var found = new HashSet<(string ReceiptId, Guid ProjectId)>();
        if (receipts.Count == 0)
            return found;

        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync(ct);
        foreach (var chunk in receipts.Where(r => r.ReceiptId.Length > 0).Chunk(Chunk))
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $@"
SELECT DISTINCT receipt_id, project_id FROM (
    SELECT receipt_id, project_id FROM {ClickHouseSchema.SpansTable}
    WHERE received_at >= fromUnixTimestamp64Nano({{from:Int64}}, 'UTC') AND received_at <= fromUnixTimestamp64Nano({{to:Int64}}, 'UTC') AND has({{ids:Array(String)}}, receipt_id)
    UNION ALL
    SELECT receipt_id, project_id FROM {ClickHouseSchema.LogsTable}
    WHERE received_at >= fromUnixTimestamp64Nano({{from:Int64}}, 'UTC') AND received_at <= fromUnixTimestamp64Nano({{to:Int64}}, 'UTC') AND has({{ids:Array(String)}}, receipt_id)
)";
            cmd.AddParameter("from", "Int64", Nanos(chunk.Min(r => r.ReceivedAt) - Slack));
            cmd.AddParameter("to", "Int64", Nanos(chunk.Max(r => r.ReceivedAt) + Slack));
            cmd.AddParameter("ids", "Array(String)", chunk.Select(r => r.ReceiptId).Distinct(StringComparer.Ordinal).ToArray());
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                found.Add((reader.GetString(0), (Guid)reader.GetValue(1)));
        }
        return found;
    }

    private static long Nanos(DateTimeOffset at) => (at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * 100;
}
