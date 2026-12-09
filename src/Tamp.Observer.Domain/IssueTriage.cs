namespace Tamp.Observer.Domain;

/// <summary>
/// The human triage state of an <see cref="Issue"/> (design 7.2, TOBS-26): who owns it and which Areas it is
/// tagged with. One document per Issue, keyed by the Issue's id.
///
/// Kept apart from the Issue document on purpose. The evaluator's projection (ADR 0015) loads an Issue, bumps its
/// counts and stores the WHOLE document back on every admit pass, so a field a human sets on the Issue itself can
/// be overwritten by a projection that loaded the document just before the human wrote. The hotter the issue, the
/// more likely that is, and hot issues are exactly the ones people assign. The projection never touches this
/// document, so assignment and tagging cannot be lost to it.
/// </summary>
public sealed class IssueTriage
{
    /// <summary>The Issue's id (one triage document per Issue).</summary>
    public Guid Id { get; set; }

    /// <summary>Owning Project, so reads stay project-scoped.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>The assignee: the normalized email of an admitted identity (<see cref="AllowedIdentity"/>), never
    /// free text. Null when unassigned.</summary>
    public string? AssigneeEmail { get; set; }

    /// <summary>The Areas this Issue is tagged with (ADR 0007: many-to-many, by reference into the project's
    /// managed vocabulary so a rename is clean).</summary>
    public List<Guid> AreaIds { get; set; } = [];

    /// <summary>When the triage state last changed.</summary>
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>The email of whoever last changed it, when known.</summary>
    public string? UpdatedBy { get; set; }
}
