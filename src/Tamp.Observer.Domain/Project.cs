namespace Tamp.Observer.Domain;

/// <summary>
/// The only administered entity and the trust root (ADR 0007). A human creates a Project; it is
/// never auto-created from telemetry. Service, DeploymentEnvironment, and ServiceVersion are all
/// discovered <em>within</em> a trusted Project. An unknown project is rejected to quarantine, not
/// provisioned.
/// </summary>
public class Project
{
    /// <summary>Marten document identity. Assigned on first store.</summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Human-facing, stable key and ingestion identity (unique across the installation). This is the
    /// trust-granting handle an operator configures agents against.
    /// </summary>
    public required string Key { get; set; }

    /// <summary>Display name.</summary>
    public required string Name { get; set; }

    /// <summary>Optional free-text description.</summary>
    public string? Description { get; set; }

    /// <summary>
    /// Storage tier for this Project (ADR 0005). The tier is an upward-only ratchet; a downgrade is
    /// illegal in the config model. Default is the Postgres floor.
    /// </summary>
    public StorageTier StorageTier { get; set; } = StorageTier.Postgres;

    /// <summary>
    /// Optional per-project enforcement posture (ADR 0002). <c>null</c> means inherit the instance
    /// default. Resolution is Project -&gt; Instance (one layer shorter than tamp.findings, because
    /// tamp-observer has no Client entity).
    /// </summary>
    public EnforcementMode? EnforcementMode { get; set; }

    /// <summary>When the Project was created.</summary>
    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>
    /// A project key as sent or configured, made ready to look up (TOBS-192): surrounding whitespace is not part of a
    /// key, so it is trimmed (a padded <c>tamp.project.key</c> or header names the same project as the bare key), and
    /// a key that is empty or blank names no project at all, so it is null. Applied wherever a key comes in: the
    /// evaluator's admit path, the browser front doors and project creation.
    /// </summary>
    public static string? NormalizeKey(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();
}
