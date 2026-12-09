using System.Text.Json.Nodes;
using Marten;
using Npgsql;
using NpgsqlTypes;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Allocation of the per-Service version sequence (ADR 0008, TOBS-136), server-controlled like the Issue short number
/// (<see cref="IssueShortIds"/>). One plain table beside the Marten documents holds, per Service, the last sequence
/// handed out. A number is taken with one statement that creates the Service's row (seeded from the highest sequence
/// already stored) or increments it, and returns the new value: Postgres serializes concurrent callers on the row, so
/// two writers first-seeing different versions of one Service always get different numbers, in the order they asked.
/// <para>
/// The statement commits on its own, before the batch that stores the version, so a batch that fails leaves a gap.
/// That is accepted: the sequence orders versions, it does not count them, and gap-free numbering would hold the row
/// locked for a whole batch commit (as the short-id counter does) for no gain in ordering. The unique index on
/// (ServiceId, Sequence) in <see cref="ObserverStoreConfiguration"/> is the backstop that makes a duplicate fail
/// loudly instead of silently breaking the order.
/// </para>
/// <para>
/// Before that index existed, two evaluators each reading the highest stored sequence and writing it plus one could
/// store two versions of a Service under one sequence. <see cref="ObserverSchema.ApplyAsync"/> repairs such a database
/// before Marten creates the index, in whichever process applies the schema first; see
/// <see cref="RenumberDuplicatesAsync"/>.
/// </para>
/// </summary>
public static class VersionSequences
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The per-Service counter table, unqualified.</summary>
    public const string CounterTable = "observer_version_counter";

    /// <summary>The Marten table of <see cref="ServiceVersion"/> documents, unqualified.</summary>
    public const string VersionTable = "mt_doc_serviceversion";

    /// <summary>The Marten table of <see cref="Issue"/> documents, unqualified.</summary>
    public const string IssueTable = "mt_doc_issue";

    // Serializes the DDL and the repair between processes that run them at the same time.
    private const long DdlLockKey = 0x746F_6273_5F76_7371; // "tobs_vsq"

    private static readonly string CreateCounter = $@"
CREATE TABLE IF NOT EXISTS {Schema}.{CounterTable} (
    service_id    uuid   PRIMARY KEY,
    last_sequence bigint NOT NULL
);";

    // Insert-or-increment in one statement. A Service with no row yet is seeded from its highest stored sequence, so a
    // database that predates the counter continues where it left off. Two callers racing to create the row: the loser
    // waits for the winner's commit and then takes the increment branch. The seed's expressions match the unique index
    // on (ServiceId, Sequence), so the MAX is an index lookup.
    private static readonly string NextSql = $@"
INSERT INTO {Schema}.{CounterTable} AS c (service_id, last_sequence)
SELECT @s, COALESCE(MAX(CAST(v.data ->> 'Sequence' AS bigint)), 0) + 1
  FROM {Schema}.{VersionTable} v
 WHERE CAST(v.data ->> 'ServiceId' AS uuid) = @s
