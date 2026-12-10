using System.Net;
using System.Security.Cryptography;
using Marten;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Playwright;
using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tamp.Observer.Browser.Tests;

/// <summary>
/// The real API on a real socket, for a real browser (TOBS-237): the API's own pipeline (Program.cs) on Kestrel, against
/// a throwaway Postgres (Testcontainers) and the filesystem replay blob store, serving the built SPA (frontend/dist) as
/// its web root, plus the fixture page under /fixture on the same origin, the way an embedder serves the replay front
/// door through its own origin (the connector README's supported setup). Only the IdP is replaced: JwtBearer validates
/// tokens this host signs, and the SPA is handed one the way oidc-client-ts stores a completed login. Headless Chromium
/// comes from Playwright; the ReplayBrowserCheck build target installs it.
/// </summary>
public sealed class BrowserHost : IAsyncLifetime
{
    public const string ViewerEmail = "viewer@browser.test";
    private const string Issuer = "https://idp.test.invalid";
    private const string Audience = "tamp-observer";

    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();
    private readonly RsaSecurityKey _signingKey = new(RSA.Create(2048)) { KeyId = "browser-check" };
    private Factory _factory = null!;

    /// <summary>Where the API stores replay chunks: the blobs the check searches.</summary>
    public string BlobDir { get; } = Path.Combine(Path.GetTempPath(), "tobs-browser-" + Guid.NewGuid().ToString("N"));

    /// <summary>The API's address, http://127.0.0.1:port.</summary>
    public Uri BaseAddress { get; private set; } = null!;

    public IServiceProvider Services => _factory.Services;

    public IPlaywright Playwright { get; private set; } = null!;
    public IBrowser Browser { get; private set; } = null!;

    /// <summary>Where the check writes what it found (marker tables, screenshots): artifacts/replay-browser-check.</summary>
    public static string ReportDir => Path.Combine(RepoPaths.Root, "artifacts", "replay-browser-check");

    public async Task InitializeAsync()
    {
        var spa = Path.Combine(RepoPaths.Root, "frontend", "dist");
        if (!File.Exists(Path.Combine(spa, "index.html")))
            throw new InvalidOperationException($"No built SPA at {spa}: run the FrontendBuild target first (ReplayBrowserCheck depends on it).");
        if (!File.Exists(RepoPaths.RecorderBundle))
            throw new InvalidOperationException($"No recorder bundle at {RepoPaths.RecorderBundle}.");
        Directory.CreateDirectory(ReportDir);

        await _postgres.StartAsync();
        // The API reads its floor config from environment variables as it boots (Program.cs). This project runs alone in
        // its own process, so they are simply set for it.
        Environment.SetEnvironmentVariable("OBSERVER_DB", TestPostgres.ConnectionString(_postgres));
        Environment.SetEnvironmentVariable("OBSERVER_REPLAY_BLOB", BlobDir);

        _factory = new Factory(spa, _signingKey);
        _factory.UseKestrel(k => k.Listen(IPAddress.Loopback, 0));
        _factory.StartServer();
        var address = _factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!
            .Addresses.First();
        BaseAddress = new Uri(address.Replace("[::]", "127.0.0.1", StringComparison.Ordinal));

        await Services.GetRequiredService<IAllowedIdentityStore>().AddAsync(ViewerEmail, Role.Viewer);

        Playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        Browser = await Playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
    }

    public async Task DisposeAsync()
    {
        if (Browser is not null)
            await Browser.DisposeAsync();
        Playwright?.Dispose();
        if (_factory is not null)
            await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
        if (Directory.Exists(BlobDir))
            Directory.Delete(BlobDir, recursive: true);
    }

