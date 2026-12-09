using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The machine-identity mapping (ADR 0019, TOBS-71) and the claim rules that pick a machine out of a token. The
/// parser fails closed: anything ambiguous refuses to start rather than admitting more than was written.
/// </summary>
public sealed class SymbolUploadClientsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" ; ;")]
    public void Unset_or_empty_maps_nobody(string? spec)
    {
        var clients = SymbolUploadClients.Parse(spec, "tamp-observer");

        Assert.Same(SymbolUploadClients.None, clients);
        Assert.Empty(clients.ClientIds);
        Assert.False(clients.IsMapped("observer-ci"));
    }

    [Fact]
    public void Parses_several_clients_each_with_its_own_projects()
    {
        var clients = SymbolUploadClients.Parse(" ci-a = web , admin-ui ; ci-b=web ;", "tamp-observer");

        Assert.Equal(["ci-a", "ci-b"], clients.ClientIds.Order());
        Assert.True(clients.Allows("ci-a", "web"));
        Assert.True(clients.Allows("ci-a", "admin-ui"));
        Assert.True(clients.Allows("ci-b", "web"));
        Assert.False(clients.Allows("ci-b", "admin-ui"));
    }

    [Fact]
    public void Matching_is_exact_and_case_sensitive()
    {
        var clients = SymbolUploadClients.Parse("ci-a=web", null);

        Assert.False(clients.IsMapped("CI-A"));
        Assert.False(clients.Allows("ci-a", "Web"));
        Assert.False(clients.Allows("ci-a", "web2"));
    }

    [Theory]
    [InlineData(null, "web")]
    [InlineData("", "web")]
    [InlineData("ci-a", null)]
    [InlineData("ci-a", "")]
    [InlineData("unmapped", "web")]
    public void Missing_or_unmapped_inputs_are_refused(string? clientId, string? projectKey)
    {
        var clients = SymbolUploadClients.Parse("ci-a=web", null);

        Assert.False(clients.Allows(clientId, projectKey));
    }

    [Theory]
    [InlineData("ci-a")]                    // no '='
    [InlineData("=web")]                    // no client id
    [InlineData(" =web")]                   // blank client id
    [InlineData("ci-a=")]                   // no projects
    [InlineData("ci-a= , ")]                // only blank projects
    [InlineData("ci-a=*")]                  // wildcard
    [InlineData("ci-a=web-*")]              // partial wildcard
    [InlineData("ci-a=web;ci-a=admin-ui")]  // repeated client
    [InlineData("tamp-observer=web")]       // the interactive SPA client
    public void Malformed_or_unsafe_mappings_fail_startup(string spec)
    {
        Assert.Throws<FormatException>(() => SymbolUploadClients.Parse(spec, "tamp-observer"));
    }

    [Fact]
    public void Email_always_means_human()
    {
        var user = Principal(("email", "someone@example.test"), ("azp", "ci-a"));

        Assert.Null(user.MachineClientId());
    }

    [Fact]
    public void Mapped_email_claim_type_also_means_human()
    {
        var user = Principal((ClaimTypes.Email, "someone@example.test"), ("client_id", "ci-a"));

        Assert.Null(user.MachineClientId());
    }

    [Fact]
    public void Authorized_party_wins_over_the_other_client_id_claims()
    {
        var user = Principal(("appid", "c"), ("client_id", "b"), ("azp", "a"));

        Assert.Equal("a", user.MachineClientId());
    }

    [Fact]
    public void Unauthenticated_principal_is_never_a_machine()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("azp", "ci-a")])); // no auth type

        Assert.Null(user.MachineClientId());
    }

    [Fact]
    public async Task Admission_accepts_an_endpoint_resource_as_well_as_an_http_context()
    {
        var marked = new Endpoint(_ => Task.CompletedTask,
            new EndpointMetadataCollection(SymbolUploadClientEndpointMetadata.Instance), "upload");
        var unmarked = new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "other");
        var handler = Handler(new FakeAllowedIdentityStore(allow: false), SymbolUploadClients.Parse("ci-a=web", null));
        var machine = Principal(("azp", "ci-a"));

        Assert.True(await Admits(handler, machine, marked));
        Assert.False(await Admits(handler, machine, unmarked));
        Assert.False(await Admits(handler, machine, resource: null));
        Assert.False(await Admits(handler, Principal(("azp", "ci-b")), marked));
    }

    [Fact]
    public async Task Admission_for_humans_is_still_the_email_allowlist()
    {
        var marked = new Endpoint(_ => Task.CompletedTask,
            new EndpointMetadataCollection(SymbolUploadClientEndpointMetadata.Instance), "upload");
        var clients = SymbolUploadClients.Parse("ci-a=web", null);
        var human = Principal(("email", "someone@example.test"), ("email_verified", "true"), ("azp", "ci-a"));

        Assert.True(await Admits(Handler(new FakeAllowedIdentityStore(allow: true), clients), human, marked));
        Assert.False(await Admits(Handler(new FakeAllowedIdentityStore(allow: false), clients), human, marked));
    }

    [Fact]
    public async Task Upload_check_refuses_an_unmapped_machine_even_if_admission_were_bypassed()
    {
        // Defence in depth: the endpoint's own check does not rely on the admission handler having run.
        var targets = new FakeSymbolUploadTargets();
        var project = Guid.NewGuid();
        targets.Projects[project] = "web";
        var clients = SymbolUploadClients.Parse("ci-a=web", null);
        var allowlist = new FakeAllowedIdentityStore(allow: true);

        var unmapped = new DefaultHttpContext { User = Principal(("azp", "ci-b")) };
        var mapped = new DefaultHttpContext { User = Principal(("azp", "ci-a")) };

        Assert.NotNull(await HttpAuthorization.RequireSymbolUploadAsync(unmapped, allowlist, clients, targets, project));
        Assert.Null(await HttpAuthorization.RequireSymbolUploadAsync(mapped, allowlist, clients, targets, project));
        Assert.NotNull(await HttpAuthorization.RequireSymbolUploadAsync(mapped, allowlist, clients, targets, Guid.NewGuid()));
    }

    private static AllowlistedHandler Handler(IAllowedIdentityStore allowlist, SymbolUploadClients clients) =>
        new(allowlist, clients, EmailVerification.Required, NullLogger<AllowlistedHandler>.Instance);

    private static async Task<bool> Admits(AllowlistedHandler handler, ClaimsPrincipal user, object? resource)
    {
        var requirement = new AllowlistedRequirement();
        var context = new AuthorizationHandlerContext([requirement], user, resource);
        await handler.HandleAsync(context);
        return context.HasSucceeded;
    }

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "Bearer"));
}
