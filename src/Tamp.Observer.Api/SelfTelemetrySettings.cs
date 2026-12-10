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

    /// <summary>The variable that pre-approves the observer UI's own replay (ADR 0011 section 4).</summary>
    public const string ReplayConsentKey = "OBSERVER_SELF_REPLAY_CONSENT";

    /// <summary>
    /// Whether the deployment pre-approves the observer UI's own session replay, from
    /// <c>OBSERVER_SELF_REPLAY_CONSENT</c>. The UI is its own host app, so this is the host's consent verdict given by
    /// policy (ADR 0011 section 4): <c>preapproved</c> lets the UI buffer its replay and upload it once the server
    /// triggers the session; <c>none</c>, unset or blank (the default) withholds consent, and the UI records nothing.
    /// Any other value is a configuration error, refused at startup rather than read as either answer.
    /// </summary>
    public static bool ReplayPreapproved(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var value = read(ReplayConsentKey)?.Trim();
        if (string.IsNullOrEmpty(value) || value.Equals("none", StringComparison.OrdinalIgnoreCase))
            return false;
        if (value.Equals("preapproved", StringComparison.OrdinalIgnoreCase))
            return true;
        throw new InvalidOperationException(
            $"{ReplayConsentKey} must be 'none' or 'preapproved'; '{value}' is neither.");
    }

    private static string OrDefault(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
