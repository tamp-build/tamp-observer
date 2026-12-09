using Marten;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// Projects admitted error signals into Issues (ADR 0015): resolve-or-create by
/// (Project, Service, Fingerprint), increment count, track timing and affected versions, and flip a
/// resolved issue to regressed when it recurs in a later version (ADR 0008 sequence). Stateful per event
/// so repeated occurrences of one fingerprint aggregate into a single upsert, mirroring the entity
/// resolver (ADR 0004). The collected issues (new or updated) go into the admit batch for the sink.
///
/// Every existing Issue is projected from the stored version it was read at (<see cref="Versions"/>), and the sink
/// writes it back only if it is still at that version (TOBS-73). A human status change that lands between this
/// read and the write therefore makes the write fail instead of being overwritten, and the evaluator re-projects
/// the event on top of it. <paramref name="read"/> must record versions as it loads (a lightweight session does; a
/// query-only session does not), or existing Issues carry no version and the sink refuses them.
/// </summary>
public sealed class IssueProjector(IQuerySession read)
{
    private readonly Dictionary<string, Issue> _touched = [];
    private readonly List<PendingAlert> _alerts = [];
    private readonly Dictionary<Guid, Guid> _versions = [];

    public IReadOnlyCollection<Issue> Touched => _touched.Values;

    /// <summary>The stored version each existing touched Issue was read at, by Issue id. New Issues are absent.</summary>
    public IReadOnlyDictionary<Guid, Guid> Versions => _versions;

    /// <summary>Alerts raised this event: a NewIssue on first sight, a RegressedIssue on a resolved-to-regressed flip,
    /// with the count and version at the moment each was raised. They ride in the admit batch, and the sink writes them
    /// to the alert outbox with the Issues (TOBS-128), filling in the rest from the Issue as written, so a new Issue's
    /// alert names it by the number that write gives it (TOBS-98). <paramref name="receiptId"/> (the raw item's) makes
    /// each alert's id deterministic, so a retried write keeps one alert.</summary>
    public IReadOnlyList<IssueAlertIntent> AlertIntents(string? receiptId) =>
        [.. _alerts.Select(p => new IssueAlertIntent(
            AlertIntentIds.ForIssue(receiptId, p.Kind, p.Issue.ProjectId, p.Issue.Fingerprint),
            p.Kind.ToString(), p.Issue.Id, p.Count, p.VersionSequence))];

    public async Task ProjectAsync(
        Guid projectId, Guid serviceId, long versionSequence,
        string? errorType, string title, string groupingKey, DateTimeOffset at, CancellationToken ct)
    {
        var fingerprint = IssueFingerprint.Compute(serviceId, groupingKey);

        var created = false;
        if (!_touched.TryGetValue(fingerprint, out var issue))
        {
            issue = await read.Query<Issue>().SingleOrDefaultAsync(
                i => i.ProjectId == projectId && i.ServiceId == serviceId && i.Fingerprint == fingerprint, ct);
            if (issue is not null)
            {
                if (read.VersionFor(issue) is Guid version)
                    _versions[issue.Id] = version;
            }
            else
            {
                created = true;
                issue = new Issue
                {
                    Id = Guid.NewGuid(),
                    ProjectId = projectId,
                    ServiceId = serviceId,
                    Fingerprint = fingerprint,
                    Title = title,
                    ErrorType = errorType,
                    Status = IssueStatus.Unresolved,
                    Count = 0,
                    FirstSeenAtUtc = at,
                    LastSeenAtUtc = at,
                    FirstSeenVersionSequence = versionSequence,
                    LastSeenVersionSequence = versionSequence,
                };
            }
            _touched[fingerprint] = issue;
        }

        issue.Count += 1;
        if (at > issue.LastSeenAtUtc) issue.LastSeenAtUtc = at;
        if (at < issue.FirstSeenAtUtc) issue.FirstSeenAtUtc = at;
        issue.LastSeenVersionSequence = Math.Max(issue.LastSeenVersionSequence, versionSequence);
        if (!issue.AffectedVersionSequences.Contains(versionSequence))
            issue.AffectedVersionSequences.Add(versionSequence);

        // Regression: a resolved issue recurs in a version later than the one it was resolved in.
        var regressedNow = issue.RegressIfRecurredAfterResolve(versionSequence);

        if (created)
            _alerts.Add(new PendingAlert(AlertKind.NewIssue, issue, issue.Count, versionSequence));
        else if (regressedNow)
            _alerts.Add(new PendingAlert(AlertKind.RegressedIssue, issue, issue.Count, versionSequence));
    }

    private sealed record PendingAlert(AlertKind Kind, Issue Issue, long Count, long VersionSequence);
}
