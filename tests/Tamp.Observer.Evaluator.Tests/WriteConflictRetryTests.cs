using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// The optimistic-concurrency retry loop (TOBS-73) that both the evaluator's admit and a human status change run
/// under: conflicts are retried from scratch up to the budget, anything else propagates at once. Fast lane.
/// </summary>
public sealed class WriteConflictRetryTests
{
    private static readonly Func<int, CancellationToken, Task> NoPause = (_, _) => Task.CompletedTask;

    private static bool IsConflict(Exception ex) => ex is IssueWriteConflictException;

    [Fact]
    public async Task Returns_the_first_success_without_pausing()
    {
        var pauses = 0;
        var result = await WriteConflictRetry.RunAsync(
            _ => Task.FromResult(42), IsConflict, 3, CancellationToken.None, (_, _) => { pauses++; return Task.CompletedTask; });
        Assert.Equal(42, result);
        Assert.Equal(0, pauses);
    }

    [Fact]
    public async Task Retries_conflicts_until_an_attempt_wins()
    {
        var attempts = 0;
        var paused = new List<int>();
        var result = await WriteConflictRetry.RunAsync(
            _ => ++attempts < 3 ? throw new IssueWriteConflictException() : Task.FromResult(attempts),
            IsConflict, 5, CancellationToken.None, (n, _) => { paused.Add(n); return Task.CompletedTask; });
        Assert.Equal(3, result);
        Assert.Equal([1, 2], paused);
    }

    [Fact]
    public async Task The_last_conflict_propagates_once_the_budget_is_spent()
    {
        var attempts = 0;
        await Assert.ThrowsAsync<IssueWriteConflictException>(() => WriteConflictRetry.RunAsync<int>(
            _ => { attempts++; throw new IssueWriteConflictException("lost"); }, IsConflict, 4, CancellationToken.None, NoPause));
        Assert.Equal(4, attempts);
    }

    [Fact]
    public async Task Other_failures_propagate_without_a_retry()
    {
        var attempts = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => WriteConflictRetry.RunAsync<int>(
            _ => { attempts++; throw new InvalidOperationException(); }, IsConflict, 4, CancellationToken.None, NoPause));
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task Passes_the_token_to_each_attempt()
    {
        using var cts = new CancellationTokenSource();
        var seen = await WriteConflictRetry.RunAsync(token => Task.FromResult(token), IsConflict, 1, cts.Token);
        Assert.Equal(cts.Token, seen);
    }

    [Fact]
    public async Task The_default_pause_waits_briefly_and_honors_cancellation()
    {
        await WriteConflictRetry.JitteredPause(1, CancellationToken.None);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WriteConflictRetry.JitteredPause(3, cts.Token));
    }

    [Fact]
    public async Task Retries_with_the_default_pause()
    {
        var attempts = 0;
        var result = await WriteConflictRetry.RunAsync(
            _ => ++attempts < 2 ? throw new IssueWriteConflictException("lost", new InvalidOperationException()) : Task.FromResult("ok"),
            IsConflict, 2);
        Assert.Equal("ok", result);
    }

    [Fact]
    public async Task Rejects_a_budget_below_one_and_null_delegates()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => WriteConflictRetry.RunAsync(_ => Task.FromResult(1), IsConflict, 0));
        await Assert.ThrowsAsync<ArgumentNullException>(() => WriteConflictRetry.RunAsync<int>(null!, IsConflict, 1));
        await Assert.ThrowsAsync<ArgumentNullException>(() => WriteConflictRetry.RunAsync(_ => Task.FromResult(1), null!, 1));
    }
}
