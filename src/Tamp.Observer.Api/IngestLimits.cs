using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

namespace Tamp.Observer.Api;

/// <summary>
/// Limits on the browser front doors (TOBS-125), read once at startup like the other API settings. A missing or
/// invalid value falls back to the default, so a typo never fails startup.
/// <list type="bullet">
/// <item><c>OBSERVER_REPLAY_MAX_CHUNK_MB</c> (1 to 256, default 16): the largest replay chunk body accepted by
/// <c>/ingest/replay</c>. A larger body is refused with 413 before it is stored.</item>
/// <item><c>OBSERVER_CLIENT_MAX_BATCH_KB</c> (1 to 65536, default 1024): the largest browser-telemetry batch body
/// accepted by <c>/ingest/client</c>; larger is refused with 413.</item>
/// <item><c>OBSERVER_CLIENT_MAX_EVENTS</c> (1 to 10000, default 100): the most events in one batch; more is refused
/// with 413.</item>
/// <item><c>OBSERVER_CLIENT_MAX_FIELD_CHARS</c> (256 to 1048576, default 16384): the longest string kept in a batch
/// (an event's message, stack, URL, kind or level, and the batch's session id and user agent). A longer one is
/// truncated, ending in an ellipsis, and the batch is still accepted: one long stack must not cost the errors.</item>
/// </list>
/// </summary>
public sealed record IngestLimits(long ReplayMaxChunkBytes, long ClientMaxBatchBytes, int ClientMaxEvents, int ClientMaxFieldChars)
{
    public const string ReplayMaxChunkKey = "OBSERVER_REPLAY_MAX_CHUNK_MB";
    public const string ClientMaxBatchKey = "OBSERVER_CLIENT_MAX_BATCH_KB";
    public const string ClientMaxEventsKey = "OBSERVER_CLIENT_MAX_EVENTS";
    public const string ClientMaxFieldKey = "OBSERVER_CLIENT_MAX_FIELD_CHARS";

    public const int DefaultReplayMaxChunkMb = 16;
    public const int ReplayMaxChunkMbCeiling = 256;
    public const int DefaultClientMaxBatchKb = 1024;
    public const int ClientMaxBatchKbCeiling = 65536;
    public const int DefaultClientMaxEvents = 100;
    public const int ClientMaxEventsCeiling = 10000;
    public const int DefaultClientMaxFieldChars = 16384;
    public const int ClientMaxFieldCharsFloor = 256;
    public const int ClientMaxFieldCharsCeiling = 1048576;

    private const long Kb = 1024;
    private const long Mb = 1024 * 1024;

    public static IngestLimits Default { get; } = new(
        DefaultReplayMaxChunkMb * Mb, DefaultClientMaxBatchKb * Kb, DefaultClientMaxEvents, DefaultClientMaxFieldChars);

    /// <summary>Read the limits through <paramref name="read"/> (the API passes its configuration, which carries the
    /// environment variables unprefixed and lets a test host set them).</summary>
    public static IngestLimits From(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        return new IngestLimits(
            Whole(read(ReplayMaxChunkKey), DefaultReplayMaxChunkMb, 1, ReplayMaxChunkMbCeiling) * Mb,
            Whole(read(ClientMaxBatchKey), DefaultClientMaxBatchKb, 1, ClientMaxBatchKbCeiling) * Kb,
            Whole(read(ClientMaxEventsKey), DefaultClientMaxEvents, 1, ClientMaxEventsCeiling),
            Whole(read(ClientMaxFieldKey), DefaultClientMaxFieldChars, ClientMaxFieldCharsFloor, ClientMaxFieldCharsCeiling));
    }

    private static int Whole(string? raw, int fallback, int min, int max) =>
        int.TryParse(raw?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? n
            : fallback;
}

/// <summary>
/// Reads a request body of at most a given size (TOBS-80, TOBS-125). A declared Content-Length over the cap is refused
/// before anything is read; a body without one is counted as it arrives and refused the moment it passes the cap, so
/// an oversized body is never held whole. The server's own request-size limit is set to the cap for this request, so
/// the setting, not the server default, decides.
/// </summary>
public static class CappedBody
{
    /// <summary>The body's bytes, or null when it is larger than <paramref name="maxBytes"/>.</summary>
    public static async Task<byte[]?> ReadAsync(HttpRequest request, long maxBytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ContentLength > maxBytes)
            return null;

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
                    return null;
                buffer.Write(chunk, 0, read);
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// Bind a JSON body of at most <paramref name="maxBytes"/> to <typeparamref name="T"/> with the same serializer
    /// options the framework's own binding uses, answering the way it would: 415 for a non-JSON content type, 400 for
    /// a body that is empty, not JSON or JSON null. A body over the cap answers 413 with <paramref name="tooLargeTitle"/>.
    /// </summary>
    public static async Task<(T? Body, IResult? Error)> ReadJsonAsync<T>(
        HttpContext http, long maxBytes, string tooLargeTitle, CancellationToken ct = default) where T : class
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!http.Request.HasJsonContentType())
            return (null, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        if (await ReadAsync(http.Request, maxBytes, ct) is not { } bytes)
            return (null, TooLarge(tooLargeTitle, maxBytes));

        var options = http.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>()
            .Value.SerializerOptions;
        try
        {
            return JsonSerializer.Deserialize<T>(bytes, options) is { } body
                ? (body, null)
                : (null, Results.BadRequest("the body must be a JSON object"));
        }
        catch (JsonException)
        {
            return (null, Results.BadRequest("the body is not valid JSON"));
        }
    }

    /// <summary>413 naming the cap in the unit an operator sets it in.</summary>
    public static IResult TooLarge(string title, long maxBytes) =>
        Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: title,
            detail: maxBytes % (1024 * 1024) == 0
                ? $"this server accepts at most {maxBytes / (1024 * 1024)} MB ({maxBytes} bytes)"
                : $"this server accepts at most {maxBytes / 1024} KB ({maxBytes} bytes)");
}

/// <summary>Keeps a browser-telemetry batch inside <see cref="IngestLimits.ClientMaxFieldChars"/> (TOBS-125).</summary>
public static class ClientTelemetryLimits
{
    /// <summary>The batch with every free-text string cut to at most <paramref name="maxChars"/> characters. The
    /// service, version, environment and exception type are left alone: they are validated by shape and length
    /// downstream (<see cref="ClientAttribution"/>), and a cut one would be a different, wrong name.</summary>
    public static ClientTelemetryRequest Clip(ClientTelemetryRequest body, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(body);
        return body with
        {
            SessionId = ClipText(body.SessionId, maxChars),
            UserAgent = ClipText(body.UserAgent, maxChars),
            Events = body.Events?.Select(e => e with
            {
                Kind = ClipText(e.Kind, maxChars),
                Level = ClipText(e.Level, maxChars),
                Message = ClipText(e.Message, maxChars)!,
                Url = ClipText(e.Url, maxChars),
                Stack = ClipText(e.Stack, maxChars),
            }).ToArray()!,
        };
    }

    /// <summary><paramref name="value"/> cut to <paramref name="maxChars"/> characters, the last of them an ellipsis
    /// so the cut shows. Never splits a surrogate pair.</summary>
    public static string? ClipText(string? value, int maxChars)
    {
        if (value is null || value.Length <= maxChars)
            return value;
        var keep = maxChars - 1;
        if (keep > 0 && char.IsHighSurrogate(value[keep - 1]))
            keep -= 1;
        return string.Concat(value.AsSpan(0, keep), "…");
    }
}
