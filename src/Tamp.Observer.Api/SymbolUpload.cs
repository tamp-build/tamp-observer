using Tamp.Observer.Domain;
using Tamp.Observer.Symbolication;

namespace Tamp.Observer.Api;

/// <summary>A stored symbol artifact, as the upload endpoint reports it (ADR 0017). The content is not echoed.</summary>
public sealed record SymbolArtifactView(Guid Id, Guid VersionId, string GeneratedFile, int Bytes, DateTimeOffset UploadedAtUtc);

/// <summary>
/// Source-map upload (ADR 0017): validates and stores the map for one generated file of one release. The
/// generated file is normalised to the same key stack frames are matched on, so "assets/app.min.js?v=3"
/// and the frame "https://host/assets/app.min.js" meet at "app.min.js".
/// </summary>
public static class SymbolUpload
{
    public static async Task<IResult> SaveAsync(
        Guid projectId, ServiceVersion? version, string? file, string content, ISymbolArtifactStore artifacts,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        if (version is null || version.ProjectId != projectId)
            return Results.NotFound();

        var key = string.IsNullOrWhiteSpace(file) ? "" : StackTraceParser.FileKey(file.Trim());
        if (key.Length == 0 || key.Length > 512)
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bad request",
                detail: "file must name the generated script the map belongs to, e.g. app.min.js");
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
        };
        await artifacts.SaveAsync(artifact, ct);
        return Results.Ok(new SymbolArtifactView(
            artifact.Id, artifact.VersionId, artifact.GeneratedFile, System.Text.Encoding.UTF8.GetByteCount(content), artifact.UploadedAtUtc));
    }
}
