using Marten;
using Npgsql;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// The admission ledger table (TOBS-134): one row per raw-bucket receipt whose admission committed, written by
/// <see cref="MartenEventSink"/> in the same transaction as the admission (entities, Issues, the rollup, alerts and
/// quarantined resources), so the row exists exactly when the projection does. The evaluator looks a batch of receipts
/// up before projecting them, and the primary key refuses a second admission of the same receipt even if a lookup
/// missed it. <c>telemetry_pending</c> marks a receipt whose telemetry went to a separate tier after the commit and has
/// not been confirmed there.
/// <para>
/// Keyed by the receipt alone: one raw item is one receipt (the collector's landing exporter gives every item its own
/// random 128-bit id), and an item's resources commit together in one transaction (TOBS-133), so there is nothing finer
/// to record. Pruned by the retention pass by admission time (<see cref="PruneAsync"/>).
/// </para>
/// </summary>
public static class AdmissionLedgerSchema
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The table name, unqualified (it lives in the <c>observer</c> schema).</summary>
    public const string Table = "observer_admitted_receipt";

    /// <summary>The primary key's name: a unique violation on it is a second admission of the same receipt.</summary>
    public const string PrimaryKey = Table + "_pkey";

    internal const string Qualified = $"{Schema}.{Table}";

    private const long DdlLockKey = 0x746F62735F617231; // "tobs_ar1"

    private static readonly string CreateTable = $@"
