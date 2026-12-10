using System.Text.Json;
using Microsoft.Extensions.Configuration;
using static Tamp.Observer.Connector.OtelEnvironment;

namespace Tamp.Observer.Connector.Blazor;

/// <summary>
/// The browser module's configuration as the page receives it (JSON, camelCase): the shape
/// <c>frontend/src/lib/connector/browser.ts</c> reads as <c>BrowserConfig</c>.
/// </summary>
internal sealed record BrowserClientConfig(
    string ProjectKey,
    string Endpoint,
    string? Environment,
    string? Version,
    bool Replay,
    bool Errors,
    string? ServiceName = null,
    string MaskingLevel = "default",
    string ReplayConsent = "callback");

/// <summary>
/// The Blazor connector configuration after the environment fallback (explicit option first, environment second).
/// <see cref="DisabledReason"/> is non-null when the connector must stay off (ADR 0018 section 5).
/// </summary>
internal sealed class BlazorConnectorSettings
{
    internal const string IngestEndpointKey = "TAMP_OBSERVER_INGEST_ENDPOINT";
    internal const string ServiceNameKey = "OTEL_SERVICE_NAME";

    // The web defaults (camelCase). The default encoder also escapes '<', '>' and '&', so the JSON is safe to place
    // inside a <script> element verbatim: it can never close the element or open another.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public BrowserClientConfig? Client { get; private init; }
    public string? DisabledReason { get; private init; }
    public bool CaptureErrors => Client?.Errors ?? false;

    public bool Enabled => DisabledReason is null;

    /// <summary>The client config as JSON, safe to embed in a page.</summary>
    public string ClientJson() => Client is null ? "" : JsonSerializer.Serialize(Client, Json);

    public static BlazorConnectorSettings Resolve(TampObserverBlazorOptions options, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);

        var resource = ParseKeyValueList(configuration[ResourceAttributesKey]);
        var projectKey = FirstNonBlank(options.ProjectKey, Get(resource, ProjectKeyAttribute));
        var endpointText = FirstNonBlank(options.IngestEndpoint, configuration[IngestEndpointKey]);

        if (projectKey is null)
            return Disabled($"no project key is configured (set ProjectKey or {ProjectKeyAttribute} in {ResourceAttributesKey})");
        if (endpointText is null)
            return Disabled($"no ingest endpoint is configured (set IngestEndpoint or {IngestEndpointKey})");

        return new BlazorConnectorSettings
        {
            Client = new BrowserClientConfig(
                projectKey,
                NormalizeEndpoint(endpointText),
                FirstNonBlank(options.DeploymentEnvironment, Get(resource, "deployment.environment"), Get(resource, "deployment.environment.name")),
                FirstNonBlank(options.ServiceVersion, Get(resource, "service.version")),
                options.CaptureReplay,
                options.CaptureErrors,
                FirstNonBlank(options.ServiceName, configuration[ServiceNameKey], Get(resource, "service.name")),
                MaskingLevelName(options.MaskingLevel),
                ReplayConsentName(options.ReplayConsent)),
        };
    }

    /// <summary>The consent mode as the browser module spells it. Only an explicit pre-approval is passed as one: a value
    /// outside the enum (a cast integer) asks the app's handler, so consent is never assumed.</summary>
    internal static string ReplayConsentName(ReplayConsentMode mode) =>
        mode == ReplayConsentMode.PreApproved ? "preapproved" : "callback";

    /// <summary>The level as the browser module and the front door spell it. A value outside the enum (a cast integer)
    /// fails closed to strict rather than to something weaker than the app asked for.</summary>
    internal static string MaskingLevelName(ReplayMaskingLevel level) => level switch
    {
        ReplayMaskingLevel.Inputs => "inputs",
        ReplayMaskingLevel.Default => "default",
        _ => "strict",
    };

    private static BlazorConnectorSettings Disabled(string reason) => new() { DisabledReason = reason };

    /// <summary>
    /// An absolute http(s) URL, or a path on the app's own origin ("/observer"), without a trailing slash; the root
    /// path becomes "" (this origin). Anything else is a configuration error, reported at startup.
    /// </summary>
    internal static string NormalizeEndpoint(string text)
    {
        if (text.StartsWith('/') && !text.StartsWith("//", StringComparison.Ordinal) && !text.Contains('?') && !text.Contains('#'))
            return text.TrimEnd('/');

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment)
            && string.IsNullOrEmpty(uri.UserInfo))
        {
            return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        }

        throw new InvalidOperationException(
            $"TampObserver Blazor connector: the ingest endpoint '{text}' is neither an absolute http(s) URL nor a path starting with '/'.");
    }
}
