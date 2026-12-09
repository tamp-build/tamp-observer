using System.Diagnostics;
using System.Net.Http.Headers;
using Tamp.Observer.Connector.AspNetCore;

namespace Tamp.Observer.Api;

/// <summary>
/// The OTLP ingest token (ADR 0020) the API presents to the collector on its own sends (TOBS-92): the
/// self-telemetry exporter and the browser-telemetry relay. Read from the same variable the collector reads,
/// <see cref="EnvVar"/>, so one Secret or <c>.env</c> entry serves both. Unset or blank means no header at all,
/// which is the unauthenticated floor unchanged.
/// </summary>
/// <remarks>
/// <see cref="ToString"/> never returns the token, so it cannot reach a log line by interpolation. The token is read
/// once at startup, as the collector reads its own: after a rotation, restart the API with the new current token
/// while the collector still accepts the old one as previous.
/// </remarks>
[DebuggerDisplay("{ToString(),nq}")]
public sealed class CollectorIngestToken
{
    /// <summary>The environment variable holding the current ingest token, shared with the collector.</summary>
    public const string EnvVar = "OBSERVER_OTLP_TOKEN";

    private readonly string? _token;

    private CollectorIngestToken(string? token) => _token = token;

    /// <summary>No token: nothing is sent.</summary>
    public static CollectorIngestToken None { get; } = new(null);

    /// <summary>A token from a raw value; null, empty or whitespace means <see cref="None"/>.</summary>
    public static CollectorIngestToken From(string? value) =>
        string.IsNullOrWhiteSpace(value) ? None : new CollectorIngestToken(value.Trim());

    /// <summary>The token from <see cref="EnvVar"/> in the process environment.</summary>
    public static CollectorIngestToken FromEnvironment() => From(Environment.GetEnvironmentVariable(EnvVar));

    /// <summary>True when a token is configured and the API's senders carry it.</summary>
    public bool IsSet => _token is not null;

    /// <summary>Sets the connector's <c>Authorization</c> to <c>Bearer &lt;token&gt;</c> for every exported signal.
    /// Leaves the options untouched when no token is configured.</summary>
    public void ApplyTo(TampObserverConnectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_token is not null)
            options.Authorization = new ConnectorSecret("Bearer " + _token);
    }

    /// <summary>Adds <c>Authorization: Bearer &lt;token&gt;</c> to one request to the collector. Leaves the request
    /// untouched when no token is configured.</summary>
    public void ApplyTo(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
    }

    /// <summary>Never the token: <c>[redacted]</c> when one is set, <c>(none)</c> otherwise.</summary>
    public override string ToString() => IsSet ? "[redacted]" : "(none)";
}
