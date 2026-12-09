using Npgsql;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Time-based pruning of the high-volume telemetry documents (TOBS-24): spans, logs and metric points received
/// before a retention cutoff are deleted from the Postgres (Marten) tier. Entities, issues and auth are the system of
/// record and are never pruned here; only telemetry. DuckDB reads these same tables, so it inherits whatever
/// Postgres keeps.
/// <para>
/// The prune keys on when the collector received each row (<c>ReceivedAt</c>, stamped from the raw envelope), never on
/// the agent's own <c>StartUnixNano</c>/<c>TimeUnixNano</c> (TOBS-137). Agent clocks are untrusted (ADR 0008): an agent
/// running a year slow would otherwise have its telemetry deleted at the first pass after it arrived. The ClickHouse
/// tier's TTL is on <c>received_at</c> for the same reason. The delete uses <see cref="ReceivedAtExpr"/>, the
/// expression of the computed index Marten keeps over <c>ReceivedAt</c>, so it is an index range scan.
/// </para>
/// </summary>
public static class TelemetryRetention
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The telemetry tables. The metric table may not exist until the first metric is written.</summary>
    public static readonly IReadOnlyList<string> Tables = ["mt_doc_ingestedspan", "mt_doc_ingestedlog", "mt_doc_ingestedmetric"];

    /// <summary>A telemetry row's received time as a <c>timestamptz</c>, written exactly as Marten writes the computed
    /// index over a <see cref="DateTimeOffset"/> member (<see cref="ObserverStoreConfiguration"/>), so predicates and
    /// <c>min()</c> over it are served by that index.</summary>
    public static string ReceivedAtExpr => $"{Schema}.mt_immutable_timestamptz(data ->> 'ReceivedAt')";

    /// <summary>Delete telemetry rows received before <paramref name="cutoff"/>. Returns the total rows removed. A
    /// missing table (e.g. metrics before the first write) is skipped.</summary>
    public static async Task<int> PruneAsync(string connectionString, DateTimeOffset cutoff, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        var removed = 0;
        foreach (var table in Tables)
        {
            try
            {
                await using var cmd = new NpgsqlCommand(PruneSql(table), conn);
                cmd.Parameters.AddWithValue("cutoff", cutoff.ToUniversalTime());
                removed += await cmd.ExecuteNonQueryAsync(ct);
            }
            catch (PostgresException ex) when (ex.SqlState == "42P01")
            {
                // Table not created yet; nothing to prune.
            }
        }
        return removed;
    }

    /// <summary>The delete for one telemetry table, with a <c>@cutoff</c> timestamptz parameter.</summary>
    public static string PruneSql(string table) => $"DELETE FROM {Schema}.{table} WHERE {ReceivedAtExpr} < @cutoff";
}
