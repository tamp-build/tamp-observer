using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Tamp.Observer.Connector.Blazor;

/// <summary>
/// The browser session id (ADR 0010 section 4) as .NET code sees it: the id the browser module is recording under,
/// read through JS interop. It is what <see cref="TampObserverSessionHandler"/> sends in the correlation header, and
/// an app can stamp it on anything of its own that should link to the replay.
/// </summary>
/// <remarks>
/// It answers only where JS interop does. In WebAssembly that is always (once capture has started). On the server it
/// is a circuit's own scope, during interactive rendering; outside one (prerendering, a background service, an
/// <c>IHttpClientFactory</c> handler scope) there is no browser to ask and it returns null. Server-side requests
/// are correlated from the session cookie instead, by the ASP.NET Core connector.
/// </remarks>
public sealed class TampObserverSession(IServiceProvider services)
{
    private const string SessionIdFunction = "TampObserver.sessionId";

    private string? _sessionId;

    /// <summary>The session id, or null when there is none (capture off or not started, or no browser to ask).</summary>
    public async ValueTask<string?> GetSessionIdAsync(CancellationToken cancellationToken = default)
    {
        if (_sessionId is not null)
            return _sessionId;

        var js = services.GetService<IJSRuntime>();
        if (js is null)
            return null;

        try
        {
            var id = js is IJSInProcessRuntime inProcess
                ? inProcess.Invoke<string?>(SessionIdFunction)
                : await js.InvokeAsync<string?>(SessionIdFunction, cancellationToken);
            // Kept once known: the browser module holds one id for the page's life.
            if (SessionCorrelationNames.IsValid(id))
                _sessionId = id;
            return _sessionId;
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException)
        {
            // No module on the page (the connector is off), no circuit yet, or the circuit is gone: no session.
            return null;
        }
    }

    /// <summary>Records the id the browser module reported when capture started, sparing the interop call.</summary>
    internal void Remember(string? sessionId)
    {
        if (SessionCorrelationNames.IsValid(sessionId))
            _sessionId = sessionId;
    }
}