    /// <summary>A fresh project with a unique front-door key, advisory like every new project, so default is not raised.</summary>
    public async Task<Project> NewProjectAsync()
    {
        var project = new Project
        {
            Id = Guid.NewGuid(),
            Key = "browser-" + Guid.NewGuid().ToString("N"),
            Name = "browser-" + Guid.NewGuid().ToString("N")[..8],
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        await StoreAsync(project);
        return project;
    }

    /// <summary>Store documents directly, as the evaluator or an operator command would.</summary>
    public async Task StoreAsync(params object[] documents)
    {
        await using var session = Services.GetRequiredService<IDocumentStore>().LightweightSession();
        foreach (var doc in documents)
            session.Store(doc);
        await session.SaveChangesAsync();
    }

    /// <summary>An id token for <paramref name="email"/> that the API's JwtBearer scheme accepts, shaped as Dex issues one.</summary>
    public string IdToken(string email) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = $"human-{email}", ["aud"] = Audience, ["email"] = email, ["email_verified"] = true,
            },
            IssuedAt = DateTime.UtcNow,
            NotBefore = DateTime.UtcNow.AddMinutes(-1),
            Expires = DateTime.UtcNow.AddMinutes(30),
            SigningCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.RsaSha256),
        });

    private sealed class Factory(string spaRoot, SecurityKey signingKey) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseWebRoot(spaRoot);
            // Nothing in the background competes with the check.
            builder.UseSetting(HealthWatchSettings.EnabledKey, "0");
            builder.UseSetting(ReplayRetentionSettings.EnabledKey, "0");
            builder.ConfigureTestServices(services =>
            {
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
                {
                    o.Authority = null;
                    o.Audience = Audience;
                    o.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidIssuer = Issuer,
                        ValidAudience = Audience,
                        IssuerSigningKey = signingKey,
                        ValidateIssuer = true,
                        ValidateAudience = true,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                    };
                });
                services.AddSingleton<IStartupFilter>(new FixtureRoutes());
            });
        }
    }

    /// <summary>
    /// The fixture page and what it loads, under /fixture, ahead of the API's own pipeline (so the SPA's
    /// Content-Security-Policy, which is for the SPA, does not apply to it): the page, its script, the real recorder
    /// bundle, a 1x1 PNG for any image path, and a JSON answer for any /fixture/api path the page fetches.
    /// </summary>
    private sealed class FixtureRoutes : IStartupFilter
    {
        private static readonly byte[] Png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Map("/fixture", fixture => fixture.Run(ServeAsync));
            next(app);
        };

        private static async Task ServeAsync(HttpContext http)
        {
            var path = http.Request.Path.Value ?? "";
            http.Response.Headers.CacheControl = "no-store";
            switch (path)
            {
                case "/masking.html":
                    await SendFileAsync(http, Path.Combine(AppContext.BaseDirectory, "Fixture", "masking.html"), "text/html; charset=utf-8");
                    return;
                case "/fixture.js":
                    await SendFileAsync(http, Path.Combine(AppContext.BaseDirectory, "Fixture", "fixture.js"), "text/javascript; charset=utf-8");
                    return;
                case "/recorder.js":
                    await SendFileAsync(http, RepoPaths.RecorderBundle, "text/javascript; charset=utf-8");
                    return;
            }
            if (path.StartsWith("/img/", StringComparison.Ordinal))
            {
                http.Response.ContentType = "image/png";
                await http.Response.Body.WriteAsync(Png);
                return;
            }
            if (path.StartsWith("/api/", StringComparison.Ordinal))
            {
                await http.Response.WriteAsJsonAsync(new { ok = true });
                return;
            }
            http.Response.StatusCode = StatusCodes.Status404NotFound;
        }

        private static async Task SendFileAsync(HttpContext http, string file, string contentType)
        {
            http.Response.ContentType = contentType;
            await http.Response.SendFileAsync(file);
        }
    }
}

/// <summary>Paths in the repository the check reads from.</summary>
public static class RepoPaths
{
    /// <summary>The repository root: the nearest directory above the test binaries holding TampObserver.slnx.</summary>
    public static string Root { get; } = FindRoot();

    /// <summary>The committed connector bundle: the SPA's recorder and masking as an embedder loads them.</summary>
    public static string RecorderBundle => Path.Combine(
        Root, "src", "Tamp.Observer.Connector.Blazor", "wwwroot", "Tamp.Observer.Connector.Blazor.lib.module.js");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "TampObserver.slnx")))
                return dir.FullName;
        throw new InvalidOperationException($"No TampObserver.slnx above {AppContext.BaseDirectory}.");
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BrowserCollection : ICollectionFixture<BrowserHost>
{
    public const string Name = "browser";
}
