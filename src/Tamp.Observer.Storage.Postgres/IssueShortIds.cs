using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Assignment of the per-project Issue short number (TOBS-65, <see cref="Issue.ShortId"/>), server-controlled like
/// the version sequence (ADR 0008). Two plain tables beside the Marten documents:
/// <list type="bullet">
/// <item><b>The counter</b>, one row per Project holding the last number handed out. Assigning a number locks that
/// row for the rest of the assigning transaction, so evaluator replicas creating Issues in the same Project at the
/// same time take numbers one after another, and the number and the Issue commit or roll back together: a batch that
/// fails releases its number to the next writer, and the sequence has no gaps.</item>
/// <item><b>The ledger</b>, one row per Issue id with its Project and number, unique both ways. It is the
/// authority. Assignment is idempotent per Issue id: an Issue already in the ledger gets its recorded number back,
/// never a new one. The Issue document carries a copy for reads, and every write that finds that copy empty
/// (an Issue read before the backfill numbered it, or rewritten by something that dropped the field) restores it
/// from the ledger, so the evaluator's whole-document rewrite cannot lose or change a number.</item>
/// </list>
/// Why a locked counter row rather than MAX + 1 with a unique constraint and retry: MAX + 1 collides exactly when
/// two writers create Issues at once, which is the case to handle, and every collision fails a whole batch and
/// re-projects it. The counter row makes those writers queue instead, for only as long as one batch commit; new
/// Issues are rare next to repeat occurrences, which never touch it.
/// </summary>
public static class IssueShortIds
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    /// <summary>The per-project counter table, unqualified.</summary>
    public const string CounterTable = "observer_issue_counter";

    /// <summary>The Issue id to short number ledger, unqualified.</summary>
    public const string LedgerTable = "observer_issue_short_id";

    /// <summary>The function that returns an Issue's number, assigning the next one when it has none.</summary>
    public const string AssignFunction = "observer_issue_short_id_assign";

    // Issues numbered per backfill transaction.
    private const int BackfillBatchSize = 500;

    // A backfill batch fails only when an Issue in it was written by someone else in between; going round again
    // re-reads it (and the evaluator's write will usually have numbered it already).
    private const int BackfillAttempts = 12;

    // Serializes the DDL between processes that ensure it at the same time (the evaluator at boot, any sink on
    // first use): two concurrent CREATE ... IF NOT EXISTS can still collide on the catalog.
    private const long DdlLockKey = 0x746F_6273_5F69_7369; // "tobs_isi"

    private static readonly string CreateCounter = $@"
CREATE TABLE IF NOT EXISTS {Schema}.{CounterTable} (
    project_id  uuid   PRIMARY KEY,
    last_number bigint NOT NULL
);";

    private static readonly string CreateLedger = $@"
CREATE TABLE IF NOT EXISTS {Schema}.{LedgerTable} (
    issue_id   uuid   PRIMARY KEY,
    project_id uuid   NOT NULL,
    short_id   bigint NOT NULL,
    UNIQUE (project_id, short_id)
);";

    // Replaced only when the stored body differs (TOBS-157), so a restart does not rewrite the catalog row.
    private static readonly string CreateAssign = $@"
CREATE OR REPLACE FUNCTION {Schema}.{AssignFunction}(p_project uuid, p_issue uuid) RETURNS bigint AS $$
DECLARE
    n bigint;
BEGIN
    -- Take the Project's counter row first: every assignment in the Project queues here until the holder commits.
    INSERT INTO {Schema}.{CounterTable} (project_id, last_number) VALUES (p_project, 0)
        ON CONFLICT (project_id) DO NOTHING;
    PERFORM 1 FROM {Schema}.{CounterTable} WHERE project_id = p_project FOR UPDATE;

    -- Read committed gives each statement a fresh snapshot, so this sees a number committed by whoever held the lock
    -- before us: an Issue that already has one keeps it.
    SELECT short_id INTO n FROM {Schema}.{LedgerTable} WHERE issue_id = p_issue;
    IF FOUND THEN
        RETURN n;
    END IF;

    UPDATE {Schema}.{CounterTable} SET last_number = last_number + 1
        WHERE project_id = p_project
        RETURNING last_number INTO n;
    INSERT INTO {Schema}.{LedgerTable} (issue_id, project_id, short_id) VALUES (p_issue, p_project, n);
    RETURN n;
