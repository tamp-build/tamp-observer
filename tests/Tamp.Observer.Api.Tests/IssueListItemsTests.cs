using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The issue list's items (TOBS-147): the list showed version sequence numbers ("since v1", "1 -> 2") because it
/// carried nothing else. Each item now carries the version strings, matched by service and sequence.
/// </summary>
public sealed class IssueListItemsTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly Guid Svc = Guid.NewGuid();
    private static readonly Guid OtherSvc = Guid.NewGuid();

    private static ServiceVersion Version(Guid service, long seq, string text) => new()
    {
        Id = Guid.NewGuid(), ProjectId = Project, ServiceId = service, Sequence = seq, VersionString = text,
        FirstSeenAtUtc = DateTimeOffset.UnixEpoch,
    };

    private static Issue NewIssue(long first, long last, long? resolved = null) => new()
    {
        Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Svc, ShortId = 7, Fingerprint = "fp", Title = "Boom",
        ErrorType = "InvalidOperationException", Status = resolved is null ? IssueStatus.Unresolved : IssueStatus.Resolved,
        Count = 12, FirstSeenAtUtc = DateTimeOffset.UnixEpoch, LastSeenAtUtc = DateTimeOffset.UnixEpoch.AddDays(1),
        FirstSeenVersionSequence = first, LastSeenVersionSequence = last, ResolvedInVersionSequence = resolved,
        AffectedVersionSequences = [first, last],
    };

    [Fact]
    public void Each_item_carries_the_version_strings_of_its_own_service()
    {
        var versions = new[]
        {
            Version(Svc, 1, "1.2.0"), Version(Svc, 2, "1.3.0"), Version(Svc, 3, "1.4.0"),
            // Same sequence on another service: never matched.
            Version(OtherSvc, 1, "9.9.9"),
        };

        var item = Assert.Single(IssueListItems.From([NewIssue(1, 3, resolved: 2)], versions));

        Assert.Equal(("1.2.0", "1.4.0", "1.3.0"), (item.FirstSeenVersion, item.LastSeenVersion, item.ResolvedInVersion));
    }

    [Fact]
    public void An_unknown_version_reads_null_so_the_page_falls_back_to_the_sequence()
    {
        var item = Assert.Single(IssueListItems.From([NewIssue(1, 2)], [Version(Svc, 1, "1.2.0")]));

        Assert.Equal("1.2.0", item.FirstSeenVersion);
        Assert.Null(item.LastSeenVersion);
        Assert.Null(item.ResolvedInVersion);
    }

    [Fact]
    public void An_item_copies_every_issue_field()
    {
        // A field added to Issue later must reach the list too: the item is the list's whole Issue.
        var issue = NewIssue(1, 3, resolved: 2);
        var item = new IssueListItem(issue, (_, _) => null);

        foreach (var prop in typeof(Issue).GetProperties().Where(p => p.CanRead && p.CanWrite))
        {
            var expected = prop.GetValue(issue);
            var actual = prop.GetValue(item);
            if (expected is System.Collections.IEnumerable list and not string)
                Assert.Equal(list.Cast<object>(), ((System.Collections.IEnumerable)actual!).Cast<object>());
            else
                Assert.True(Equals(expected, actual), $"{prop.Name} was not copied");
        }
    }
}
