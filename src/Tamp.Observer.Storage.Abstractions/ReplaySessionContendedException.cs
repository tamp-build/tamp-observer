namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// A replay session's metadata could not be advanced because other chunks of the same session kept saving first,
/// past the store's retry bound (TOBS-125). Nothing was recorded for the chunk. Transient: the chunk may be sent again.
/// </summary>
public sealed class ReplaySessionContendedException : Exception
{
    public ReplaySessionContendedException()
        : base("The replay session stayed contended past the retry bound; the chunk was not recorded.")
    {
    }

    public ReplaySessionContendedException(string message)
        : base(message)
    {
    }

    public ReplaySessionContendedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
