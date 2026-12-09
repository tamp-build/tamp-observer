using Tamp.Observer.Domain;
using Tamp.Observer.Symbolication;

namespace Tamp.Observer.Api;

/// <summary>A stored symbol artifact, as the upload endpoint and the Symbols settings page report it (ADR 0017,
/// TOBS-70). The content is not echoed. <see cref="UploadedBy"/> is null for artifacts stored before it was recorded.</summary>
public sealed record SymbolArtifactView(
    Guid Id, Guid VersionId, string GeneratedFile, int Bytes, DateTimeOffset UploadedAtUtc, string? UploadedBy)
{
    public static SymbolArtifactView From(SymbolArtifactInfo a) =>
        new(a.Id, a.VersionId, a.GeneratedFile, a.Bytes, a.UploadedAtUtc, a.UploadedBy);
}

/// <summary>
/// Source-map upload (ADR 0017): validates and stores the map for one generated file of one release. The
/// generated file is normalised to the same key stack frames are matched on, so "assets/app.min.js?v=3"
/// and the frame "https://host/assets/app.min.js" meet at "app.min.js".
/// </summary>
public static class SymbolUpload
{
    public static async Task<IResult> SaveAsync(
        Guid projectId, ServiceVersion? version, string? file, string content, ISymbolArtifactStore artifacts,
        string? uploadedBy = null, CancellationToken ct = default, long? maxBytes = null)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        ArgumentNullException.ThrowIfNull(content);
        if (version is null || version.ProjectId != projectId)
            return Results.NotFound();

        var bytes = System.Text.Encoding.UTF8.GetByteCount(content);
        if (bytes > (maxBytes ?? SymbolLimits.Default.MaxUploadBytes))
            return TooLarge(maxBytes ?? SymbolLimits.Default.MaxUploadBytes);

        var key = Key(file);
        if (key is null)
            return BadFile();
        if (!SourceMapSymbolicator.IsValidSourceMap(content))
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad request",
                detail: "the body must be a Source Map v3 JSON document");

        var artifact = new SymbolArtifact
        {
            ProjectId = projectId,
            ServiceId = version.ServiceId,
            VersionId = version.Id,
            Kind = SymbolKind.JavaScriptSourceMap,
            GeneratedFile = key,
            Content = content,
            UploadedAtUtc = DateTimeOffset.UtcNow,
            Bytes = bytes,
            UploadedBy = string.IsNullOrWhiteSpace(uploadedBy) ? null : uploadedBy.Trim(),
        };
        await artifacts.SaveAsync(artifact, ct);
        return Results.Ok(new SymbolArtifactView(
            artifact.Id, artifact.VersionId, artifact.GeneratedFile, artifact.Bytes, artifact.UploadedAtUtc, artifact.UploadedBy));
    }

    /// <summary>
    /// Deletes the map stored for one generated file of a release (TOBS-70). The file is normalised the same
    /// way as on upload. 404 when the version is not in the project or no map is stored for the file.
    /// </summary>
    public static async Task<IResult> DeleteAsync(
        Guid projectId, ServiceVersion? version, string? file, ISymbolArtifactStore artifacts, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        if (version is null || version.ProjectId != projectId)
            return Results.NotFound();
        var key = Key(file);
        if (key is null)
            return BadFile();
        return await artifacts.DeleteAsync(projectId, version.ServiceId, version.Id, key, ct)
            ? Results.NoContent()
            : Results.NotFound();
    }

    /// <summary>
    /// 413 for an upload over the cap (TOBS-80), as a problem document naming the limit and the setting that
    /// raises it. Also what the request filter returns when Content-Length already exceeds the cap, before the
    /// body is read into memory.
    /// </summary>
    public static IResult TooLarge(long maxBytes) =>
        Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Payload too large",
            detail: $"the source map exceeds the upload limit of {maxBytes / (1024 * 1024)} MiB; "
                + $"minify without embedded sources or raise {SymbolLimits.MaxUploadEnvVar} on the API");

    /// <summary>The caller recorded as an artifact's uploader: the email, else the subject (a machine identity).</summary>
    public static string? Uploader(System.Security.Claims.ClaimsPrincipal user) =>
        user.Email() is { Length: > 0 } email ? email : user.SubjectId();

    private static string? Key(string? file)
    {
        var key = string.IsNullOrWhiteSpace(file) ? "" : StackTraceParser.FileKey(file.Trim());
        return key.Length == 0 || key.Length > 512 ? null : key;
    }

    private static IResult BadFile() =>
        Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad request",
            detail: "file must name the generated script the map belongs to, e.g. app.min.js");
}
