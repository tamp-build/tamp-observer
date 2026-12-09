namespace Tamp.Observer.Domain;

/// <summary>Kind of symbol artifact (ADR 0017). Source maps first; PDB/native are future.</summary>
public enum SymbolKind
{
    JavaScriptSourceMap = 0,
}

/// <summary>
/// An uploaded symbol artifact (ADR 0017), scoped to the exact release it belongs to. For JS this is a
/// Source Map v3; <see cref="Content"/> holds the map JSON inline (a blob tier is the future escape hatch).
/// </summary>
public class SymbolArtifact
{
    public Guid Id { get; set; }

    public Guid ProjectId { get; set; }
    public Guid ServiceId { get; set; }
    public Guid VersionId { get; set; }

    public SymbolKind Kind { get; set; }

    /// <summary>The generated file the artifact maps, e.g. "app.min.js".</summary>
    public required string GeneratedFile { get; set; }

    /// <summary>The artifact content (for JS, the source map JSON).</summary>
    public required string Content { get; set; }

    public DateTimeOffset UploadedAtUtc { get; set; }

    /// <summary>Size of <see cref="Content"/> in UTF-8 bytes, recorded at upload so listings need not load the map.</summary>
    public int Bytes { get; set; }

    /// <summary>Who uploaded it: the caller's email, or its subject when the identity carries no email (a CI
    /// machine identity). Null for artifacts stored before this was recorded.</summary>
    public string? UploadedBy { get; set; }
}

/// <summary>A stored symbol artifact without its content: what the Symbols settings page lists (TOBS-70).</summary>
public sealed record SymbolArtifactInfo(
    Guid Id, Guid ServiceId, Guid VersionId, string GeneratedFile, int Bytes, DateTimeOffset UploadedAtUtc, string? UploadedBy);

/// <summary>A minified stack frame (1-based line/column, as stack traces report).</summary>
public readonly record struct MinifiedFrame(string File, int Line, int Column);

/// <summary>
/// A window of original source around a resolved frame (from the map's <c>sourcesContent</c>).
/// <see cref="StartLine"/> is the 1-based line number of the first entry in <see cref="Lines"/>.
/// </summary>
public sealed record SourceContext(int StartLine, IReadOnlyList<string> Lines);

/// <summary>
/// A resolved original frame (1-based line/column). <see cref="Name"/> is the original identifier the map
/// records at the generated position (for a call site, the callee), not necessarily the enclosing function.
/// <see cref="Context"/> is present only when the map embeds the original source.
/// </summary>
public sealed record OriginalFrame(string Source, int Line, int Column, string? Name, SourceContext? Context = null);

/// <summary>
/// The outcome of symbolicating a whole stack against one release (ADR 0017). <see cref="Frames"/> is
/// index-aligned with the input (null where a frame could not be resolved). <see cref="ArtifactFiles"/> are
/// the generated files that had a usable artifact; <see cref="MissingFiles"/> those with none uploaded for
/// the version, which is what the "not symbolicated" warning reports. <see cref="ReleaseHasArtifacts"/> is true
/// when the release has any artifact at all, whether or not this stack touches it (TOBS-80: it decides whether a
/// stack's frames can be told apart as the app's own or third-party).
/// </summary>
public sealed record StackSymbolication(
    IReadOnlyList<OriginalFrame?> Frames, IReadOnlyList<string> ArtifactFiles, IReadOnlyList<string> MissingFiles,
    bool ReleaseHasArtifacts = false);

/// <summary>Loads and stores symbol artifacts (ADR 0017).</summary>
public interface ISymbolArtifactStore
{
    Task<SymbolArtifact?> FindAsync(Guid projectId, Guid serviceId, Guid versionId, string generatedFile, CancellationToken ct = default);
    Task SaveAsync(SymbolArtifact artifact, CancellationToken ct = default);

    /// <summary>The artifacts stored for a project (optionally one version), without their content.</summary>
    Task<IReadOnlyList<SymbolArtifactInfo>> ListAsync(Guid projectId, Guid? versionId = null, CancellationToken ct = default);

    /// <summary>Deletes the artifact for one release file; false when there was none.</summary>
    Task<bool> DeleteAsync(Guid projectId, Guid serviceId, Guid versionId, string generatedFile, CancellationToken ct = default);
}

/// <summary>Resolves a minified frame to its original source (ADR 0017).</summary>
public interface ISymbolicator
{
    Task<OriginalFrame?> SymbolicateAsync(Guid projectId, Guid serviceId, Guid versionId, MinifiedFrame frame, CancellationToken ct = default);

    /// <summary>Resolves every frame of a stack, loading and decoding each generated file's artifact once.</summary>
    Task<StackSymbolication> SymbolicateStackAsync(
        Guid projectId, Guid serviceId, Guid versionId, IReadOnlyList<MinifiedFrame> frames, CancellationToken ct = default);
}
