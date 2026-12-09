using System.Data.Common;
using System.Net.Http;
using System.Net.Sockets;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// Tells a failure that passes on its own from one the same item hits every time (TOBS-133). A transient failure (the
/// store is unreachable, timed out, or asked to be retried) leaves the item to be retried as often as it takes and is
/// never counted against it. Every other failure counts, and an item that keeps failing is quarantined after a bounded
/// number of attempts, so one poison item cannot stop ingest for every project.
/// </summary>
public static class IngestFailures
{
    /// <summary>True when <paramref name="error"/> is transient. <paramref name="ct"/> is the drain's own token: a
    /// cancellation that is not the drain stopping is a timeout.</summary>
    public static bool IsTransient(Exception error, CancellationToken ct = default)
    {
        for (var e = error; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case TransientStoreException:
                    return true;
                // A database client knows best: Npgsql says true for a lost or refused connection, a timeout, a
                // server shutting down or out of resources, a serialization failure or deadlock; false for an error
                // the server raised about the data, which the same write raises again.
                case DbException db:
                    return db.IsTransient;
                case TimeoutException or SocketException or HttpRequestException:
                    return true;
                case OperationCanceledException when !ct.IsCancellationRequested:
                    return true;
                case IOException when e.InnerException is null || e.InnerException is SocketException:
                    return true;
                case AggregateException agg:
                    return agg.InnerExceptions.Count > 0 && agg.InnerExceptions.All(x => IsTransient(x, ct));
            }
        }
        return false;
    }
}