ON CONFLICT (service_id) DO UPDATE SET last_sequence = c.last_sequence + 1
RETURNING c.last_sequence";

    /// <summary>Create the counter table if it does not exist (idempotent, safe to race). On an up-to-date database
    /// it only reads the catalog (TOBS-157).</summary>
    public static Task EnsureAsync(NpgsqlConnection conn, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conn);
        return SchemaCatalog.EnsureAsync(conn, DdlLockKey, plan => plan.EnsureSchema().Table(CounterTable, CreateCounter), ct);
    }

    /// <summary>
    /// Take the next sequence for <paramref name="serviceId"/> on <paramref name="conn"/>, which must not be in a
    /// transaction: the number commits at once, whatever happens to the batch that uses it. The counter table and the
    /// version table must exist (<see cref="VersionSequenceAllocator"/> ensures both).
    /// </summary>
    public static async Task<long> NextAsync(NpgsqlConnection conn, Guid serviceId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conn);
        await using var cmd = new NpgsqlCommand(NextSql, conn);
        cmd.Parameters.AddWithValue("s", serviceId);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Create the counter table if it does not exist (see <see cref="EnsureAsync(NpgsqlConnection, CancellationToken)"/>).</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await EnsureAsync(conn, ct);
    }

    /// <summary>
    /// Give every version of a Service its own sequence where two or more share one, in one transaction, and carry the
    /// change through to everything that stores a sequence. Only Services with a duplicate are touched, and within
    /// them only sequences from the first duplicate up:
    /// <list type="bullet">
    /// <item>Versions keep their existing order. Versions that share a sequence are ordered by when they were first
    /// seen, then by id, and take consecutive numbers starting at the shared one; every later sequence of the Service
    /// moves up by the number of extra versions below it. So the order stays total, gaps are kept, and nothing that
    /// was already ordered is reordered.</item>
    /// <item>Issues name versions by sequence, and a shared sequence cannot say which of its versions it meant. The
    /// repair takes the reading that changes no verdict: first seen becomes the earliest of the versions that shared
    /// it, last seen and resolved-in the latest (so, as before, a recurrence in any of them does not regress an
    /// Issue resolved in one of them), and the affected list names all of them. A written Issue gets a new
    /// concurrency version, so a status change that read it before the repair is refused and retried, not
    /// lost.</item>
    /// <item>Recorded alerts (<see cref="AlertHistory"/>) take the earliest. Alerts still in the outbox keep the
    /// number in their text; they are delivered within minutes.</item>
    /// <item>The Service's counter row is dropped, so its next allocation reseeds above the new highest.</item>
    /// </list>
    /// A database with no duplicates (every one written by a single evaluator) is read and left as it is.
    /// </summary>
    public static async Task<SequenceRepair> RenumberDuplicatesAsync(IDocumentStore store, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        await using var conn = store.Storage.Database.CreateConnection();
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await LockAsync(conn, tx, ct);

        if (!await TableExistsAsync(conn, tx, VersionTable, ct))
            return SequenceRepair.None;

        // Look before locking (TOBS-157): this runs at every start, and the EXCLUSIVE lock below would stop every
        // version write for the length of the read. A database with no duplicate is read and left without it. Once
        // the unique (ServiceId, Sequence) index exists no new duplicate can be written, and before it exists one
        // written just after this read makes Marten's index build fail, so the next start repairs it.
        await using (var any = new NpgsqlCommand($@"
SELECT EXISTS (
    SELECT 1 FROM {Schema}.{VersionTable} d
     GROUP BY CAST(d.data ->> 'ServiceId' AS uuid), CAST(d.data ->> 'Sequence' AS bigint)
    HAVING COUNT(*) > 1)", conn, tx))
        {
            if (await any.ExecuteScalarAsync(ct) is not true)
                return SequenceRepair.None;
        }

        // No version is written while the repair runs (reads go on), so the duplicates found are the ones fixed.
        await using (var lockTable = new NpgsqlCommand($"LOCK TABLE {Schema}.{VersionTable} IN EXCLUSIVE MODE", conn, tx))
            await lockTable.ExecuteNonQueryAsync(ct);

        var versions = new List<(Guid Id, Guid ServiceId, long Sequence)>();
        await using (var read = new NpgsqlCommand($@"
SELECT v.id, CAST(v.data ->> 'ServiceId' AS uuid), CAST(v.data ->> 'Sequence' AS bigint)
  FROM {Schema}.{VersionTable} v
 WHERE CAST(v.data ->> 'ServiceId' AS uuid) IN (
       SELECT CAST(d.data ->> 'ServiceId' AS uuid)
         FROM {Schema}.{VersionTable} d
        GROUP BY CAST(d.data ->> 'ServiceId' AS uuid), CAST(d.data ->> 'Sequence' AS bigint)
       HAVING COUNT(*) > 1)
 ORDER BY 2, 3, CAST(v.data ->> 'FirstSeenAtUtc' AS timestamptz), v.id", conn, tx))
        await using (var r = await read.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
                versions.Add((r.GetGuid(0), r.GetGuid(1), r.GetInt64(2)));
        }
        if (versions.Count == 0)
            return SequenceRepair.None;

        var plans = versions
            .GroupBy(v => v.ServiceId)
            .ToDictionary(g => g.Key, g => SequenceRenumbering.Plan(g.Select(v => (v.Id, v.Sequence)).ToList()));

        var moved = plans.Values.SelectMany(p => p.Changed).ToList();
        await using (var update = new NpgsqlCommand($@"
UPDATE {Schema}.{VersionTable} t
   SET data = jsonb_set(t.data, '{{Sequence}}', to_jsonb(m.seq))
  FROM unnest(@ids, @seqs) AS m(id, seq)
 WHERE t.id = m.id", conn, tx))
        {
            update.Parameters.AddWithValue("ids", moved.Select(m => m.Id).ToArray());
            update.Parameters.AddWithValue("seqs", moved.Select(m => m.Sequence).ToArray());
            await update.ExecuteNonQueryAsync(ct);
        }

        var issues = await RemapIssuesAsync(conn, tx, plans, ct);
        var alerts = await RemapAlertHistoryAsync(conn, tx, plans, ct);

        if (await TableExistsAsync(conn, tx, CounterTable, ct))
        {
            await using var reset = new NpgsqlCommand(
                $"DELETE FROM {Schema}.{CounterTable} WHERE service_id = ANY(@s)", conn, tx);
            reset.Parameters.AddWithValue("s", plans.Keys.ToArray());
            await reset.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new SequenceRepair(plans.Count, moved.Count, issues, alerts);
    }

    private static async Task<int> RemapIssuesAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyDictionary<Guid, SequenceRenumbering> plans, CancellationToken ct)
    {
        if (!await TableExistsAsync(conn, tx, IssueTable, ct))
            return 0;

        var rows = new List<(Guid Id, string Data)>();
        await using (var read = new NpgsqlCommand($@"
SELECT id, data::text FROM {Schema}.{IssueTable}
 WHERE CAST(data ->> 'ServiceId' AS uuid) = ANY(@s)
 FOR UPDATE", conn, tx))
        {
            read.Parameters.AddWithValue("s", plans.Keys.ToArray());
            await using var r = await read.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                rows.Add((r.GetGuid(0), r.GetString(1)));
        }

        var written = 0;
        foreach (var (id, data) in rows)
        {
            var doc = JsonNode.Parse(data)!.AsObject();
            var plan = plans[Guid.Parse((string)doc[nameof(Issue.ServiceId)]!)];
            if (!RemapIssue(doc, plan))
                continue;

            // A new concurrency version: a status change that loaded the Issue before the repair is refused and retried
            // on the repaired document (TOBS-73), instead of writing the old sequences back.
            await using var update = new NpgsqlCommand(
                $"UPDATE {Schema}.{IssueTable} SET data = @d, mt_version = @v WHERE id = @id", conn, tx);
            update.Parameters.Add(new NpgsqlParameter("d", NpgsqlDbType.Jsonb) { Value = doc.ToJsonString() });
            update.Parameters.AddWithValue("v", Guid.NewGuid());
            update.Parameters.AddWithValue("id", id);
            await update.ExecuteNonQueryAsync(ct);
            written++;
        }
        return written;
    }

    /// <summary>Apply <paramref name="plan"/> to an Issue document's version fields; false when nothing changed.</summary>
    internal static bool RemapIssue(JsonObject doc, SequenceRenumbering plan)
    {
        var changed = false;

        void Set(string field, Func<(long Lo, long Hi), long> pick)
        {
            if (doc[field] is not JsonValue v || !v.TryGetValue<long>(out var old))
                return;
            var now = pick(plan.Map(old));
            if (now == old)
                return;
            doc[field] = now;
            changed = true;
        }

        Set(nameof(Issue.FirstSeenVersionSequence), r => r.Lo);
        Set(nameof(Issue.LastSeenVersionSequence), r => r.Hi);
        Set(nameof(Issue.ResolvedInVersionSequence), r => r.Hi);

        if (doc[nameof(Issue.AffectedVersionSequences)] is JsonArray affected)
        {
            var before = affected.Select(n => n!.GetValue<long>()).ToList();
            var after = new List<long>();
            foreach (var old in before)
            {
                var (lo, hi) = plan.Map(old);
                for (var s = lo; s <= hi; s++)
                    if (!after.Contains(s))
                        after.Add(s);
            }
            if (!after.SequenceEqual(before))
            {
                doc[nameof(Issue.AffectedVersionSequences)] = new JsonArray(after.Select(s => (JsonNode)s).ToArray());
                changed = true;
            }
        }
        return changed;
    }

    private static async Task<int> RemapAlertHistoryAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyDictionary<Guid, SequenceRenumbering> plans, CancellationToken ct)
    {
        if (!await TableExistsAsync(conn, tx, AlertHistorySchema.Table, ct))
            return 0;

        var written = 0;
        foreach (var (serviceId, plan) in plans)
        {
            var olds = new List<long>();
            await using (var read = new NpgsqlCommand($@"
SELECT DISTINCT version_sequence FROM {Schema}.{AlertHistorySchema.Table}
 WHERE service_id = @s AND version_sequence IS NOT NULL", conn, tx))
            {
                read.Parameters.AddWithValue("s", serviceId);
                await using var r = await read.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    olds.Add(r.GetInt64(0));
            }

            var map = olds.Select(o => (Old: o, New: plan.Map(o).Lo)).Where(m => m.Old != m.New).ToList();
            if (map.Count == 0)
                continue;

            // One statement per Service, so a row is mapped from its old value once, never again from a value another
            // row was just moved to.
            await using var apply = new NpgsqlCommand($@"
UPDATE {Schema}.{AlertHistorySchema.Table} t
   SET version_sequence = m.new
  FROM unnest(@old, @new) AS m(old, new)
 WHERE t.service_id = @s AND t.version_sequence = m.old", conn, tx);
            apply.Parameters.AddWithValue("s", serviceId);
            apply.Parameters.AddWithValue("old", map.Select(m => m.Old).ToArray());
            apply.Parameters.AddWithValue("new", map.Select(m => m.New).ToArray());
            written += await apply.ExecuteNonQueryAsync(ct);
        }
        return written;
    }

    private static async Task LockAsync(NpgsqlConnection conn, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@k)", conn, tx);
        cmd.Parameters.AddWithValue("k", DdlLockKey);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<bool> TableExistsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT to_regclass(@t) IS NOT NULL", conn, tx);
        cmd.Parameters.AddWithValue("t", $"{Schema}.{table}");
        return await cmd.ExecuteScalarAsync(ct) is true;
    }
}

/// <summary>What <see cref="VersionSequences.RenumberDuplicatesAsync"/> changed: Services that had a duplicate,
/// versions given a new sequence, Issues and recorded alerts rewritten to match.</summary>
public sealed record SequenceRepair(int Services, int Versions, int Issues, int Alerts)
{
    public static readonly SequenceRepair None = new(0, 0, 0, 0);
}

/// <summary>
/// The renumbering of one Service's versions (see <see cref="VersionSequences.RenumberDuplicatesAsync"/>): versions
/// that share a sequence take consecutive numbers from it, and every later sequence moves up by the extra versions
/// below it. <see cref="Map"/> gives, for any old sequence, the range of new ones it now covers: a single number,
/// unless the old one was shared.
/// </summary>
public sealed class SequenceRenumbering
{
    private readonly long[] _values;      // distinct old sequences, ascending
    private readonly long[] _sizes;       // versions that held each
    private readonly long[] _extraBefore; // extra versions (size - 1) held by all smaller sequences

    private SequenceRenumbering(long[] values, long[] sizes, IReadOnlyList<(Guid Id, long Sequence)> changed)
    {
        _values = values;
        _sizes = sizes;
        _extraBefore = new long[values.Length];
        for (var i = 1; i < values.Length; i++)
            _extraBefore[i] = _extraBefore[i - 1] + sizes[i - 1] - 1;
        Changed = changed;
    }

    /// <summary>The versions whose sequence changes, with their new one.</summary>
    public IReadOnlyList<(Guid Id, long Sequence)> Changed { get; }

    /// <summary>
    /// Plan the renumbering of one Service's versions, given in the order they are to keep: by sequence, then first
    /// seen, then id.
    /// </summary>
    public static SequenceRenumbering Plan(IReadOnlyList<(Guid Id, long Sequence)> ordered)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        var values = new List<long>();
        var sizes = new List<long>();
        foreach (var (_, seq) in ordered)
        {
            if (values.Count > 0 && values[^1] == seq)
                sizes[^1]++;
            else if (values.Count > 0 && seq < values[^1])
                throw new ArgumentException("Versions must be ordered by sequence.", nameof(ordered));
            else
            {
                values.Add(seq);
                sizes.Add(1);
            }
        }

        var plan = new SequenceRenumbering([.. values], [.. sizes], []);
        var changed = new List<(Guid, long)>();
        var rank = 0L;
        for (var i = 0; i < ordered.Count; i++)
        {
            rank = i > 0 && ordered[i].Sequence == ordered[i - 1].Sequence ? rank + 1 : 0;
            var now = plan.Map(ordered[i].Sequence).Lo + rank;
            if (now != ordered[i].Sequence)
                changed.Add((ordered[i].Id, now));
        }
        return new SequenceRenumbering(plan._values, plan._sizes, changed);
    }

    /// <summary>The new sequences an old one now covers: (Lo, Hi), equal unless it was shared. An old sequence no
    /// version held (a resolved-in typed by hand, say) maps to the single number in the same place among the
    /// others.</summary>
    public (long Lo, long Hi) Map(long old)
    {
        var i = Array.BinarySearch(_values, old);
        if (i >= 0)
        {
            var lo = old + _extraBefore[i];
            return (lo, lo + _sizes[i] - 1);
        }
        var next = ~i; // index of the first larger sequence
        var extra = next == 0 ? 0 : _extraBefore[next - 1] + _sizes[next - 1] - 1;
        return (old + extra, old + extra);
    }
}

/// <summary>
/// Takes version sequences for the evaluator's entity resolution (<see cref="VersionSequences"/>). Each number is taken
/// on a connection of its own, outside any batch transaction, so it commits at once and holds the Service's counter row
/// only for that one statement. The first call ensures the counter table and the <see cref="ServiceVersion"/> storage
/// the seed reads.
/// </summary>
public sealed class VersionSequenceAllocator(IDocumentStore store)
{
    private volatile bool _ready;

    /// <summary>The next sequence for <paramref name="serviceId"/>: greater than every one handed out before it.</summary>
    public async Task<long> NextAsync(Guid serviceId, CancellationToken ct = default)
    {
        if (!_ready)
            await store.Storage.Database.EnsureStorageExistsAsync(typeof(ServiceVersion), ct);
        await using var conn = store.Storage.Database.CreateConnection();
        await conn.OpenAsync(ct);
        if (!_ready)
        {
            await VersionSequences.EnsureAsync(conn, ct);
            _ready = true;
        }
        return await VersionSequences.NextAsync(conn, serviceId, ct);
    }
}
