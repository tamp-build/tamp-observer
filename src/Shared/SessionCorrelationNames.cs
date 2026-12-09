namespace Tamp.Observer.Connector;

/// <summary>
/// The session-id correlation key (ADR 0010 section 4) as it travels: the browser mints an opaque id per session and
/// sends it in <see cref="Header"/> on calls it makes explicitly and in <see cref="Cookie"/> on every same-origin
/// request; the server stamps it on spans and logs as <see cref="Attribute"/>, which is what links a backend error to
/// the replay of the session that hit it. The browser module (frontend/src/lib/connector/session.ts) uses the same
/// three names.
/// </summary>
internal static class SessionCorrelationNames
{
    /// <summary>The span and log attribute the observer links to a replay by.</summary>
    internal const string Attribute = "tamp.session.id";

    /// <summary>The request header, the one the observer SPA also sends.</summary>
    internal const string Header = "X-Tamp-Session-Id";

    /// <summary>The cookie the browser module writes.</summary>
    internal const string Cookie = "tamp_session_id";

    /// <summary>Longest session id accepted; anything longer is not a session id this connector minted.</summary>
    internal const int MaxLength = 128;

    /// <summary>
    /// True for a usable session id: 8 to <see cref="MaxLength"/> characters of letters, digits, '.', '_' and '-'. A
    /// header or cookie is client input, so anything else is ignored rather than written into telemetry.
    /// </summary>
    internal static bool IsValid(string? value)
    {
        if (value is null || value.Length < 8 || value.Length > MaxLength)
            return false;
        foreach (var c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
                return false;
        }

        return true;
    }
}
