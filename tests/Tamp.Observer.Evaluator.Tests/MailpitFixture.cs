using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// Two disposable mailpit SMTP servers for a whole test class (TOBS-217, ADR 0016): <see cref="Plain"/> accepts mail
/// over a plaintext connection with no authentication, like a trusted in-enclave relay, and <see cref="Secure"/>
/// refuses any client that does not upgrade with STARTTLS and does not log in as <see cref="Username"/>. Each server's
/// HTTP API reads back what it received.
/// </summary>
/// <remarks>
/// <para>The secure server presents a self-signed certificate made here, so the client has to be told to trust it.
/// On .NET 10 <see cref="System.Net.Mail.SmtpClient"/> has no per-client certificate callback: its STARTTLS upgrade
/// validates through the process-wide <c>ServicePointManager.ServerCertificateValidationCallback</c>. The fixture sets
/// that callback for its lifetime and accepts exactly this certificate (pinned by SHA-256 hash) and anything the
/// default policy already accepts, so nothing else in the process is trusted that would not have been. No other code
/// in this test assembly consults the callback (<see cref="HttpClient"/> does not). The .NET 11 runtime stops
/// consulting it for SMTP in favour of <c>SmtpClient.SslOptions</c>, so this has to move there with the runtime.</para>
/// </remarks>
public sealed class MailpitFixture : IAsyncLifetime
{
    /// <summary>Pinned, so the nightly run does not change server under the tests.</summary>
    public const string Image = "axllent/mailpit:v1.34.1";

    public const string Username = "alerts";
    public const string Password = "relay-test-password";

    private const string CertPath = "/etc/mailpit/smtp-cert.pem";
    private const string KeyPath = "/etc/mailpit/smtp-key.pem";
    private const string AuthPath = "/etc/mailpit/smtp-auth";

    private readonly string _pinnedCertHash;
#pragma warning disable SYSLIB0014 // ServicePointManager: the only certificate hook SmtpClient has on .NET 10 (see remarks).
    private RemoteCertificateValidationCallback? _previousCallback;
#pragma warning restore SYSLIB0014

    public MailpitFixture()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=mailpit-test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        _pinnedCertHash = cert.GetCertHashString(HashAlgorithmName.SHA256);

        Plain = new Mailpit(new ContainerBuilder(Image)
            .WithPortBinding(Mailpit.SmtpPort, assignRandomHostPort: true)
            .WithPortBinding(Mailpit.HttpPort, assignRandomHostPort: true)
            .WithCommand("--smtp-disable-rdns")
            .WithWaitStrategy(Mailpit.Ready())
            .Build());

        Secure = new Mailpit(new ContainerBuilder(Image)
            .WithPortBinding(Mailpit.SmtpPort, assignRandomHostPort: true)
            .WithPortBinding(Mailpit.HttpPort, assignRandomHostPort: true)
            .WithResourceMapping(Encoding.ASCII.GetBytes(cert.ExportCertificatePem()), CertPath)
            .WithResourceMapping(Encoding.ASCII.GetBytes(key.ExportPkcs8PrivateKeyPem()), KeyPath)
            .WithResourceMapping(Encoding.ASCII.GetBytes($"{Username}:{Password}\n"), AuthPath)
            .WithCommand(
                "--smtp-disable-rdns",
                "--smtp-tls-cert", CertPath,
                "--smtp-tls-key", KeyPath,
                "--smtp-require-starttls",
                "--smtp-auth-file", AuthPath)
            .WithWaitStrategy(Mailpit.Ready())
            .Build());
    }

    /// <summary>Plaintext SMTP, no authentication.</summary>
    public Mailpit Plain { get; }

    /// <summary>STARTTLS required, and SMTP AUTH as <see cref="Username"/> / <see cref="Password"/> required.</summary>
    public Mailpit Secure { get; }

    public async Task InitializeAsync()
    {
#pragma warning disable SYSLIB0014
        _previousCallback = ServicePointManager.ServerCertificateValidationCallback;
        ServicePointManager.ServerCertificateValidationCallback = (_, certificate, _, errors) =>
            errors == SslPolicyErrors.None
            || (certificate is not null && certificate.GetCertHashString(HashAlgorithmName.SHA256) == _pinnedCertHash);
#pragma warning restore SYSLIB0014
        await Task.WhenAll(Plain.StartAsync(), Secure.StartAsync());
    }

    public async Task DisposeAsync()
    {
#pragma warning disable SYSLIB0014
        ServicePointManager.ServerCertificateValidationCallback = _previousCallback;
#pragma warning restore SYSLIB0014
        await Task.WhenAll(Plain.DisposeAsync().AsTask(), Secure.DisposeAsync().AsTask());
    }
}

