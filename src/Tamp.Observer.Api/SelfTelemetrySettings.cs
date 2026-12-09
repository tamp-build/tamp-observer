namespace Tamp.Observer.Api;

/// <summary>
/// The names the API's own telemetry reports under (ADR 0018, TOBS-21): the project key and the deployment
/// environment, from <c>OBSERVER_SELF_PROJECT</c> and <c>OBSERVER_SELF_ENV</c>. An empty or whitespace value counts
/// as unset and takes the default (TOBS-184): compose passes a declared but unset variable as an empty string, and
/// an empty project key or environment would otherwise reach the SPA and every self-telemetry record.
/// </summary>
public sealed record SelfTelemetrySettings(string Project, string Environment)
{
    /// <summary>The project key used when <c>OBSERVER_SELF_PROJECT</c> has no value.</summary>
    public const string DefaultProject = "tamp-observer";

    /// <summary>The deployment environment used when <c>OBSERVER_SELF_ENV</c> has no value.</summary>
    public const string DefaultEnvironment = "dev";

    /// <summary>The settings from <paramref name="read"/> (a variable name to its value, null when absent).</summary>
    public static SelfTelemetrySettings From(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        return new(
            OrDefault(read("OBSERVER_SELF_PROJECT"), DefaultProject),
            OrDefault(read("OBSERVER_SELF_ENV"), DefaultEnvironment));
    }

    private static string OrDefault(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
