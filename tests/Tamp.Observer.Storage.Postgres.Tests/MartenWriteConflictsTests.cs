using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>Which Marten failures count as a lost optimistic-concurrency race (TOBS-26, TOBS-73). Fast lane.</summary>
public sealed class MartenWriteConflictsTests
{
    private static readonly Guid Id = Guid.NewGuid();

    [Fact]
    public void A_stale_version_is_a_conflict() =>
        Assert.True(MartenWriteConflicts.IsWriteConflict(new JasperFx.ConcurrencyException(typeof(Issue), Id)));

    [Fact]
    public void A_lost_race_to_create_is_a_conflict() =>
        Assert.True(MartenWriteConflicts.IsWriteConflict(new JasperFx.DocumentAlreadyExistsException(typeof(Issue), Id)));

    [Fact]
    public void An_aggregate_of_only_conflicts_is_a_conflict() =>
        Assert.True(MartenWriteConflicts.IsWriteConflict(new AggregateException(
            new JasperFx.ConcurrencyException(typeof(Issue), Id),
            new JasperFx.DocumentAlreadyExistsException(typeof(Issue), Id))));

    [Fact]
    public void An_aggregate_with_any_other_failure_is_not() =>
        Assert.False(MartenWriteConflicts.IsWriteConflict(new AggregateException(
            new JasperFx.ConcurrencyException(typeof(Issue), Id), new InvalidOperationException())));

    [Fact]
    public void An_empty_aggregate_is_not() =>
        Assert.False(MartenWriteConflicts.IsWriteConflict(new AggregateException()));

    [Fact]
    public void Any_other_failure_is_not() =>
        Assert.False(MartenWriteConflicts.IsWriteConflict(new InvalidOperationException()));
}