/// <summary>One mailpit server: its SMTP address for the channel under test, and its HTTP API for reading back.</summary>
public sealed class Mailpit(IContainer container) : IAsyncDisposable
{
    public const ushort SmtpPort = 1025;
    public const ushort HttpPort = 8025;

    private HttpClient? _api;

    /// <summary>Ready once the HTTP API answers its readiness probe, which mailpit only does with SMTP listening.</summary>
    internal static DotNet.Testcontainers.Configurations.IWaitForContainerOS Ready() =>
        Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(HttpPort).ForPath("/readyz"));

    /// <summary>The relay as the channel settings take it: <c>host:port</c>.</summary>
    public string Relay => $"{container.Hostname}:{container.GetMappedPublicPort(SmtpPort)}";

    public string Host => container.Hostname;

    public int Port => container.GetMappedPublicPort(SmtpPort);

    internal async Task StartAsync()
    {
        await container.StartAsync();
        _api = new HttpClient
        {
            BaseAddress = new Uri($"http://{container.Hostname}:{container.GetMappedPublicPort(HttpPort)}/"),
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    /// <summary>Delete every message the server holds, so a test starts from an empty mailbox.</summary>
    public async Task ClearAsync() =>
        (await Api.DeleteAsync("api/v1/messages")).EnsureSuccessStatusCode();

    /// <summary>Every message received, newest first, each read in full (headers, recipients, text body).</summary>
    public async Task<IReadOnlyList<ReceivedMail>> MessagesAsync()
    {
        using var list = JsonDocument.Parse(await Api.GetStringAsync("api/v1/messages"));
        var mails = new List<ReceivedMail>();
        foreach (var summary in list.RootElement.GetProperty("messages").EnumerateArray())
        {
            using var full = JsonDocument.Parse(await Api.GetStringAsync($"api/v1/message/{summary.GetProperty("ID").GetString()}"));
            var m = full.RootElement;
            mails.Add(new ReceivedMail(
                m.GetProperty("From").GetProperty("Address").GetString()!,
                [.. m.GetProperty("To").EnumerateArray().Select(t => t.GetProperty("Address").GetString()!)],
                m.GetProperty("Subject").GetString()!,
                m.GetProperty("Text").GetString()!,
                m.TryGetProperty("Username", out var user) ? user.GetString() : null));
        }
        return mails;
    }

    /// <summary>Wait until at least <paramref name="count"/> messages have arrived, or the timeout passes; then the
    /// messages held, however many.</summary>
    public async Task<IReadOnlyList<ReceivedMail>> WaitForMessagesAsync(int count, TimeSpan timeout)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var mails = await MessagesAsync();
            if (mails.Count >= count || clock.Elapsed > timeout)
                return mails;
            await Task.Delay(100);
        }
    }

    private HttpClient Api => _api ?? throw new InvalidOperationException("The mailpit container is not started.");

    public async ValueTask DisposeAsync()
    {
        _api?.Dispose();
        await container.DisposeAsync();
    }
}

/// <summary>A message as the SMTP server received it. <see cref="Username"/> is the SMTP AUTH login it was sent
/// under, when the server reports one.</summary>
public sealed record ReceivedMail(string From, IReadOnlyList<string> To, string Subject, string Text, string? Username);
