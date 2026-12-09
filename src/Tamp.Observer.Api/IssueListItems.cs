using System.Diagnostics.CodeAnalysis;
using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

/// <summary>
/// An Issue as the issue list serves it (TOBS-147): every <see cref="Issue"/> field, plus the version strings its
/// version sequences stand for, so the list and the overview can show "1.3.0" rather than the server-assigned
/// sequence number. A string is null when the version is not known (no such version recorded, or the lookup could
/// not be made); the page then falls back to the sequence.
/// </summary>
public sealed class IssueListItem : Issue
{
    /// <summary>The version string of <see cref="Issue.FirstSeenVersionSequence"/>, or null when unknown.</summary>
    public string? FirstSeenVersion { get; init; }

    /// <summary>The version string of <see cref="Issue.LastSeenVersionSequence"/>, or null when unknown.</summary>
    public string? LastSeenVersion { get; init; }

    /// <summary>The version string of <see cref="Issue.ResolvedInVersionSequence"/>, or null when it is not
    /// resolved in a version or that version is unknown.</summary>
    public string? ResolvedInVersion { get; init; }

    /// <summary>For deserialization: an API client reading the list.</summary>
    public IssueListItem()
    {
    }

    /// <summary>A copy of <paramref name="issue"/> with the version strings <paramref name="version"/> gives for its
    /// service's sequences, and with <paramref name="count"/> as its Events when given (its count in the list's
    /// Environment scope, TOBS-161).</summary>
    [SetsRequiredMembers]
    public IssueListItem(Issue issue, Func<Guid, long, string?> version, long? count = null)
    {
        ArgumentNullException.ThrowIfNull(issue);
        ArgumentNullException.ThrowIfNull(version);
        Id = issue.Id;
        ProjectId = issue.ProjectId;
        ServiceId = issue.ServiceId;
        ShortId = issue.ShortId;
        Fingerprint = issue.Fingerprint;
        Title = issue.Title;
        ErrorType = issue.ErrorType;
        Status = issue.Status;
        Count = count ?? issue.Count;
        FirstSeenAtUtc = issue.FirstSeenAtUtc;
        LastSeenAtUtc = issue.LastSeenAtUtc;
        FirstSeenVersionSequence = issue.FirstSeenVersionSequence;
        LastSeenVersionSequence = issue.LastSeenVersionSequence;
        ResolvedInVersionSequence = issue.ResolvedInVersionSequence;
        AffectedVersionSequences = [.. issue.AffectedVersionSequences];
        FirstSeenVersion = version(issue.ServiceId, issue.FirstSeenVersionSequence);
        LastSeenVersion = version(issue.ServiceId, issue.LastSeenVersionSequence);
        ResolvedInVersion = issue.ResolvedInVersionSequence is { } resolved ? version(issue.ServiceId, resolved) : null;
    }
}

/// <summary>Builds the issue list's items (TOBS-147): the issues with their version strings.</summary>
public static class IssueListItems
{
    /// <summary>The issues with the version strings found in <paramref name="versions"/> (matched by service and
    /// sequence; versions of other services never match), and, given <paramref name="counts"/>, with each Issue's
    /// Events in the list's Environment scope by fingerprint in place of its all-environment total (TOBS-161).</summary>
    public static IReadOnlyList<IssueListItem> From(
        IReadOnlyList<Issue> issues, IReadOnlyList<ServiceVersion> versions, IReadOnlyDictionary<string, long>? counts = null)
    {
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(versions);
        var byKey = new Dictionary<(Guid, long), string>();
        foreach (var v in versions)
            byKey.TryAdd((v.ServiceId, v.Sequence), v.VersionString);
        return [.. issues.Select(i => new IssueListItem(i, (service, seq) => byKey.GetValueOrDefault((service, seq)),
            counts is null ? null : counts.GetValueOrDefault(i.Fingerprint)))];
    }

    /// <summary>
    /// The issues with their version strings, read for exactly the services and sequences the issues name. The
    /// strings are an enrichment: when the versions cannot be read the issues are still served, without them, and the
    /// page shows the sequences instead.
    /// </summary>
    public static async Task<IReadOnlyList<IssueListItem>> WithVersionsAsync(
        Guid projectId, IReadOnlyList<Issue> issues, IDocumentStore docs, CancellationToken ct,
        IReadOnlyDictionary<string, long>? counts = null)
    {
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(docs);
        if (issues.Count == 0)
            return [];
        var services = issues.Select(i => i.ServiceId).Distinct().ToArray();
        var sequences = issues
            .SelectMany(i => i.ResolvedInVersionSequence is { } r
                ? new[] { i.FirstSeenVersionSequence, i.LastSeenVersionSequence, r }
                : [i.FirstSeenVersionSequence, i.LastSeenVersionSequence])
            .Distinct()
            .ToArray();
        IReadOnlyList<ServiceVersion> versions;
        try
        {
            await using var s = docs.QuerySession();
            versions = await s.Query<ServiceVersion>()
                .Where(v => v.ProjectId == projectId && services.Contains(v.ServiceId) && sequences.Contains(v.Sequence))
                .ToListAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            versions = [];
        }
        return From(issues, versions, counts);
    }
}
