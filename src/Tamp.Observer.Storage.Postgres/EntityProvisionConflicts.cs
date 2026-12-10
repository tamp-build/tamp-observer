using Npgsql;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Recognizes a batch that lost a race to create a discovered entity (TOBS-236): another writer stored a Service,
/// Environment or Version under the same natural key first, and the natural-key unique index in
/// <see cref="ObserverStoreConfiguration"/> refused this one.
/// </summary>
public static class EntityProvisionConflicts
{
    // The Marten tables of the discovered entities, unqualified.
    private static readonly HashSet<string> EntityTables =
        new(StringComparer.Ordinal) { "mt_doc_service", "mt_doc_deploymentenvironment", VersionSequences.VersionTable };

    // A duplicate (ServiceId, Sequence) is a broken counter, not a lost race (TOBS-136): resolving again takes the same
    // reserved number and fails the same way, so it is not retried.
    private const string SequenceIndex = "uq_service_version_sequence";

    /// <summary>True when <paramref name="ex"/> (or an exception inside it) is a unique violation on a discovered
    /// entity's natural key.</summary>
    public static bool IsLostRace(Exception? ex) => ex switch
    {
        null => false,
        PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg =>
            pg.TableName is { } table && EntityTables.Contains(table) && pg.ConstraintName != SequenceIndex,
        AggregateException agg => agg.InnerExceptions.Any(IsLostRace),
        _ => IsLostRace(ex.InnerException),
    };
}
