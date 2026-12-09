using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Tamp.Observer.Api;

/// <summary>
/// The operator-configured mapping from an IdP machine identity (an OIDC client-credentials client id) to the one
/// permission a machine can hold: uploading source maps to the listed projects (ADR 0019, TOBS-71). There is no
/// wildcard and no other permission. Machine identities carry no email, so they can never match the human
/// admission list; this mapping is the only way one is admitted at all, and only on endpoints that opt in with
/// <see cref="SymbolUploadClientEndpoints.AllowSymbolUploadClients"/>.
///
/// Configured from <c>OBSERVER_SYMBOL_UPLOAD_CLIENTS</c>: entries separated by <c>;</c>, each
/// <c>clientId=projectKey[,projectKey...]</c>. Unset or empty means no machine identity is admitted anywhere.
/// A malformed value fails startup rather than being half-applied.
/// </summary>
public sealed class SymbolUploadClients
{
    public const string EnvVar = "OBSERVER_SYMBOL_UPLOAD_CLIENTS";

    private readonly Dictionary<string, HashSet<string>> _projectsByClient;

    private SymbolUploadClients(Dictionary<string, HashSet<string>> projectsByClient) =>
        _projectsByClient = projectsByClient;

    /// <summary>No machine identity is mapped: every machine token is refused (the default).</summary>
    public static SymbolUploadClients None { get; } = new(new Dictionary<string, HashSet<string>>(StringComparer.Ordinal));

    /// <summary>The mapped client ids.</summary>
    public IReadOnlyCollection<string> ClientIds => _projectsByClient.Keys;

    /// <summary>Whether <paramref name="clientId"/> is mapped to any project at all.</summary>
    public bool IsMapped(string? clientId) =>
        !string.IsNullOrEmpty(clientId) && _projectsByClient.ContainsKey(clientId);

    /// <summary>Whether <paramref name="clientId"/> may upload source maps to the project with this key.</summary>
    public bool Allows(string? clientId, string? projectKey) =>
        !string.IsNullOrEmpty(clientId)
        && !string.IsNullOrEmpty(projectKey)
        && _projectsByClient.TryGetValue(clientId, out var projects)
        && projects.Contains(projectKey);

    /// <summary>
    /// Parse the mapping. <paramref name="interactiveClientId"/> is the SPA's own OIDC client id: human logins
    /// are minted for it, so mapping it would let any IdP user who can drop the email claim act as a machine.
    /// It is refused outright. Client ids and project keys are matched exactly (ordinal), as the IdP and the
    /// ingestion path do.
    /// </summary>
    /// <exception cref="FormatException">The value is malformed, repeats a client, has an empty project list,
    /// uses a wildcard, or maps the interactive client.</exception>
    public static SymbolUploadClients Parse(string? spec, string? interactiveClientId)
    {
        if (string.IsNullOrWhiteSpace(spec))
            return None;

        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var rawEntry in spec.Split(';'))
        {
            var entry = rawEntry.Trim();
            if (entry.Length == 0)
                continue;

            var eq = entry.IndexOf('=');
            if (eq <= 0)
                throw new FormatException($"{EnvVar}: entry '{entry}' must be clientId=projectKey[,projectKey...].");

            // entry is trimmed and eq > 0, so the client id is never empty here.
            var clientId = entry[..eq].Trim();
            if (!string.IsNullOrEmpty(interactiveClientId) && string.Equals(clientId, interactiveClientId, StringComparison.Ordinal))
                throw new FormatException(
                    $"{EnvVar}: '{clientId}' is the interactive (SPA) client id; map a dedicated confidential CI client instead.");
            if (map.ContainsKey(clientId))
                throw new FormatException($"{EnvVar}: client '{clientId}' is listed more than once.");

            var projects = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rawKey in entry[(eq + 1)..].Split(','))
            {
                var key = rawKey.Trim();
                if (key.Length == 0)
                    continue;
                if (key.Contains('*'))
                    throw new FormatException($"{EnvVar}: client '{clientId}' uses a wildcard; list each project key explicitly.");
                projects.Add(key);
            }
            if (projects.Count == 0)
                throw new FormatException($"{EnvVar}: client '{clientId}' lists no projects.");

            map[clientId] = projects;
        }
        return map.Count == 0 ? None : new SymbolUploadClients(map);
    }
}

/// <summary>Endpoint metadata: this endpoint admits mapped symbol-upload machine identities (ADR 0019).</summary>
public sealed class SymbolUploadClientEndpointMetadata
{
    public static SymbolUploadClientEndpointMetadata Instance { get; } = new();

    private SymbolUploadClientEndpointMetadata() { }
}

public static class SymbolUploadClientEndpoints
{
    /// <summary>
    /// Opt this endpoint in to mapped machine identities. Every other endpoint keeps refusing them: the admission
    /// handler only admits a machine where this marker is present. Use only on source-map upload.
    /// </summary>
    public static TBuilder AllowSymbolUploadClients<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(SymbolUploadClientEndpointMetadata.Instance);

    /// <summary>Whether the endpoint for this request carries the opt-in marker.</summary>
    public static bool AdmitsSymbolUploadClients(Endpoint? endpoint) =>
        endpoint?.Metadata.GetMetadata<SymbolUploadClientEndpointMetadata>() is not null;
}