END;
$$ LANGUAGE plpgsql VOLATILE;";

    /// <summary>Create the counter, the ledger and the assign function where they do not exist or differ
    /// (idempotent, safe to race). On an up-to-date database it only reads the catalog (TOBS-157).</summary>
    public static async Task EnsureAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await EnsureAsync(conn, ct);
    }

    /// <summary>Create the schema objects on an open connection (see <see cref="EnsureAsync(string, CancellationToken)"/>).</summary>
    public static Task EnsureAsync(NpgsqlConnection conn, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conn);
        return SchemaCatalog.EnsureAsync(conn, DdlLockKey, plan => plan
            .EnsureSchema()
            .Table(CounterTable, CreateCounter)
            .Table(LedgerTable, CreateLedger)
            .Function(AssignFunction, CreateAssign), ct);
    }

    /// <summary>
    /// Give every Issue in <paramref name="issues"/> that has no <see cref="Issue.ShortId"/> its number: the one the
    /// ledger already holds for it, else the Project's next. Runs inside <paramref name="session"/>'s transaction,
    /// which it starts, so the numbers commit with the session's save or not at all. Projects are taken in id order,
    /// so two writers needing several Projects' counters cannot deadlock; within a Project, Issues are numbered by
    /// first seen, then id.
    /// </summary>
    public static async Task AssignAsync(IDocumentSession session, IEnumerable<Issue> issues, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(issues);

        // Guids compare as their canonical text, which is how Postgres orders a uuid, so the order here matches the
        // backfill's query.
        var pending = issues
            .Where(i => i.ShortId is null)
            .OrderBy(i => i.ProjectId.ToString(), StringComparer.Ordinal)
            .ThenBy(i => i.FirstSeenAtUtc)
            .ThenBy(i => i.Id.ToString(), StringComparer.Ordinal)
            .ToList();
        if (pending.Count == 0)
            return;

        await session.BeginTransactionAsync(ct);
        foreach (var issue in pending)
        {
            var assigned = await session.AdvancedSql.QueryAsync<long>(
                $"select {Schema}.{AssignFunction}(?, ?)", ct, issue.ProjectId, issue.Id);
            issue.ShortId = assigned.Single();
        }
    }

    /// <summary>
    /// Number every stored Issue that has no short number yet (written before TOBS-65), Project by Project in first
    /// seen, then id order, so a re-run, or a run on another replica, gives the same answer. Each batch is written
    /// only on top of the version it was read at, like the evaluator's own writes (TOBS-73), so a status change or
    /// an admit pass landing in between is never overwritten: the batch goes round again on the newer Issues.
    /// Returns how many Issues were numbered.
    /// </summary>
    public static async Task<int> BackfillAsync(IDocumentStore store, string connectionString, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        await EnsureAsync(connectionString, ct);
        await store.Storage.Database.EnsureStorageExistsAsync(typeof(Issue), ct);

        var numbered = 0;
        while (true)
        {
            var n = await WriteConflictRetry.RunAsync(token => BackfillBatchAsync(store, token),
                MartenWriteConflicts.IsWriteConflict, BackfillAttempts, ct);
            if (n == 0)
                return numbered;
            numbered += n;
        }
    }

    private static async Task<int> BackfillBatchAsync(IDocumentStore store, CancellationToken ct)
    {
        await using var session = store.LightweightSession();
        var unnumbered = await session.Query<Issue>()
            .Where(i => i.ShortId == null)
            .OrderBy(i => i.ProjectId)
            .ThenBy(i => i.FirstSeenAtUtc)
            .ThenBy(i => i.Id)
            .Take(BackfillBatchSize)
            .ToListAsync(ct);
        if (unnumbered.Count == 0)
            return 0;

        var versions = unnumbered.ToDictionary(i => i.Id, i => session.VersionFor(i));
        await AssignAsync(session, unnumbered, ct);
        foreach (var issue in unnumbered)
        {
            if (versions[issue.Id] is Guid version)
                session.UpdateExpectedVersion(issue, version);
            else
                session.Update(issue);
        }
        await session.SaveChangesAsync(ct);
        return unnumbered.Count;
    }
}
