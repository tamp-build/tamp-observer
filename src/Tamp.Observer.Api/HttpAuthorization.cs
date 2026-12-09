using System.Security.Claims;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>
/// Capability checks at the HTTP boundary (ADR 0013). A valid OIDC token proves identity; the pre-registered
/// identity's role (from the admission list) is the source of truth for what it may do. The admission policy
/// (<see cref="AllowlistedHandler"/>) has already confirmed the caller is admitted before any of this runs; this
/// adds the per-capability check and maps allow/deny to 200/403. Audit later becomes "emit from here".
///
/// Roles are instance-scoped in this MVP; per-resource (project/environment) grants are future work layered on
/// the same seam. The richer RoleAssignment model exists in the domain for that.
/// </summary>
public static class HttpAuthorization
{
    public static string? SubjectId(this ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier) ?? user.FindFirstValue("sub");

    public static string? Email(this ClaimsPrincipal user) =>
        user.FindFirstValue("email") ?? user.FindFirstValue(ClaimTypes.Email);

    /// <summary>
    /// The OIDC client id of a machine (client-credentials) identity, or null for anything else (ADR 0019).
    /// A principal that carries an email is always a human and never a machine, whatever else its token holds.
    /// The client id comes from the authorized-party claim: <c>azp</c> (Dex with a cross-client audience,
    /// Keycloak, Entra v2), else <c>client_id</c> (RFC 9068 access tokens), else <c>appid</c> (Entra v1). The
    /// audience is never used: it names this API, not the caller.
    /// </summary>
    public static string? MachineClientId(this ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true || !string.IsNullOrEmpty(user.Email()))
            return null;
        foreach (var type in MachineClientIdClaims)
        {
            var value = user.FindFirstValue(type);
            if (!string.IsNullOrEmpty(value))
                return value;
        }
        return null;
    }

    private static readonly string[] MachineClientIdClaims = ["azp", "client_id", "appid"];

    /// <summary>The caller's role and capability set, resolved from the admission list by email.</summary>
    public static async Task<(Role? Role, IReadOnlySet<Capability> Capabilities)> AccessAsync(
        HttpContext http, IAllowedIdentityStore allowlist, CancellationToken ct = default)
    {
        var email = http.User.Email();
        if (string.IsNullOrEmpty(email))
            return (null, new HashSet<Capability>());
        var identity = await allowlist.FindAsync(email, ct);
        return identity is null
            ? (null, new HashSet<Capability>())
            : (identity.Role, new HashSet<Capability>(Roles.Capabilities(identity.Role)));
    }

    /// <summary>Null when the caller has <paramref name="capability"/>; a 403 result otherwise.</summary>
    public static async Task<IResult?> RequireAsync(
        HttpContext http, IAllowedIdentityStore allowlist, Capability capability, CancellationToken ct = default)
    {
        var (_, capabilities) = await AccessAsync(http, allowlist, ct);
        return capabilities.Contains(capability)
            ? null
            : Forbidden();
    }

    /// <summary>
    /// The source-map upload check (ADR 0017 + ADR 0019). A human keeps the unchanged Editor check
    /// (<see cref="Capability.EditCapturePolicy"/>). A machine identity may upload only to a project whose key its
    /// client id is mapped to in <paramref name="uploadClients"/>; an unknown project is a 403 for a machine (not a
    /// 404), so a CI client cannot probe for projects outside its scope. Null when allowed; a 403 otherwise.
    /// </summary>
    public static async Task<IResult?> RequireSymbolUploadAsync(
        HttpContext http, IAllowedIdentityStore allowlist, SymbolUploadClients uploadClients,
        ISymbolUploadTargets targets, Guid projectId, CancellationToken ct = default)
    {
        var clientId = http.User.MachineClientId();
        if (clientId is null)
            return await RequireAsync(http, allowlist, Capability.EditCapturePolicy, ct);

        if (!uploadClients.IsMapped(clientId))
            return Forbidden();
        var projectKey = await targets.FindProjectKeyAsync(projectId, ct);
        return uploadClients.Allows(clientId, projectKey) ? null : Forbidden();
    }

    private static IResult Forbidden() =>
        Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden");
}
