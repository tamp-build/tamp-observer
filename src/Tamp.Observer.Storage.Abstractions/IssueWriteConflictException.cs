namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// An Issue in an <see cref="AdmittedBatch"/> was changed by someone else (typically a human status change) after
/// the evaluator read it, or an Issue new in the batch was created by another writer for the same fingerprint after the
/// evaluator looked for it (TOBS-238), so the batch was not written (TOBS-73). Nothing in the batch landed; the caller
/// re-reads and re-projects the event on top of the newer Issue.
/// </summary>
public sealed class IssueWriteConflictException : Exception
{
    public IssueWriteConflictException()
        : base("An Issue changed after it was read; the batch was not written.")
    {
    }

    public IssueWriteConflictException(string message)
        : base(message)
    {
    }

    public IssueWriteConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
