using Npgsql;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Recognizes a lost optimistic-concurrency race in Marten (TOBS-26, TOBS-73): someone else saved the document
/// between our load and our save. That includes a lost race to create a new Issue (TOBS-238): two writers that both
/// found no Issue for a fingerprint each insert one under a new id, and the Issue's natural-key unique index refuses
/// the second, which is retried on the Issue the first one created.
/// </summary>
public static class MartenWriteConflicts
{
    /// <summary>The name Marten gives the Issue's natural-key unique index, (ProjectId, ServiceId, Fingerprint), in
    /// <see cref="ObserverStoreConfiguration"/>. Pinned against the store's own mapping by a fast-lane test, so a change
    /// there cannot quietly turn the lost race back into a failure.</summary>
    public const string IssueFingerprintIndex = VersionSequences.IssueTable + "_uidx_project_idservice_idfingerprint";

    /// <summary>
    /// True when <paramref name="ex"/> is Marten reporting a lost race: a concurrency exception for a stale version, or
    /// a lost race to create a document, where another writer inserted one with the same id or, for an Issue, the same
    /// natural key (<see cref="IsIssueCreateRace"/>). Any may arrive wrapped in an <see cref="AggregateException"/>,
    /// which counts only when everything inside it is a conflict.
    /// <para>
    /// Marten reports both kinds of insert refusal as an already-exists exception: an id already taken with no database
    /// error inside, and a unique violation on any other unique index with that violation inside. So the violation, when
    /// there is one, decides: only the Issue's natural key is a race. One on any other index is not a race to retry: the
    /// Issue short number's index, for one, is the backstop behind a locked counter (TOBS-65), and a duplicate there is a
    /// broken counter, which a retry meets again.
    /// </para>
    /// </summary>
    public static bool IsWriteConflict(Exception ex) => ex switch
    {
        AggregateException agg => agg.InnerExceptions.Count > 0 && agg.InnerExceptions.All(IsWriteConflict),
        JasperFx.ConcurrencyException => true,
        JasperFx.DocumentAlreadyExistsException => UniqueViolationIn(ex) is not { } pg || IsIssueNaturalKey(pg),
        _ => IsIssueCreateRace(ex),
    };

    /// <summary>
    /// True when <paramref name="ex"/>, or an exception it wraps, is a unique violation on exactly the Issue's
    /// natural-key index (TOBS-238): another writer created the Issue for this fingerprint after we looked for it. A
    /// unique violation on any other index, of the Issue table or another, is not this race.
    /// </summary>
    public static bool IsIssueCreateRace(Exception? ex) =>
        UniqueViolationIn(ex) is { } pg && IsIssueNaturalKey(pg);

    private static bool IsIssueNaturalKey(PostgresException pg) =>
        pg.TableName == VersionSequences.IssueTable && pg.ConstraintName == IssueFingerprintIndex;

    private static PostgresException? UniqueViolationIn(Exception? ex) => ex switch
    {
        null => null,
        PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg => pg,
        _ => UniqueViolationIn(ex.InnerException),
    };
}
