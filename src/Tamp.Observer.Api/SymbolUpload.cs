using System.Buffers;
using Microsoft.AspNetCore.Http.Features;
using Tamp.Observer.Domain;
using Tamp.Observer.Symbolication;

namespace Tamp.Observer.Api;

/// <summary>
/// Limits on symbol artifacts (TOBS-80), read once at startup like the other API settings. A missing or invalid
/// value falls back to the default, so a typo never fails startup.
/// <list type="bullet">
/// <item><c>OBSERVER_SYMBOLS_MAX_UPLOAD_MB</c> (1 to 256, default 20): the largest source map accepted on upload,
/// for every caller (human Editors and CI machine identities alike). A larger body is refused with 413.</item>
/// <item><c>OBSERVER_SYMBOLS_CACHE_MB</c> (0 to 16384, default 128): the approximate memory budget for parsed maps
/// kept between stack-trace views (<see cref="SourceMapCache"/>). 0 turns the cache off.</item>
/// </list>
/// </summary>
public sealed record SymbolLimits(long MaxUploadBytes, long CacheBytes)
{
    public const string MaxUploadKey = "OBSERVER_SYMBOLS_MAX_UPLOAD_MB";
    public const string CacheKey = "OBSERVER_SYMBOLS_CACHE_MB";
    public const int DefaultMaxUploadMb = 20;
    public const int MaxUploadMbCeiling = 256;
    public const int DefaultCacheMb = (int)(SourceMapCache.DefaultCapacityBytes / Mb);
    public const int CacheMbCeiling = 16384;
    private const long Mb = 1024 * 1024;

    public static SymbolLimits Default { get; } = new(DefaultMaxUploadMb * Mb, DefaultCacheMb * Mb);

    /// <summary>Read the limits through <paramref name="read"/> (the API passes its configuration, which carries the
    /// environment variables unprefixed and lets a test host set them).</summary>
    public static SymbolLimits From(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        return new SymbolLimits(
            Megabytes(read(MaxUploadKey), DefaultMaxUploadMb, 1, MaxUploadMbCeiling) * Mb,
            Megabytes(read(CacheKey), DefaultCacheMb, 0, CacheMbCeiling) * Mb);
    }

    private static long Megabytes(string? raw, int fallback, int min, int max) =>
        int.TryParse(raw?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var mb)
        && mb >= min && mb <= max
            ? mb
            : fallback;
}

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
        string? uploadedBy = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(artifacts);
        if (version is null || version.ProjectId != projectId)
            return Results.NotFound();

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
            Bytes = System.Text.Encoding.UTF8.GetByteCount(content),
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
    /// Reads an upload body of at most <paramref name="maxBytes"/> (TOBS-80). A declared Content-Length over the cap
    /// is refused before anything is read; a body without one is counted as it arrives and refused the moment it
    /// passes the cap, so an oversized upload is never held whole. The server's own request-size limit is raised
    /// (or lowered) to the cap for this request, so the setting, not the server default, decides. Returns the body
    /// as text, or the error to answer with: 415 for a non-JSON content type, 413 when too large.
    /// </summary>
    public static async Task<(string? Body, IResult? Error)> ReadBodyAsync(
        HttpRequest request, long maxBytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.HasJsonContentType())
            return (null, Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "Unsupported media type",
                detail: "send the source map as application/json"));
        if (request.ContentLength > maxBytes)
            return (null, TooLarge(maxBytes));

        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } serverLimit)
            serverLimit.MaxRequestBodySize = maxBytes;

        using var buffer = new MemoryStream(request.ContentLength is { } declared ? (int)declared : 0);
        var chunk = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            int read;
            while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > maxBytes)
                    return (null, TooLarge(maxBytes));
                buffer.Write(chunk, 0, read);
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, TooLarge(maxBytes));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        if (bytes.StartsWith(System.Text.Encoding.UTF8.Preamble))
            bytes = bytes[System.Text.Encoding.UTF8.Preamble.Length..];
        return (System.Text.Encoding.UTF8.GetString(bytes), null);
    }

    private static IResult TooLarge(long maxBytes) =>
        Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "Source map too large",
            detail: $"this server accepts source maps up to {maxBytes / (1024 * 1024)} MB ({maxBytes} bytes)");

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
