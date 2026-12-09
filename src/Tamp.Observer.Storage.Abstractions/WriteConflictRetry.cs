namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// The retry loop for optimistic-concurrency writes (TOBS-26, TOBS-73): run a whole read-apply-write attempt, and
/// when it loses a race (another writer saved first), pause briefly and run it again from a fresh read. Each round
/// at least one contender wins, so N simultaneous writers to one document need at most N rounds.
/// </summary>
public static class WriteConflictRetry
{
    /// <summary>
    /// Run <paramref name="attempt"/> until it succeeds, retrying only failures <paramref name="isConflict"/>
    /// recognizes, at most <paramref name="maxAttempts"/> times in all. The last conflict, and any other failure,
    /// propagates. <paramref name="pause"/> is awaited between attempts with the number of the attempt that just
    /// failed; the default is a short jittered delay that keeps losers from colliding again in lockstep.
    /// </summary>
    public static async Task<T> RunAsync<T>(
        Func<CancellationToken, Task<T>> attempt,
        Func<Exception, bool> isConflict,
        int maxAttempts,
        CancellationToken ct = default,
        Func<int, CancellationToken, Task>? pause = null)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        ArgumentNullException.ThrowIfNull(isConflict);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
        pause ??= JitteredPause;

        for (var n = 1; ; n++)
        {
            try
            {
                return await attempt(ct);
            }
            catch (Exception ex) when (n < maxAttempts && isConflict(ex))
            {
                await pause(n, ct);
            }
        }
    }

    /// <summary>A pause of a few milliseconds that grows with the attempt number. The jitter only spreads retries
    /// apart; it is not security-sensitive.</summary>
    public static Task JitteredPause(int failedAttempt, CancellationToken ct) =>
        Task.Delay(Random.Shared.Next(1, 5 * failedAttempt + 2), ct);
}
