using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// Issues real signed JWTs that the API's own JwtBearer scheme validates (ADR 0013, ADR 0019). Unlike the
/// header-driven <see cref="TestAuthHandler"/>, nothing in the authentication path is swapped out: only the
/// IdP's discovery is replaced by a fixed issuer, audience and signing key, so a token with the wrong audience,
/// issuer or key is refused exactly as in production.
/// </summary>
public static class TestTokens
{
    public const string Issuer = "https://idp.test.invalid";
    public const string Audience = "tamp-observer";

    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "test-signing-key" };
    private static readonly RsaSecurityKey OtherKey = new(RSA.Create(2048)) { KeyId = "test-signing-key" };

    public static SecurityKey SigningKey => Key;

    /// <summary>A client-credentials token as Dex mints it with a cross-client audience: no email, the API in
    /// <c>aud</c>, the CI client in <c>azp</c>.</summary>
    public static string Machine(string clientId, string clientIdClaim = "azp", string audience = Audience,
        string issuer = Issuer, bool wrongKey = false, bool expired = false) =>
        Create(new Dictionary<string, object>
        {
            ["sub"] = $"opaque-{clientId}",
            ["aud"] = new[] { audience, clientId },
            [clientIdClaim] = clientId,
        }, issuer, wrongKey, expired);

    /// <summary>A machine-shaped token with no client id claim at all.</summary>
    public static string MachineWithoutClientId() =>
        Create(new Dictionary<string, object> { ["sub"] = "opaque-anon", ["aud"] = Audience }, Issuer, false);

    /// <summary>A human login token, its email verified as Dex issues it (<c>email_verified</c> the JSON boolean
    /// true). <paramref name="azp"/> lets a test give a human the same authorized party as a mapped machine client,
    /// to prove that an email always selects the human path.</summary>
    public static string Human(string email, string? azp = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = $"human-{email}", ["aud"] = Audience, ["email"] = email, ["email_verified"] = true,
        };
        if (azp is not null)
        {
            claims["aud"] = new[] { Audience, azp };
            claims["azp"] = azp;
        }
        return Create(claims, Issuer, false);
    }

    /// <summary>A human login token with <c>email_verified</c> exactly as given (TOBS-129): a boolean, a string as
    /// some IdPs send it, or null to leave the claim out.</summary>
    public static string HumanWithEmailVerified(string email, object? emailVerified)
    {
        var claims = new Dictionary<string, object> { ["sub"] = $"human-{email}", ["aud"] = Audience, ["email"] = email };
        if (emailVerified is not null)
            claims["email_verified"] = emailVerified;
        return Create(claims, Issuer, false);
    }

    // An expired token is issued two hours ago and lapsed one hour ago, well past the default 5 minute clock skew.
    private static string Create(Dictionary<string, object> claims, string issuer, bool wrongKey, bool expired = false) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Claims = claims,
            IssuedAt = DateTime.UtcNow.AddHours(expired ? -2 : 0),
            NotBefore = DateTime.UtcNow.AddHours(expired ? -2 : 0).AddMinutes(-1),
            Expires = DateTime.UtcNow.AddMinutes(expired ? -60 : 10),
            SigningCredentials = new SigningCredentials(wrongKey ? OtherKey : Key, SecurityAlgorithms.RsaSha256),
        });

    public static void Bearer(this HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
}

/// <summary>Projects and releases the upload endpoint can see, without a database.</summary>
public sealed class FakeSymbolUploadTargets : ISymbolUploadTargets
{
    public Dictionary<Guid, string> Projects { get; } = [];
    public Dictionary<Guid, ServiceVersion> Versions { get; } = [];

    public ServiceVersion AddVersion(Guid projectId)
    {
        var v = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = projectId, ServiceId = Guid.NewGuid(), VersionString = "1.0.0" };
        Versions[v.Id] = v;
        return v;
    }

    public Task<string?> FindProjectKeyAsync(Guid projectId, CancellationToken ct = default) =>
        Task.FromResult(Projects.TryGetValue(projectId, out var key) ? key : null);

    public Task<ServiceVersion?> FindVersionAsync(Guid versionId, CancellationToken ct = default) =>
        Task.FromResult(Versions.TryGetValue(versionId, out var v) ? v : null);
}

