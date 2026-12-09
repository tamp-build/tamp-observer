using System.Text.Json.Nodes;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// The repair plan for duplicate version sequences (TOBS-136), with no database: shared sequences take consecutive
/// numbers, later ones move up past the extras, gaps and existing order are kept, and an Issue's version fields map to
/// the reading that changes no verdict.
/// </summary>
public sealed class SequenceRenumberingTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid(),
        E = Guid.NewGuid(), F = Guid.NewGuid();

    // 1, 2, 2, 3, 3, 5: two pairs and a gap.
    private static SequenceRenumbering Sample() =>
        SequenceRenumbering.Plan([(A, 1), (B, 2), (C, 2), (D, 3), (E, 3), (F, 5)]);

    [Fact]
    public void Shared_sequences_take_consecutive_numbers_and_later_ones_move_up()
    {
        var plan = Sample();

        Assert.Equal(new[] { (C, 3L), (D, 4L), (E, 5L), (F, 7L) }, plan.Changed);
    }

    [Fact]
    public void Map_gives_the_range_an_old_sequence_now_covers()
    {
        var plan = Sample();

        Assert.Equal((1L, 1L), plan.Map(1));
        Assert.Equal((2L, 3L), plan.Map(2));
        Assert.Equal((4L, 5L), plan.Map(3));
        Assert.Equal((6L, 6L), plan.Map(4)); // held by no version: between 3's range and 5's new number
        Assert.Equal((7L, 7L), plan.Map(5));
        Assert.Equal((9L, 9L), plan.Map(7));
        Assert.Equal((0L, 0L), plan.Map(0));
    }

    [Fact]
    public void A_service_with_no_duplicate_changes_nothing()
    {
        var plan = SequenceRenumbering.Plan([(A, 1), (B, 3), (C, 4)]);

        Assert.Empty(plan.Changed);
        Assert.Equal((3L, 3L), plan.Map(3));
        Assert.Equal((2L, 2L), plan.Map(2));
    }

    [Fact]
    public void Versions_out_of_sequence_order_are_refused()
    {
        Assert.Throws<ArgumentException>(() => SequenceRenumbering.Plan([(A, 2), (B, 1)]));
    }

    [Fact]
    public void An_issue_takes_the_earliest_first_seen_the_latest_last_seen_and_resolved_and_every_affected()
    {
        var doc = JsonNode.Parse("""
            {"Title":"boom","FirstSeenVersionSequence":2,"LastSeenVersionSequence":3,"ResolvedInVersionSequence":2,
             "AffectedVersionSequences":[5,2,3],"Count":4}
            """)!.AsObject();

        Assert.True(VersionSequences.RemapIssue(doc, Sample()));

        Assert.Equal(2, (long)doc["FirstSeenVersionSequence"]!);
        Assert.Equal(5, (long)doc["LastSeenVersionSequence"]!);
        Assert.Equal(3, (long)doc["ResolvedInVersionSequence"]!);
        Assert.Equal(new long[] { 7, 2, 3, 4, 5 }, doc["AffectedVersionSequences"]!.AsArray().Select(n => (long)n!));
        Assert.Equal("boom", (string)doc["Title"]!);
        Assert.Equal(4, (long)doc["Count"]!);
    }

    [Fact]
    public void An_issue_below_the_first_duplicate_or_not_resolved_is_left_alone()
    {
        var doc = JsonNode.Parse("""
            {"FirstSeenVersionSequence":1,"LastSeenVersionSequence":1,"ResolvedInVersionSequence":null,
             "AffectedVersionSequences":[1]}
            """)!.AsObject();

        Assert.False(VersionSequences.RemapIssue(doc, Sample()));
        Assert.Null(doc["ResolvedInVersionSequence"]);
    }
}
