using Microsoft.AspNetCore.Authorization;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>
/// The admission gate (ADR 0013): a valid OIDC token proves who you are, but only a pre-registered email may in.
/// This is distinct from capability RBAC; it is the "no self-service accounts, no randos" fence. Applied to the
/// whole /api surface, so an authenticated-but-unregistered user gets 403 everywhere.
///
/// The one exception is a machine identity (ADR 0019, TOBS-71): a client-credentials token, which has no email,
/// is admitted only when its client id is in <see cref="SymbolUploadClients"/> AND the endpoint opted in with
/// <see cref="SymbolUploadClientEndpoints.AllowSymbolUploadClients"/>. The endpoint then checks the project scope.
/// </summary>
public sealed class AllowlistedRequirement : IAuthorizationRequirement;

public sealed class AllowlistedHandler(IAllowedIdentityStore allowlist, SymbolUploadClients uploadClients)
    : AuthorizationHandler<AllowlistedRequirement>
{
    public const string PolicyName = "Allowlisted";

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AllowlistedRequirement requirement)
    {
        // The IdP asserts the email; we decide admission. GitHub-via-Dex carries the GitHub email here.
        var email = context.User.Email();
        if (string.IsNullOrEmpty(email))
        {
            // No email: only a mapped machine identity on an opted-in endpoint gets past here; anything else -> 403.
            var endpoint = context.Resource switch
            {
                HttpContext http => http.GetEndpoint(),
                Endpoint e => e,
                _ => null,
            };
            if (SymbolUploadClientEndpoints.AdmitsSymbolUploadClients(endpoint)
                && uploadClients.IsMapped(context.User.MachineClientId()))
                context.Succeed(requirement);
            return;
        }

        var allowed = await allowlist.FindAsync(email);
        if (allowed is not null)
            context.Succeed(requirement);
    }
}
