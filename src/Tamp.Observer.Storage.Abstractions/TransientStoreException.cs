namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// Thrown by a sink when a store refused a write for a reason that passes on its own (TOBS-133): the store is
/// overloaded, timed out, or is restarting. The write is retried without counting against the item, unlike a
/// failure the same item would hit every time, which is quarantined after a bounded number of attempts. A sink wraps
/// such an error only when its own exception types do not already say so (a <see cref="System.Data.Common.DbException"/>
/// reports it through <c>IsTransient</c>).
/// </summary>
public sealed class TransientStoreException(string message, Exception inner) : Exception(message, inner);
