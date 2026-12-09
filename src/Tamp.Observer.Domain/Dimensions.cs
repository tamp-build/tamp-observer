namespace Tamp.Observer.Domain;

/// <summary>
/// Dimensions stamped on events, not structural entities (ADR 0007). They are slice/triage and
/// correlation keys, not part of entity identity, so they live as value types rather than documents.
/// </summary>
public static class Synthetic
{
    /// <summary>Bucket for telemetry with no <c>service.version</c> (ADR 0008).</summary>
    public const string UnversionedBuild = "unversioned";

    /// <summary>True when a raw <c>service.version</c> names no version (TOBS-156): missing, empty and whitespace-only
    /// alike, so a blank value joins the <see cref="UnversionedBuild"/> bucket instead of becoming a version of its
    /// own.</summary>
    public static bool IsUnversioned(string? rawVersion) => string.IsNullOrWhiteSpace(rawVersion);

    /// <summary>The version to file a raw <c>service.version</c> under: the value itself, or
    /// <see cref="UnversionedBuild"/> when it <see cref="IsUnversioned">names no version</see>.</summary>
    public static string VersionOrUnversioned(string? rawVersion) => IsUnversioned(rawVersion) ? UnversionedBuild : rawVersion!;

    /// <summary>Bucket for telemetry with no <c>service.instance.id</c> (ADR 0008).</summary>
    public const string UnknownInstance = "unknown-instance";
}

/// <summary>
/// Backend process/host instance from OTLP <c>service.instance.id</c> (ADR 0007). A slice/triage
/// dimension, not part of identity; synthesized as <see cref="Synthetic.UnknownInstance"/> and flagged
/// when missing, rather than fabricating distinct instances we cannot distinguish.
/// </summary>
public readonly record struct InstanceId(string Value, bool IsSynthesized = false)
{
    /// <summary>The <see cref="Synthetic.UnknownInstance"/> value, flagged as synthesized.</summary>
    public static InstanceId Unknown { get; } = new(Synthetic.UnknownInstance, IsSynthesized: true);

    /// <summary>The instance to stamp for a raw <c>service.instance.id</c> (TOBS-137). Missing, empty and
    /// whitespace-only all mean the agent named no instance, so they share the <see cref="Synthetic.UnknownInstance"/>
    /// bucket instead of an empty instance of their own.</summary>
    public static string ValueOrUnknown(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? Synthetic.UnknownInstance : raw;
}

/// <summary>
/// Frontend session key: a client-minted opaque UUID (ADR 0007). Not a user, not an IP. The key for
/// replay events and for stitching a frontend session to backend errors (ADR 0010).
/// </summary>
public readonly record struct SessionId(Guid Value);
