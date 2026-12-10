namespace Tamp.Observer.Connector.Blazor;

/// <summary>
/// Configuration for the Blazor connector (TOBS-22): where the browser sends session replay and errors (the
/// tamp-observer session front door, ADR 0009 / 0010) and the identity it states. Every value left unset falls back to
/// the environment (see each property); a value set here always wins. With no project key or no ingest endpoint after
/// that fallback, the connector is off: nothing is rendered into the page and nothing runs in the browser.
/// </summary>
public sealed class TampObserverBlazorOptions
{
    /// <summary>
    /// The project key the session front door authenticates (<c>tamp.project.key</c>). Falls back to
    /// <c>tamp.project.key</c> in <c>OTEL_RESOURCE_ATTRIBUTES</c>, so a server that already configures the ASP.NET Core
    /// connector from the environment shares it. Without one the connector is off.
    /// </summary>
    /// <remarks>The project key travels to the browser by design (the front door is keyed on it); it is not a secret.</remarks>
    public string? ProjectKey { get; set; }

    /// <summary>
    /// Base URL of the tamp-observer API that serves the session front door (<c>/ingest/replay</c> and
    /// <c>/ingest/client</c>). It must be on the app's own origin: a path such as <c>/observer</c> that a reverse
    /// proxy forwards to the API, or an absolute http(s) URL with the app's scheme, host and port. The API does not
    /// answer CORS, so a cross-origin endpoint is blocked by the browser. Falls back to
    /// <c>TAMP_OBSERVER_INGEST_ENDPOINT</c>. Without one the connector is off.
    /// </summary>
    public string? IngestEndpoint { get; set; }

    /// <summary>
    /// The service the browser's errors are filed under (<c>service.name</c>). Falls back to <c>OTEL_SERVICE_NAME</c>,
    /// then <c>service.name</c> in <c>OTEL_RESOURCE_ATTRIBUTES</c>, the same chain as the ASP.NET Core connector, so by
    /// default browser and server errors share the app's service. The observer only accepts a service the project
    /// already has (the browser's project key is public, so it can attribute errors but never create a service): a
    /// separate name such as <c>shop-web</c> works only once something on the server side reports under it. Without an
    /// accepted one the observer files the errors under its own default web service. Letters, digits and
    /// <c>. _ - / : @</c>, up to 128 characters; the observer ignores anything else.
    /// </summary>
    public string? ServiceName { get; set; }

    /// <summary>The app version stated on each session, and on each browser error when the service already has that
    /// version (<c>service.version</c>). Falls back to <c>service.version</c> in <c>OTEL_RESOURCE_ATTRIBUTES</c>.</summary>
    public string? ServiceVersion { get; set; }

    /// <summary>
    /// The deployment environment stated on each session, and on each browser error when the project already has it
    /// (<c>deployment.environment</c>). Falls back to
    /// <c>deployment.environment</c> (or <c>deployment.environment.name</c>) in <c>OTEL_RESOURCE_ATTRIBUTES</c>.
    /// </summary>
    public string? DeploymentEnvironment { get; set; }

    /// <summary>
    /// Record a session replay (rrweb, masked in the browser at <see cref="MaskingLevel"/>). On by default. The replay
    /// is buffered in the browser's memory and sent only when tamp-observer triggers the session and the app consents
    /// (ADR 0011, see <see cref="ReplayConsent"/>); until then nothing leaves the browser.
    /// </summary>
    public bool CaptureReplay { get; set; } = true;

    /// <summary>
    /// How the app consents to sending a triggered session's replay (ADR 0011 section 4). Default
    /// <see cref="ReplayConsentMode.Callback"/>: the browser asks the handler the app registers with
    /// <c>TampObserver.onRecordingRequested</c>, and with no handler registered nothing is ever sent.
    /// <see cref="ReplayConsentMode.PreApproved"/> is the app's policy saying yes to every triggered session, for apps
    /// where consent is given by employment or policy.
    /// </summary>
    public ReplayConsentMode ReplayConsent { get; set; } = ReplayConsentMode.Callback;

    /// <summary>
    /// How much of the page the replay masks in the browser, before anything is sent (ADR 0010 section 5). Default
    /// <see cref="ReplayMaskingLevel.Default"/>. This is a minimum the app asks for, never a ceiling: before it records,
    /// the browser asks the observer for the project's floor and records at whichever is stricter, so a project whose
    /// enforcement mode refuses sub-strict masking is always recorded at <see cref="ReplayMaskingLevel.Strict"/>.
    /// </summary>
    public ReplayMaskingLevel MaskingLevel { get; set; } = ReplayMaskingLevel.Default;

    /// <summary>
    /// Capture browser errors (uncaught script errors, failed resource loads, unhandled promise rejections) and, in
    /// WebAssembly, .NET exceptions logged at Error or above. On by default.
    /// </summary>
    public bool CaptureErrors { get; set; } = true;
}

/// <summary>How the app gives its consent to sending a replay the server triggered (ADR 0011 section 4). The connector
/// never renders a consent prompt: the app asks in its own UI, or consents by policy.</summary>
public enum ReplayConsentMode
{
    /// <summary>Ask the app's handler (<c>TampObserver.onRecordingRequested</c> in the browser), which calls
    /// <c>approve()</c> or <c>deny()</c>. With no handler, nothing is sent.</summary>
    Callback = 0,

    /// <summary>The app's policy consents to every triggered session; no handler is asked.</summary>
    PreApproved = 1,
}

/// <summary>
/// The replay masking levels (ADR 0010 section 5), weakest first. Every level masks input values. The class hooks
/// (<c>tamp-mask</c>, <c>tamp-block</c>, <c>tamp-ignore</c>) work at every level.
/// </summary>
public enum ReplayMaskingLevel
{
    /// <summary>Input values are masked; page text and images are recorded as they are.</summary>
    Inputs = 0,

    /// <summary>Input values are masked, and page text is scrubbed of pattern-matched PII (emails, long numbers,
    /// tokens, secret-shaped values). Best effort: patterns miss names and anything that is not text.</summary>
    Default = 1,

    /// <summary>All page text is masked, character by character, and images, video, canvas and SVG are replaced by
    /// placeholders. The only hard guarantee; enforced by the observer for any project under enforcement.</summary>
    Strict = 2,
}
