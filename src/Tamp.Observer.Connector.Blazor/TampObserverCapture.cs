using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace Tamp.Observer.Connector.Blazor;

/// <summary>
/// Starts the tamp-observer browser capture (session replay, browser errors, session-id correlation) in any render
/// mode. Place it once:
/// <list type="bullet">
/// <item>Blazor Web App (Interactive Server, Interactive WebAssembly, Auto, static SSR): in the <c>&lt;head&gt;</c> of
/// <c>App.razor</c>. It renders the connector's config into the page, and the package's JS initializer starts capture
/// from it before Blazor starts, so the session cookie is already set when the circuit connects.</item>
/// <item>Standalone Blazor WebAssembly: in <c>App.razor</c> (or the main layout). There is no prerendered page, so it
/// starts capture through JS interop after its first render.</item>
/// </list>
/// With the connector unconfigured (or not registered) it renders nothing and starts nothing.
/// </summary>
public sealed class TampObserverCapture : ComponentBase
{
    /// <summary>The id of the config element the JS initializer reads (CONFIG_ELEMENT_ID in blazor.ts).</summary>
    internal const string ConfigElementId = "tamp-observer-config";

    /// <summary>The package's browser module, as an app serves it.</summary>
    internal const string ModulePath = "./_content/Tamp.Observer.Connector.Blazor/Tamp.Observer.Connector.Blazor.lib.module.js";

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private BlazorConnectorSettings? Settings => Services.GetService<BlazorConnectorSettings>();

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (Settings is not { Enabled: true } settings)
            return;

        // Markup, not text: a <script> element's content is raw text the browser never entity-decodes, so encoded
        // quotes would not parse as JSON. The JSON escapes '<', '>' and '&', so it cannot break out of the element.
        builder.AddMarkupContent(0,
            $"<script type=\"application/json\" id=\"{ConfigElementId}\">{settings.ClientJson()}</script>");
    }

    protected override Task OnAfterRenderAsync(bool firstRender) =>
        firstRender && Services.GetService<IJSRuntime>() is { } js ? StartAsync(js) : Task.CompletedTask;

    /// <summary>
    /// Starts capture through the browser module. Idempotent in the browser: when the JS initializer already started
    /// it from the rendered config, this returns the running session. Never throws.
    /// </summary>
    internal async Task StartAsync(IJSRuntime js)
    {
        if (Settings is not { Enabled: true, Client: { } client })
            return;

        try
        {
            var module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
            try
            {
                var sessionId = await module.InvokeAsync<string?>("start", client);
                Services.GetService<TampObserverSession>()?.Remember(sessionId);
            }
            finally
            {
                await module.DisposeAsync();
            }
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException)
        {
            // Capture is best effort: the module failed to load, or the circuit went away. The app is unaffected.
        }
    }
}
