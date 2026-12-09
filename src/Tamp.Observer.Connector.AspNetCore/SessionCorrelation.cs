using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Tamp.Observer.Connector.AspNetCore;

/// <summary>
/// The server half of the session-id correlation (ADR 0010 section 4). A browser running a tamp-observer session
/// (the observer SPA, or an app using the Blazor connector) sends its session id in the <c>X-Tamp-Session-Id</c>
/// header and the <c>tamp_session_id</c> cookie. For the duration of a request that carries one, it is the ambient
/// session: stamped on the request span, on every span started inside the request, and on every log record written
/// inside it, as <c>tamp.session.id</c>. That is what lets a server error link to the exact replay.
/// </summary>
/// <remarks>
/// The ambient value flows with the request's async context. A long-lived request flows it to everything that runs
/// inside it: a Blazor Server circuit's connection request, for instance, carries the cookie the browser module set
/// before Blazor started, so work done in the circuit's async flow inherits that session too.
/// </remarks>
internal static class SessionCorrelation
{
    private static readonly AsyncLocal<string?> Ambient = new();

    /// <summary>The session id of the request in progress, or null.</summary>
    public static string? Current => Ambient.Value;

    /// <summary>
    /// The request's session id: the header first (it is set explicitly by the code that made the call), then the
    /// cookie. A value that is not a well-formed session id is ignored.
    /// </summary>
    public static string? FromRequest(HttpRequest request)
    {
        var header = request.Headers[SessionCorrelationNames.Header].ToString().Trim();
        if (SessionCorrelationNames.IsValid(header))
            return header;
        var cookie = request.Cookies[SessionCorrelationNames.Cookie]?.Trim();
        return SessionCorrelationNames.IsValid(cookie) ? cookie : null;
    }

    /// <summary>Makes <paramref name="sessionId"/> the ambient session until the returned scope is disposed.</summary>
    public static IDisposable Enter(string? sessionId)
    {
        var previous = Ambient.Value;
        Ambient.Value = sessionId;
        return new Restore(previous);
    }

    private sealed class Restore(string? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}

/// <summary>Installs <see cref="SessionCorrelationMiddleware"/> as an outer middleware, with no application code.</summary>
internal sealed class SessionCorrelationStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseMiddleware<SessionCorrelationMiddleware>();
        next(app);
    };
}

/// <summary>Stamps the request span and sets the ambient session for the rest of the pipeline.</summary>
internal sealed class SessionCorrelationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var sessionId = SessionCorrelation.FromRequest(context.Request);
        if (sessionId is null)
        {
            await next(context);
            return;
        }

        // The request span started before this middleware ran, so the span processor did not see the session.
        (context.Features.Get<IHttpActivityFeature>()?.Activity ?? Activity.Current)
            ?.SetTag(SessionCorrelationNames.Attribute, sessionId);
        using (SessionCorrelation.Enter(sessionId))
            await next(context);
    }
}

/// <summary>Stamps the ambient session on each span that starts inside a correlated request.</summary>
internal sealed class SessionIdSpanProcessor : BaseProcessor<Activity>
{
    public override void OnStart(Activity data)
    {
        if (SessionCorrelation.Current is { } sessionId && data.GetTagItem(SessionCorrelationNames.Attribute) is null)
            data.SetTag(SessionCorrelationNames.Attribute, sessionId);
    }
}

/// <summary>
/// Adds the ambient session to each log record written inside a correlated request. Registered ahead of the
/// adopter's processors and the exporter, so a scrubber added with <c>ConfigureLogging</c> sees it too.
/// </summary>
internal sealed class SessionIdLogProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        if (SessionCorrelation.Current is not { } sessionId)
            return;

        var existing = data.Attributes;
        if (existing is not null)
        {
            foreach (var kv in existing)
            {
                if (kv.Key == SessionCorrelationNames.Attribute)
                    return;
            }
        }

        var attributes = new List<KeyValuePair<string, object?>>((existing?.Count ?? 0) + 1);
        if (existing is not null)
            attributes.AddRange(existing);
        attributes.Add(new(SessionCorrelationNames.Attribute, sessionId));
        data.Attributes = attributes;
    }
}