/// <summary>Records what was saved, so a refused upload can be shown to have written nothing.</summary>
public sealed class RecordingSymbolArtifactStore : ISymbolArtifactStore
{
    public ConcurrentBag<SymbolArtifact> Saved { get; } = [];

    public Task<SymbolArtifact?> FindAsync(Guid projectId, Guid serviceId, Guid versionId, string generatedFile, CancellationToken ct = default) =>
        Task.FromResult<SymbolArtifact?>(null);

    public Task SaveAsync(SymbolArtifact artifact, CancellationToken ct = default)
    {
        Saved.Add(artifact);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SymbolArtifactInfo>> ListAsync(Guid projectId, Guid? versionId = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<SymbolArtifactInfo>>(Saved
            .Where(a => a.ProjectId == projectId && (versionId is null || a.VersionId == versionId))
            .Select(a => new SymbolArtifactInfo(a.Id, a.ServiceId, a.VersionId, a.GeneratedFile, a.Bytes, a.UploadedAtUtc, a.UploadedBy))
            .ToList());

    public Task<bool> DeleteAsync(Guid projectId, Guid serviceId, Guid versionId, string generatedFile, CancellationToken ct = default) =>
        Task.FromResult(false);
}

/// <summary>
/// Boots the real API pipeline with its real JwtBearer scheme (validating <see cref="TestTokens"/>) and the given
/// machine-identity mapping. The admission list admits any email with <paramref name="humanRole"/>, or nobody.
/// <paramref name="settings"/> are extra configuration values, applied as the host boots. <paramref name="instance"/>
/// is the stored enforcement posture the startup checks read (TOBS-226); null leaves the real Marten source.
/// </summary>
public sealed class JwtApiFactory(
    SymbolUploadClients uploadClients,
    FakeSymbolUploadTargets targets,
    RecordingSymbolArtifactStore artifacts,
    bool humansAllowlisted = true,
    Role humanRole = Role.Editor,
    int? maxUploadMb = null,
    IReadOnlyDictionary<string, string>? settings = null,
    InstanceSettings? instance = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        // No background database work (TOBS-131): the fast lane must never reach a real Postgres.
        builder.UseSetting(HealthWatchSettings.EnabledKey, "0");
        builder.UseSetting(ObserverSchemaStartup.EnabledKey, "0");
        builder.UseSetting(ReplayRetentionSettings.EnabledKey, "0");
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            builder.UseSetting(key, value);
        if (maxUploadMb is { } mb)
            builder.UseSetting(SymbolLimits.MaxUploadKey, mb.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
            {
                o.Authority = null;
                o.Audience = TestTokens.Audience;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = TestTokens.Issuer,
                    ValidAudience = TestTokens.Audience,
                    IssuerSigningKey = TestTokens.SigningKey,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                };
            });

            services.AddSingleton(uploadClients);
            services.AddSingleton<ISymbolUploadTargets>(targets);
            services.AddSingleton<ISymbolArtifactStore>(artifacts);
            services.AddSingleton<IObservabilityStore>(new FakeObservabilityStore());
            services.AddSingleton<IAllowedIdentityStore>(new FakeAllowedIdentityStore(humansAllowlisted, humanRole));
            services.AddSingleton<IIssueStore>(new FakeIssueStore());
            services.AddSingleton<IProjectDirectory>(new FakeProjectDirectory());
            services.AddSingleton<Marten.IDocumentStore>(_ => Storage.Postgres.ObserverStore.For(ApiFactory.UnreachableDb));
            if (instance is not null)
                services.AddSingleton<IInstanceSettingsSource>(new StartupConfigTests.FixedInstanceSettings(instance));
        });
    }
}