CREATE TABLE IF NOT EXISTS {Qualified} (
    receipt_id        text        NOT NULL,
    admitted_at       timestamptz NOT NULL,
    telemetry_pending boolean     NOT NULL DEFAULT false,
    CONSTRAINT {PrimaryKey} PRIMARY KEY (receipt_id)
);";

    private const string AtIndex = $"{Table}_at";

    private static readonly string CreateAtIndex = $"CREATE INDEX IF NOT EXISTS {AtIndex} ON {Qualified} (admitted_at);";

    // The receipts still owing their telemetry tier write (TOBS-206), counted by every retention pass. Partial, so it
    // holds only the few receipts whose write is in flight or failing, never the whole window.
    private const string OwedIndex = $"{Table}_owed";

    private static readonly string CreateOwedIndex =
        $"CREATE INDEX IF NOT EXISTS {OwedIndex} ON {Qualified} (admitted_at) WHERE telemetry_pending;";

    /// <summary>Record one receipt as admitted. Marten positional parameters: receipt id, telemetry pending. A plain
    /// insert, not ON CONFLICT DO NOTHING: a receipt already there fails the whole transaction, so nothing of a second
    /// admission commits.</summary>
    internal const string InsertSql =
        $"INSERT INTO {Qualified} (receipt_id, admitted_at, telemetry_pending) VALUES (?, now(), ?)";

    /// <summary>Create the table and its index where they do not exist (idempotent, safe to race). On an up-to-date
    /// database it only reads the catalog, so it takes no lock on the table (TOBS-157).</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await EnsureAsync(conn, ct);
    }

    /// <summary>Create the table on an open connection (the writers' lazy ensure).</summary>
    public static Task EnsureAsync(NpgsqlConnection conn, CancellationToken ct = default) =>
        SchemaCatalog.EnsureAsync(conn, DdlLockKey, plan =>
            plan.EnsureSchema().Table(Table, CreateTable).Index(AtIndex, CreateAtIndex).Index(OwedIndex, CreateOwedIndex), ct);

    /// <summary>Queue the ledger row of <paramref name="receiptId"/> into <paramref name="session"/>, so it commits with
    /// the rest of the admission or not at all. The caller ensures the table first.</summary>
    public static void Enqueue(IDocumentSession session, string receiptId, bool telemetryPending)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.QueueSqlCommand(InsertSql, receiptId, telemetryPending);
    }

    /// <summary>True when <paramref name="ex"/> (or an exception inside it) is the ledger refusing a receipt it already
    /// holds.</summary>
    public static bool IsDuplicate(Exception? ex) => ex switch
    {
        null => false,
        PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: PrimaryKey } => true,
        AggregateException agg => agg.InnerExceptions.Any(IsDuplicate),
        _ => IsDuplicate(ex.InnerException),
    };

    /// <summary>How many admitted receipts still owe their telemetry tier write (TOBS-206): on the ClickHouse tier, the
    /// items whose write is in flight or being retried; without the tier, telemetry that will never reach it. 0 when
    /// the table does not exist yet.</summary>
    public static async Task<long> CountTelemetryOwedAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn))
        {
            exists.Parameters.AddWithValue("t", Qualified);
            if (await exists.ExecuteScalarAsync(ct) is not true)
                return 0;
        }
        await using var count = new NpgsqlCommand($"SELECT count(*) FROM {Qualified} WHERE telemetry_pending", conn);
        return Convert.ToInt64(await count.ExecuteScalarAsync(ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Remove receipts admitted before <paramref name="cutoff"/>. Returns the rows removed; 0 when the table
    /// does not exist yet. A receipt delivered again after its row is gone is admitted again, so the window must
    /// outlast every way the raw bucket can deliver an acknowledged item again.</summary>
    public static async Task<long> PruneAsync(string connectionString, DateTimeOffset cutoff, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using (var exists = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn))
        {
            exists.Parameters.AddWithValue("t", Qualified);
            if (await exists.ExecuteScalarAsync(ct) is not true)
                return 0;
        }
        await using var delete = new NpgsqlCommand($"DELETE FROM {Qualified} WHERE admitted_at < @cutoff", conn);
        delete.Parameters.AddWithValue("cutoff", cutoff.ToUniversalTime());
        return await delete.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>
/// The Postgres admission ledger (TOBS-134, <see cref="AdmissionLedgerSchema"/>): the evaluator's lookup before it
/// projects, and the telemetry tier's confirmation after its write lands. Creates its table the first time it is used
/// when the startup schema apply has not (a test host); on an up-to-date database that is one catalog read.
/// </summary>
public sealed class PostgresAdmissionLedger(IDocumentStore store) : IAdmissionLedger
{
    private readonly IDocumentStore _store = store;
    private volatile bool _ready;

    public async Task<IReadOnlyDictionary<string, AdmissionState>> FindAsync(
        IReadOnlyCollection<string> receiptIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receiptIds);
        var found = new Dictionary<string, AdmissionState>(StringComparer.Ordinal);
        if (receiptIds.Count == 0)
            return found;

        await using var conn = await OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $"SELECT receipt_id, telemetry_pending FROM {AdmissionLedgerSchema.Qualified} WHERE receipt_id = ANY(@ids)", conn);
        cmd.Parameters.AddWithValue("ids", receiptIds.ToArray());
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            found[r.GetString(0)] = r.GetBoolean(1) ? AdmissionState.TelemetryPending : AdmissionState.Admitted;
        return found;
    }

    public Task TelemetryWrittenAsync(string receiptId, CancellationToken ct = default) => ClearOwedAsync(receiptId, ct);

    // The same update: either way the receipt no longer owes the tier anything (TOBS-206).
    public Task TelemetryAbandonedAsync(string receiptId, CancellationToken ct = default) => ClearOwedAsync(receiptId, ct);

    private async Task ClearOwedAsync(string receiptId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(receiptId);
        await using var conn = await OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            $"UPDATE {AdmissionLedgerSchema.Qualified} SET telemetry_pending = false WHERE receipt_id = @id AND telemetry_pending", conn);
        cmd.Parameters.AddWithValue("id", receiptId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = _store.Storage.Database.CreateConnection();
        try
        {
            await conn.OpenAsync(ct);
            if (!_ready)
            {
                await AdmissionLedgerSchema.EnsureAsync(conn, ct);
                _ready = true;
            }
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }
}
