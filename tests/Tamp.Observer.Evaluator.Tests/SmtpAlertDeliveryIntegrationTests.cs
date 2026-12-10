using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-217, the ADR 0016 SMTP spike: an alert reaches a real SMTP server. An ERROR span is admitted by the evaluator,
/// which writes the NewIssue alert to the outbox in the admit transaction; the delivery worker resolves its channels
/// the way the evaluator host does (<see cref="AlertChannels.Resolver"/>: the saved <see cref="ChannelSettings"/>, else
/// the environment-built channels), and <see cref="SmtpChannel"/> sends to a mailpit container. What mailpit received
/// is read back over its HTTP API. Covers a plaintext relay with no credentials, STARTTLS with SMTP AUTH from the saved
/// settings and from the environment (TOBS-219), and the refusals that show neither TLS nor authentication is being
/// skipped.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SmtpAlertDeliveryIntegrationTests(PostgresFixture pg, MailpitFixture mail)
    : IClassFixture<PostgresFixture>, IClassFixture<MailpitFixture>, IAsyncLifetime
{
    private static readonly Uri PublicUrl = new("https://observer.example.test/");
    private const string From = "alerts@observer.example.test";
    private static readonly string[] Recipients = ["oncall@example.test", "team@example.test"];

    private readonly HttpClient _http = new();
    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        await Task.WhenAll(mail.Plain.ClearAsync(), mail.Secure.ClearAsync());
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    /// <summary>The installation's saved channel settings (the admin Channels page) name a plaintext relay with no
    /// credentials: the delivery worker sends the alert to it once, to every recipient, with the Issue's headline as
    /// the subject and the headline plus the Issue link as the body.</summary>
    [Fact]
    public async Task A_new_issue_is_mailed_through_a_plaintext_relay_without_credentials()
    {
        await SaveSmtpSettingsAsync(mail.Plain.Relay, useSsl: false);
        var project = await RaiseNewIssueAsync("System.TimeoutException");

        var delivery = Delivery(fallback: []);
        var row = await DeliverWithWorkerAsync(delivery, project);

        Assert.Equal([new AlertDeliveryRow("smtp", "sent", null)], row.Deliveries);
        var received = Assert.Single(await mail.Plain.WaitForMessagesAsync(1, TimeSpan.FromSeconds(10)));
        AssertNewIssueMail(received, project, "System.TimeoutException");
        Assert.True(string.IsNullOrEmpty(received.Username), $"sent as '{received.Username}', expected no login");

        // Nothing is sent twice: the outbox holds the alert as completed, and another pass finds nothing due.
        Assert.Equal(0, await delivery.DeliverDueAsync());
        Assert.Single(await mail.Plain.MessagesAsync());
        Assert.Empty(await mail.Secure.MessagesAsync());
    }

    /// <summary>TOBS-219: a relay that requires STARTTLS and a login receives the alert through the installation's
    /// saved settings, the login entered on the Notification channels page, with TLS left at its default (on).</summary>
    [Fact]
    public async Task A_new_issue_is_mailed_over_starttls_with_the_saved_login()
    {
        await SaveSmtpSettingsAsync(mail.Secure.Relay, useSsl: null, MailpitFixture.Username, MailpitFixture.Password);
        var project = await RaiseNewIssueAsync("System.TimeoutException");

        var row = await DeliverWithWorkerAsync(Delivery(fallback: []), project);

        Assert.Equal([new AlertDeliveryRow("smtp", "sent", null)], row.Deliveries);
        var received = Assert.Single(await mail.Secure.WaitForMessagesAsync(1, TimeSpan.FromSeconds(10)));
        AssertNewIssueMail(received, project, "System.TimeoutException");
        Assert.Equal(MailpitFixture.Username, received.Username);
        Assert.Empty(await mail.Plain.MessagesAsync());
    }

    /// <summary>A relay that requires STARTTLS and a login receives the alert from the channel the evaluator host builds
    /// from its environment (OBSERVER_ALERT_SMTP_USERNAME and _PASSWORD, TOBS-219), handed to the resolver as its
    /// fallback, the slot the host fills when no saved channel is enabled.</summary>
    [Fact]
    public async Task A_new_issue_is_mailed_over_starttls_with_credentials()
    {
        var project = await RaiseNewIssueAsync("System.TimeoutException");
        var env = new Dictionary<string, string>
        {
            [SmtpEnvironment.HostKey] = mail.Secure.Relay,
            [SmtpEnvironment.FromKey] = From,
            [SmtpEnvironment.ToKey] = string.Join(", ", Recipients),
            [SmtpEnvironment.UsernameKey] = MailpitFixture.Username,
            [SmtpEnvironment.PasswordKey] = MailpitFixture.Password,
        };
        var channel = new SmtpChannel(SmtpEnvironment.Options(key => env.GetValueOrDefault(key))!);
        Assert.True(channel.Options.UseSsl);

        var row = await DeliverWithWorkerAsync(Delivery(fallback: [channel]), project);

        Assert.Equal([new AlertDeliveryRow("smtp", "sent", null)], row.Deliveries);
        var received = Assert.Single(await mail.Secure.WaitForMessagesAsync(1, TimeSpan.FromSeconds(10)));
        AssertNewIssueMail(received, project, "System.TimeoutException");
        Assert.Equal(MailpitFixture.Username, received.Username);
        Assert.Empty(await mail.Plain.MessagesAsync());
    }

    /// <summary>The secure relay really does refuse a client that does not upgrade the connection, so the message the
    /// test above delivered went over TLS. (Credentials over plaintext are allowed explicitly here, to reach the
    /// relay's refusal rather than the channel's own.)</summary>
    [Fact]
    public async Task The_starttls_relay_refuses_a_plaintext_session()
    {
        var project = await RaiseNewIssueAsync("System.TimeoutException");
        var channel = new SmtpChannel(SecureOptions(MailpitFixture.Password) with { UseSsl = false, AllowPlaintextCredentials = true });

        var outcome = await DeliverOnceAsync(Delivery(fallback: [channel], new AlertDeliveryOptions { MaxAttempts = 1 }), project);

        Assert.Equal(("smtp", "failed"), (outcome.Channel, outcome.Outcome));
        Assert.Contains("Must issue a STARTTLS command first", outcome.Reason, StringComparison.Ordinal);
        Assert.Empty(await mail.Secure.MessagesAsync());
    }

    /// <summary>The relay checks the login: a wrong saved password is refused, the alert is recorded as failed, and no
    /// message is accepted. SmtpClient does not surface the rejected AUTH itself: it drops the relay's 535, carries on
    /// unauthenticated, and the send fails at MAIL FROM with a 530. The channel records that as the login not being
    /// accepted (TOBS-219), with the relay's own words after it; the password is not in the reason.</summary>
    [Fact]
    public async Task A_wrong_password_is_refused_and_recorded_as_the_login_not_accepted()
    {
        await SaveSmtpSettingsAsync(mail.Secure.Relay, useSsl: null, MailpitFixture.Username, "not-the-password");
        var project = await RaiseNewIssueAsync("System.TimeoutException");

        var outcome = await DeliverOnceAsync(Delivery(fallback: [], new AlertDeliveryOptions { MaxAttempts = 1 }), project);

        Assert.Equal(("smtp", "failed"), (outcome.Channel, outcome.Outcome));
        Assert.StartsWith("SMTP login not accepted", outcome.Reason, StringComparison.Ordinal);
        Assert.Contains("Authentication required", outcome.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("not-the-password", outcome.Reason, StringComparison.Ordinal);
        Assert.Empty(await mail.Secure.MessagesAsync());
    }

    /// <summary>The saved settings' TLS default (on) against a relay that offers no STARTTLS fails the send and says
    /// why, rather than quietly sending in plaintext.</summary>
    [Fact]
    public async Task The_tls_default_does_not_fall_back_to_plaintext()
    {
        await SaveSmtpSettingsAsync(mail.Plain.Relay, useSsl: null);
        var project = await RaiseNewIssueAsync("System.TimeoutException");

        var outcome = await DeliverOnceAsync(Delivery(fallback: [], new AlertDeliveryOptions { MaxAttempts = 1 }), project);

        Assert.Equal(("smtp", "failed"), (outcome.Channel, outcome.Outcome));
        Assert.Contains("Server does not support secure connections", outcome.Reason, StringComparison.Ordinal);
        Assert.Empty(await mail.Plain.MessagesAsync());
    }

    /// <summary>An exception type is whatever the sender put in <c>exception.type</c>, line breaks included. The
    /// subject is a single header line (and a line break there is how header injection starts), so the channel puts the
    /// headline on one line; the alert is still delivered, with no extra recipient.</summary>
    [Fact]
    public async Task An_issue_named_across_lines_is_still_mailed_on_one_subject_line()
    {
        await SaveSmtpSettingsAsync(mail.Plain.Relay, useSsl: false);
        var project = await RaiseNewIssueAsync("Vendor.Failure\r\nBcc: someone@example.test");

        var row = await DeliverWithWorkerAsync(Delivery(fallback: []), project);

        Assert.Equal([new AlertDeliveryRow("smtp", "sent", null)], row.Deliveries);
        var received = Assert.Single(await mail.Plain.WaitForMessagesAsync(1, TimeSpan.FromSeconds(10)));
        Assert.Equal("[NEW] ISS-1 Vendor.Failure Bcc: someone@example.test (count 1, version seq 1)", received.Subject);
        Assert.Equal(Recipients, received.To.Order());
    }

    private static void AssertNewIssueMail(ReceivedMail received, Guid project, string errorType)
    {
        var headline = $"[NEW] ISS-1 {errorType} (count 1, version seq 1)";
        Assert.Equal(From, received.From);
        Assert.Equal(Recipients, received.To.Order());
        Assert.Equal(headline, received.Subject);
        Assert.Equal($"{headline} https://observer.example.test/p/{project}/issues/ISS-1", received.Text.TrimEnd());
    }

    private SmtpChannelOptions SecureOptions(string password) => new()
    {
        Host = mail.Secure.Host,
        Port = mail.Secure.Port,
        From = From,
        To = Recipients,
        Username = MailpitFixture.Username,
        Password = password,
    };

    /// <summary>Save the SMTP channel the way the admin API stores it. A null <paramref name="useSsl"/> leaves the
    /// document's default.</summary>
    private async Task SaveSmtpSettingsAsync(string relay, bool? useSsl, string? username = null, string? password = null)
    {
        var smtp = new SmtpConfig
        {
            Enabled = true, Host = relay, From = From, To = string.Join(", ", Recipients), Username = username, Password = password,
        };
        if (useSsl is { } ssl)
            smtp.UseSsl = ssl;
        await using var s = _store.LightweightSession();
        s.Store(new ChannelSettings { Smtp = smtp });
        await s.SaveChangesAsync();
    }

    private AlertDelivery Delivery(IReadOnlyList<INotificationChannel> fallback, AlertDeliveryOptions? options = null) =>
        new(new PostgresAlertOutbox(_conn, AlertSources.Evaluator),
            AlertChannels.Resolver(_store, _http, fallback),
            options ?? new AlertDeliveryOptions { PollInterval = TimeSpan.FromMilliseconds(100) },
            NullLogger.Instance,
            PublicUrl);

    /// <summary>Run the delivery worker as the evaluator host does until the project's alert is recorded in the alert
    /// history, then stop it. Returns that record.</summary>
    private async Task<AlertHistoryRow> DeliverWithWorkerAsync(AlertDelivery delivery, Guid project)
    {
        var worker = new AlertDeliveryWorker(delivery, NullLogger<AlertDeliveryWorker>.Instance);
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(30))
            {
                if ((await AlertHistory.ProjectPageAsync(_conn, project, 10)).Rows is [var row])
                    return row;
                await Task.Delay(100);
            }
            throw new TimeoutException("The delivery worker recorded no alert within 30 s.");
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>One delivery pass, for a test whose channel fails on its only attempt; the recorded SMTP outcome.</summary>
    private async Task<AlertDeliveryRow> DeliverOnceAsync(AlertDelivery delivery, Guid project)
    {
        Assert.Equal(1, await delivery.DeliverDueAsync());
        var row = Assert.Single((await AlertHistory.ProjectPageAsync(_conn, project, 10)).Rows);
        return Assert.Single(row.Deliveries);
    }

    /// <summary>Admit one ERROR span carrying <paramref name="exceptionType"/> under a trusted project, which opens
    /// ISS-1 and writes its NewIssue alert to the outbox. Returns the project id.</summary>
    private async Task<Guid> RaiseNewIssueAsync(string exceptionType)
    {
        await using (var s = _store.LightweightSession())
        {
            s.Store(new Project { Key = "acme", Name = "acme", CreatedAtUtc = DateTimeOffset.UtcNow });
            await s.SaveChangesAsync();
        }

        var evaluator = new IngestEvaluator(_store, new LandedPayloadBucket(("traces", ErrorTrace(exceptionType))),
            new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), await evaluator.DrainAsync());

        var pending = Assert.Single(await AlertOutbox.ListAsync(_conn, AlertSources.Evaluator));
        Assert.Equal(AlertKind.NewIssue, pending.Alert.Kind);

        await using var q = _store.QuerySession();
        return (await q.Query<Project>().SingleAsync(p => p.Key == "acme")).Id;
    }

    private static byte[] ErrorTrace(string exceptionType)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, "acme"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "checkout-api"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "2026.12.1"));
        resource.Attributes.Add(Attr(ResourceKeys.DeploymentEnvironment, "prod"));
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "POST /checkout",
            Kind = Span.Types.SpanKind.Server,
            StartTimeUnixNano = 1000,
            EndTimeUnixNano = 1100,
            Status = new Status { Code = Status.Types.StatusCode.Error, Message = "boom" },
        };
        span.Attributes.Add(Attr(ResourceKeys.ExceptionType, exceptionType));
        return new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        }.ToByteArray();
    }

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };
}
