namespace Tamp.Observer.Connector.Blazor;

/// <summary>
/// Adds the browser session id to each outgoing request in the <c>X-Tamp-Session-Id</c> header (ADR 0010 section 4),
/// so the API that serves the request stamps <c>tamp.session.id</c> on its span and a server error links to the
/// replay. Register it on an <c>HttpClient</c> with <see cref="TampObserverBlazorServiceCollectionExtensions.AddTampObserverSession"/>.
/// </summary>
/// <remarks>
/// Meant for WebAssembly, where the <c>HttpClient</c> runs in the browser. A same-origin call already carries the
/// session cookie, so the header matters most for an API on another origin; that API must allow the header in its
/// CORS policy. A request that already has the header keeps it, and with no session id nothing is added.
/// </remarks>
public sealed class TampObserverSessionHandler(TampObserverSession session) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Headers.Contains(SessionCorrelationNames.Header)
            && await session.GetSessionIdAsync(cancellationToken) is { } sessionId)
        {
            request.Headers.TryAddWithoutValidation(SessionCorrelationNames.Header, sessionId);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
