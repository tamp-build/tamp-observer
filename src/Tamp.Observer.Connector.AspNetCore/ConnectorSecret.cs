using System.Diagnostics;

namespace Tamp.Observer.Connector.AspNetCore;

/// <summary>
/// A sensitive connector value (an exporter header such as <c>Authorization</c>). <see cref="ToString"/> never
/// returns the value, so a secret that reaches a log line, an exception message, string interpolation or a
/// debugger display shows as <c>[redacted]</c>. The raw value is read only where the connector hands it to the
/// OTLP exporter.
/// </summary>
/// <remarks>
/// This mirrors the redaction contract of Tamp.Core's <c>Secret</c> without taking a runtime dependency on the
/// tamp build framework: Tamp.Core also ships the tamp build analyzers, which would flow into every adopting
/// application's build through this package.
/// </remarks>
[DebuggerDisplay("[redacted]")]
public sealed class ConnectorSecret
{
    private const string Redacted = "[redacted]";

    private readonly string _value;

    /// <summary>Wraps <paramref name="value"/>. It must be non-empty.</summary>
    public ConnectorSecret(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        _value = value;
    }

    /// <summary>The raw value. Internal on purpose: only the exporter wiring may read it.</summary>
    internal string Reveal() => _value;

    /// <summary>Always the redacted form, never the value.</summary>
    public override string ToString() => Redacted;
}
