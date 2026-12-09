using Marten;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Every Postgres schema object the observer processes use, applied once when a process starts (TOBS-152): the Marten
/// document tables and functions, the rollup (<see cref="RollupSchema"/>), the health-event log
/// (<see cref="HealthEventSchema"/>), the alert history (<see cref="AlertHistorySchema"/>), the alert outbox
/// (<see cref="AlertOutboxSchema"/>), the Issue short numbers (<see cref="IssueShortIds"/>), the version sequence
/// counter (<see cref="VersionSequences"/>, TOBS-136), the telemetry indexes built outside Marten
/// (<see cref="TelemetryIndexes"/>, TOBS-167, TOBS-188, TOBS-201), the kept bytes of quarantined items
/// (<see cref="QuarantinePayloadSchema"/>, TOBS-133) and the admission ledger (<see cref="AdmissionLedgerSchema"/>,
/// TOBS-134).
/// <para>Creating these lazily on first use let a first request, the health watcher and the other process all run
/// the same DDL at once on a fresh database: the loser of two concurrent CREATEs fails on a catalog unique index
/// (pg_type, pg_class, pg_namespace), and a first request waited behind the DDL. Applying everything before a process
/// serves requests or starts its workers, one process at a time under <see cref="ApplyLockKey"/>, leaves nothing for
/// them to create. Every step is idempotent, so a process starting on an existing schema creates nothing; and each
/// step reads the catalog and sends only the DDL for what is missing (<see cref="SchemaCatalog"/>, TOBS-157), so on
/// an up-to-date database it takes no lock on any table (not even the ACCESS EXCLUSIVE an ALTER TABLE ... IF NOT
/// EXISTS takes) and rewrites no function.</para>
/// </summary>
public static class ObserverSchema
{
    /// <summary>The advisory lock that serializes the whole apply across processes and replicas ("tobs_sa1").</summary>
    public const long ApplyLockKey = 0x746F62735F736131;

    /// <summary>
    /// Apply every schema object (idempotent). Waits for another process's apply to finish first. Before Marten builds
    /// its indexes, repairs version sequences that concurrent evaluators duplicated before TOBS-136, which would
    /// otherwise stop the unique (ServiceId, Sequence) index being built and so stop every process starting; returns
    /// what that repair changed (<see cref="SequenceRepair.None"/> on any database a single evaluator wrote).
    /// </summary>
    public static async Task<SequenceRepair> ApplyAsync(IDocumentStore store, string connectionString, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        await using var conn = await SessionAdvisoryLock.OpenUnpooledAsync(connectionString, ct);
        await SessionAdvisoryLock.AcquireAsync(conn, ApplyLockKey, ct);
        try
        {
            // The repair works on whatever tables already exist and creates none, so it can run before Marten.
            var repair = await VersionSequences.RenumberDuplicatesAsync(store, ct);
            // Marten next: it owns the observer schema the plain tables live in.
            await store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
            // Indexes on Marten's telemetry tables that are built concurrently rather than by Marten (TOBS-167, TOBS-188,
            // TOBS-201).
            await TelemetryIndexes.EnsureAsync(connectionString, ct);
            await RollupSchema.EnsureAsync(connectionString, ct);
            await HealthEventSchema.EnsureAsync(connectionString, ct);
            await AlertHistorySchema.EnsureAsync(connectionString, ct);
            await AlertOutboxSchema.EnsureAsync(connectionString, ct);
            await IssueShortIds.EnsureAsync(connectionString, ct);
            await VersionSequences.EnsureAsync(connectionString, ct);
            await QuarantinePayloadSchema.EnsureAsync(connectionString, ct);
            await AdmissionLedgerSchema.EnsureAsync(connectionString, ct);
            return repair;
        }
        finally
        {
            await SessionAdvisoryLock.ReleaseAsync(conn, ApplyLockKey);
        }
    }
}

