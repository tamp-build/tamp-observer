using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>Why a triage mutation did or did not apply.</summary>
public enum TriageOutcome
{
    /// <summary>Applied (or already in the requested state: every mutation is idempotent).</summary>
    Ok,
    /// <summary>No such Issue in the Project.</summary>
    IssueNotFound,
    /// <summary>The assignee is not an admitted identity on this instance.</summary>
    UnknownAssignee,
    /// <summary>No such Area in the Project's vocabulary.</summary>
    UnknownArea,
}

/// <summary>The outcome of a triage mutation and, when it applied, the Issue's triage state afterwards.</summary>
public sealed record TriageResult(TriageOutcome Outcome, IssueTriage? Triage)
{
    public static TriageResult Of(TriageOutcome outcome) => new(outcome, null);
}

/// <summary>
/// Read/write of Issue triage (assignee + Area tags, TOBS-26) and the per-project Area vocabulary (ADR 0007). Lives
/// in the Postgres system of record next to the Issue itself. Every mutation is per-Issue and idempotent, so a bulk
/// action is a plain loop over Issues with no batch endpoint to keep in step.
/// </summary>
public interface IIssueTriageStore
{
    /// <summary>The triage state of one Issue, or null when it has never been triaged.</summary>
    Task<IssueTriage?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default);

    /// <summary>Every triaged Issue in a project (untriaged Issues have no document and are absent).</summary>
    Task<IReadOnlyList<IssueTriage>> ListAsync(Guid projectId, CancellationToken ct = default);

    /// <summary>Assign the Issue to an admitted identity, or unassign it when <paramref name="assigneeEmail"/> is
    /// null. <paramref name="actor"/> is recorded as who made the change.</summary>
    Task<TriageResult> AssignAsync(
        Guid projectId, Guid issueId, string? assigneeEmail, string? actor, CancellationToken ct = default);

    /// <summary>Tag the Issue with an Area of the project's vocabulary. Tagging twice is a no-op.</summary>
    Task<TriageResult> AddAreaAsync(Guid projectId, Guid issueId, Guid areaId, string? actor, CancellationToken ct = default);

    /// <summary>Remove an Area tag from the Issue. Removing a tag it does not carry is a no-op.</summary>
    Task<TriageResult> RemoveAreaAsync(Guid projectId, Guid issueId, Guid areaId, string? actor, CancellationToken ct = default);

    /// <summary>The project's Area vocabulary, by name.</summary>
    Task<IReadOnlyList<Area>> ListAreasAsync(Guid projectId, CancellationToken ct = default);

    /// <summary>Add a name to the project's Area vocabulary, or return the existing Area of that name. The name must
    /// already be normalized (<see cref="Area.NormalizeName"/>).</summary>
    Task<Area> EnsureAreaAsync(Guid projectId, string normalizedName, CancellationToken ct = default);
}
