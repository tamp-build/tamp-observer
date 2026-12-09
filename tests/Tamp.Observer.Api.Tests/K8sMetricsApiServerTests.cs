using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tamp.Observer.Api;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The in-cluster read path of K8sMetrics against a local HTTPS stand-in for the Kubernetes API server. The
/// property that matters most is trust: the service-account bearer token must only ever be presented to a server
/// whose certificate chains to the mounted cluster CA. A regression to "accept any certificate" would still make
/// the health page work, so nothing else would catch it.
/// </summary>
public sealed class K8sMetricsApiServerTests
{
    private const string PodsJson = """
        { "items": [ { "metadata": { "name": "api-0" },
                       "status": { "phase": "Running",
                                   "containerStatuses": [ { "ready": true, "restartCount": 4 } ] } } ] }
        """;

    private const string MetricsJson = """
        { "items": [ { "metadata": { "name": "api-0" },
                       "containers": [ { "usage": { "cpu": "40m", "memory": "64Mi" } } ] } ] }
        """;

    private static Func<string, string?> Env(FakeApiServer server, string? ns = "observability") => key => key switch
    {
        "OBSERVER_POD_NAMESPACE" => ns,
        "KUBERNETES_SERVICE_HOST" => "127.0.0.1",
        "KUBERNETES_SERVICE_PORT" => server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => null,
    };

    private static TempDir ServiceAccount(X509Certificate2 ca, string? namespaceFile = null)
    {
        var dir = new TempDir();
        dir.Write("token", "  sa-token-value\n");
        dir.Write("ca.crt", ca.ExportCertificatePem());
        if (namespaceFile is not null)
            dir.Write("namespace", namespaceFile + "\n");
        return dir;
    }

    [Fact]
    public async Task Reads_pods_and_metrics_from_the_api_server_with_the_service_account_token()
    {
        using var cert = FakeApiServer.CreateCert();
        await using var server = await FakeApiServer.StartAsync(cert, PodsJson, MetricsJson);
        using var sa = ServiceAccount(cert);

        var pods = await K8sMetrics.TryReadAsync(sa.Path, Env(server), CancellationToken.None);

        var api = Assert.Single(pods);
        Assert.Equal("api-0", api.Pod);
        Assert.Equal(40, api.CpuMillicores);
        Assert.Equal(64L * 1024 * 1024, api.MemoryBytes);
        Assert.Equal(4, api.Restarts);
        Assert.True(api.Ready);

        // The token is trimmed and sent as a bearer credential, scoped to the configured namespace.
        Assert.Contains(server.Requests, r => r == "/api/v1/namespaces/observability/pods|Bearer sa-token-value");
        Assert.Contains(server.Requests, r => r.StartsWith("/apis/metrics.k8s.io/v1beta1/namespaces/observability/pods|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Falls_back_to_the_service_account_namespace_file_when_the_env_is_unset()
    {
        using var cert = FakeApiServer.CreateCert();
        await using var server = await FakeApiServer.StartAsync(cert, PodsJson, MetricsJson);
        using var sa = ServiceAccount(cert, namespaceFile: "from-file");

        var pods = await K8sMetrics.TryReadAsync(sa.Path, Env(server, ns: null), CancellationToken.None);

        Assert.Single(pods);
        Assert.Contains(server.Requests, r => r.StartsWith("/api/v1/namespaces/from-file/pods|", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_a_metrics_server_it_still_returns_status_only_pods()
    {
        using var cert = FakeApiServer.CreateCert();
        await using var server = await FakeApiServer.StartAsync(cert, PodsJson, metricsJson: null);
        using var sa = ServiceAccount(cert);

        var pods = await K8sMetrics.TryReadAsync(sa.Path, Env(server), CancellationToken.None);

        var api = Assert.Single(pods);
        Assert.Null(api.CpuMillicores);
        Assert.Null(api.MemoryBytes);
        Assert.Equal(4, api.Restarts);
    }

    [Fact]
    public async Task A_failing_pods_endpoint_returns_empty_rather_than_throwing()
    {
        using var cert = FakeApiServer.CreateCert();
        await using var server = await FakeApiServer.StartAsync(cert, podsJson: null, MetricsJson);
        using var sa = ServiceAccount(cert);

        var pods = await K8sMetrics.TryReadAsync(sa.Path, Env(server), CancellationToken.None);

        Assert.Empty(pods);
    }

    [Fact]
    public async Task A_server_whose_certificate_does_not_chain_to_the_cluster_ca_never_sees_the_token()
    {
        using var serverCert = FakeApiServer.CreateCert();
        using var otherCa = FakeApiServer.CreateCert();
        await using var server = await FakeApiServer.StartAsync(serverCert, PodsJson, MetricsJson);
        using var sa = ServiceAccount(otherCa); // mounted CA is not the one that issued the server cert

        var pods = await K8sMetrics.TryReadAsync(sa.Path, Env(server), CancellationToken.None);

        Assert.Empty(pods);
        Assert.Empty(server.Requests); // the TLS handshake failed, so no request (and no token) went out
    }
}

/// <summary>A minimal HTTPS stand-in for the Kubernetes API server, on a loopback port picked by the OS.</summary>
internal sealed class FakeApiServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private FakeApiServer(WebApplication app, int port)
    {
        _app = app;
        Port = port;
    }

    public int Port { get; }

    /// <summary>Each request as "path|Authorization header".</summary>
    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>A self-signed certificate for 127.0.0.1 that can also act as its own trust anchor.</summary>
    public static X509Certificate2 CreateCert()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=fake-apiserver", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        san.AddDnsName("localhost");
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var created = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Round-trip through PFX so the private key is usable by the TLS stack on every platform.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), password: null);
    }

    /// <summary>Starts the server. A null body makes that endpoint answer 403, as missing RBAC would.</summary>
    public static async Task<FakeApiServer> StartAsync(X509Certificate2 cert, string? podsJson, string? metricsJson)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(cert)));
        var app = builder.Build();

        FakeApiServer? self = null;
        app.Use(async (ctx, next) =>
        {
            self!.Requests.Enqueue($"{ctx.Request.Path}|{ctx.Request.Headers.Authorization}");
            await next(ctx);
        });
        app.MapGet("/api/v1/namespaces/{ns}/pods", () => Respond(podsJson));
        app.MapGet("/apis/metrics.k8s.io/v1beta1/namespaces/{ns}/pods", () => Respond(metricsJson));

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!
            .Addresses.Single();
        self = new FakeApiServer(app, new Uri(address).Port);
        return self;
    }

    private static IResult Respond(string? json) =>
        json is null ? Results.StatusCode(StatusCodes.Status403Forbidden) : Results.Content(json, "application/json");

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
