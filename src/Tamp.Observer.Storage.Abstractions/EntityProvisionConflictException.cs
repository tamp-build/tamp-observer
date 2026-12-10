namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// A Service, Environment or Version new in an <see cref="AdmittedBatch"/> was created by another writer, under the same
/// natural key, after the evaluator looked for it (TOBS-236), so the store's natural-key unique index refused the batch.
/// Nothing in the batch landed; the caller resolves again, finds the other writer's entity, and re-projects on it, so one
/// entity never has two ids.
/// </summary>
public sealed class EntityProvisionConflictException : Exception
{
    public EntityProvisionConflictException()
        : base("An entity in the batch was created by another writer; the batch was not written.")
    {
    }

    public EntityProvisionConflictException(string message)
        : base(message)
    {
    }

    public EntityProvisionConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