/// <summary>
/// Session-level advisory locks around DDL (TOBS-152). Waiting is a loop of <c>pg_try_advisory_lock</c> rather than
/// one blocking <c>pg_advisory_lock</c>: a blocked statement keeps its snapshot open, and the holder's
/// <c>CREATE INDEX CONCURRENTLY</c> (<see cref="RollupSchema"/>) waits for every older snapshot in the database, so a
/// blocking waiter and the holder would wait on each other forever. Each try is a short statement that leaves no
/// snapshot behind.
/// </summary>
internal static class SessionAdvisoryLock
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    /// <summary>An unpooled connection: closing it ends the session, so a lock it holds can never outlive it in a
    /// pool.</summary>
    public static async Task<NpgsqlConnection> OpenUnpooledAsync(string connectionString, CancellationToken ct)
    {
        var conn = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        try
        {
            await conn.OpenAsync(ct);
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    public static async Task AcquireAsync(NpgsqlConnection conn, long key, CancellationToken ct)
    {
        while (true)
        {
            await using (var cmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(@k)", conn))
            {
                cmd.Parameters.AddWithValue("k", key);
                if (await cmd.ExecuteScalarAsync(ct) is true)
                    return;
            }
            await Task.Delay(Poll, ct);
        }
    }

    /// <summary>Release at once. Best effort: if the session is broken the lock went with it, and closing the
    /// connection ends the session anyway.</summary>
    public static async Task ReleaseAsync(NpgsqlConnection conn, long key)
    {
        try
        {
            await using var cmd = new NpgsqlCommand("SELECT pg_advisory_unlock(@k)", conn);
            cmd.Parameters.AddWithValue("k", key);
            await cmd.ExecuteScalarAsync();
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
        }
    }
}

/// <summary>
/// Applies <see cref="ObserverSchema"/> when the host starts, before any hosted service starts and before the server
/// listens (TOBS-152). A failure stops startup: a process that cannot create its schema would fail every request.
/// </summary>
public sealed class ObserverSchemaStartup(IDocumentStore store, string connectionString, ILogger<ObserverSchemaStartup> log)
    : IHostedLifecycleService
{
    /// <summary>The setting that turns the startup apply off (0/false/off/no): for a host with no database at all
    /// (the fast-lane test hosts). On by default.</summary>
    public const string EnabledKey = "OBSERVER_SCHEMA_APPLY";

    /// <summary>Whether a raw <see cref="EnabledKey"/> value leaves the apply on.</summary>
    public static bool IsEnabled(string? raw) => raw?.Trim().ToLowerInvariant() is not ("0" or "false" or "off" or "no");

    public Task StartingAsync(CancellationToken cancellationToken) =>
        ApplyAndLogAsync(store, connectionString, log, cancellationToken);

    /// <summary>
    /// Apply the schema (<see cref="ObserverSchema.ApplyAsync"/>) and log how long it took and what the version
    /// sequence repair changed, if anything. Every process that applies the schema logs through this, the API and
    /// evaluator hosts and the evaluator's admin one-shots alike (TOBS-157): whichever process starts first after an
    /// upgrade is the one that repairs, so each of them has to say so.
    /// </summary>
    public static async Task<SequenceRepair> ApplyAndLogAsync(
        IDocumentStore store, string connectionString, ILogger log, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(log);
        var started = System.Diagnostics.Stopwatch.StartNew();
        var repair = await ObserverSchema.ApplyAsync(store, connectionString, ct);
        log.LogInformation("Database schema applied in {ElapsedMs} ms", started.ElapsedMilliseconds);
        LogRepair(log, repair);
        return repair;
    }

    /// <summary>Log what the version sequence repair changed, if anything (TOBS-136).</summary>
    public static void LogRepair(ILogger log, SequenceRepair repair)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (repair.Versions > 0)
            log.LogWarning(
                "version sequences: renumbered {Versions} version(s) of {Services} service(s) that shared a sequence, and rewrote {Issues} issue(s) and {Alerts} recorded alert(s) to match",
                repair.Versions, repair.Services, repair.Issues, repair.Alerts);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
