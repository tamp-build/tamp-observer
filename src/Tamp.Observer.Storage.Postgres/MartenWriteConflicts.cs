namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Recognizes a lost optimistic-concurrency race in Marten (TOBS-26, TOBS-73): someone else saved the document
/// between our load and our save.
/// </summary>
public static class MartenWriteConflicts
{
    /// <summary>
    /// True when <paramref name="ex"/> is Marten reporting a lost race: a concurrency exception for a stale
    /// version, or an already-exists exception for a lost race to create the document. Either may arrive wrapped
    /// in an <see cref="AggregateException"/>, which counts only when everything inside it is a conflict.
    /// </summary>
    public static bool IsWriteConflict(Exception ex) => ex switch
    {
        AggregateException agg => agg.InnerExceptions.Count > 0 && agg.InnerExceptions.All(IsWriteConflict),
        _ => ex is JasperFx.ConcurrencyException or JasperFx.DocumentAlreadyExistsException,
    };
}
