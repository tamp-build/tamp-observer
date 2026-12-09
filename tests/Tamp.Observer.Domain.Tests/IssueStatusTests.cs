using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Domain.Tests;

/// <summary>
/// The Issue status rules (ADR 0015, ADR 0008, TOBS-73): what a human status change records, and when a recurrence
/// regresses a resolved Issue. Both writers of the status (the API and the evaluator's projection) go through these.
/// </summary>
public sealed class IssueStatusTests
{
    private static Issue NewIssue(long lastSeenVersion = 3) => new()
    {
        Fingerprint = "fp",
        Title = "boom",
        FirstSeenVersionSequence = 1,
        LastSeenVersionSequence = lastSeenVersion,
    };

    [Fact]
    public void Resolving_records_the_given_version()
    {
        var issue = NewIssue();
        issue.ApplyStatus(IssueStatus.Resolved, 2);
        Assert.Equal(IssueStatus.Resolved, issue.Status);
        Assert.Equal(2, issue.ResolvedInVersionSequence);
    }

    [Fact]
    public void Resolving_without_a_version_records_the_latest_version_seen()
    {
        var issue = NewIssue(lastSeenVersion: 5);
        issue.ApplyStatus(IssueStatus.Resolved);
        Assert.Equal(5, issue.ResolvedInVersionSequence);
    }

    [Fact]
    public void Reopening_clears_the_resolving_version()
    {
        var issue = NewIssue();
        issue.ApplyStatus(IssueStatus.Resolved);
        issue.ApplyStatus(IssueStatus.Unresolved);
        Assert.Equal(IssueStatus.Unresolved, issue.Status);
        Assert.Null(issue.ResolvedInVersionSequence);
    }

    [Theory]
    [InlineData(IssueStatus.Ignored)]
    [InlineData(IssueStatus.Regressed)]
    public void Ignoring_or_regressing_keeps_the_resolving_version(IssueStatus status)
    {
        var issue = NewIssue();
        issue.ApplyStatus(IssueStatus.Resolved, 2);
        issue.ApplyStatus(status, 9);
        Assert.Equal(status, issue.Status);
        Assert.Equal(2, issue.ResolvedInVersionSequence);
    }

    [Fact]
    public void A_resolved_issue_recurring_in_a_later_version_regresses()
    {
        var issue = NewIssue();
        issue.ApplyStatus(IssueStatus.Resolved, 3);
        Assert.True(issue.RegressIfRecurredAfterResolve(4));
        Assert.Equal(IssueStatus.Regressed, issue.Status);
        // Already regressed: a further recurrence is not a second flip.
        Assert.False(issue.RegressIfRecurredAfterResolve(5));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void A_resolved_issue_recurring_in_the_same_or_an_older_version_stays_resolved(long version)
    {
        var issue = NewIssue();
        issue.ApplyStatus(IssueStatus.Resolved, 3);
        Assert.False(issue.RegressIfRecurredAfterResolve(version));
        Assert.Equal(IssueStatus.Resolved, issue.Status);
    }

    [Theory]
    [InlineData(IssueStatus.Unresolved)]
    [InlineData(IssueStatus.Ignored)]
    public void Only_a_resolved_issue_regresses(IssueStatus status)
    {
        var issue = NewIssue();
        issue.ApplyStatus(status);
        Assert.False(issue.RegressIfRecurredAfterResolve(99));
        Assert.Equal(status, issue.Status);
    }

    [Fact]
    public void A_resolved_issue_with_no_resolving_version_does_not_regress()
    {
        var issue = NewIssue();
        issue.Status = IssueStatus.Resolved;
        Assert.False(issue.RegressIfRecurredAfterResolve(99));
        Assert.Equal(IssueStatus.Resolved, issue.Status);
    }
}
