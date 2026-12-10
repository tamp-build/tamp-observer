using System.Net;
using System.Net.Http.Json;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Resource.V1;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-232, the ADR 0009 front-door spike. Browser errors enter through <c>POST /ingest/client</c>, which the API
/// re-encodes as OTLP/JSON logs and relays to the collector's OTLP/HTTP receiver; from there they are raw-bucket items
/// like any other OTLP. These tests hold the two doors to one outcome: an error sent by an OTLP sender and the same
/// error sent by a browser, for the same project, are admitted alike, resolve to the same Project, Service,
/// Environment and Version, have the same credential-shaped text masked, group into the same Issue, and read back the
/// same through the read API; and a key that names no project is admitted by neither.
/// <para>
/// The collector is stood in for: the relay's request is caught by a loopback endpoint, and its OTLP/JSON body is
/// decoded with the official OTLP types and landed as OTLP protobuf, which is what the collector's receiver and raw
/// bucket exporter do with it (<c>plog.ProtoMarshaler</c> in <c>src/collector/rawfileexporter</c>). The collector's
/// own OTLP/JSON decode is exercised by the Nightly compose smoke, which posts the same shape to the real image.
/// </para>
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class FrontDoorParityTests(PostgresApiFixture fx)
{
    private const string Jwt =
        "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";

    private const string Secret = "s3cr3t-0123456789";
    private const string Service = "shop-web";
    private const string Version = "1.4.2";
    private const string Environment = "production";
    private const string ErrorType = "TypeError";
    private static readonly string Message = $"checkout failed with {Jwt}";
    private static readonly string Url = $"https://shop.example/callback?access_token={Secret}&step=2";
    private const string Stack = "TypeError: checkout failed\n    at pay (https://shop.example/app.js:1:200)";

    [Fact]
    public async Task An_error_sent_through_otlp_and_through_the_client_door_is_admitted_resolved_masked_and_read_alike()
    {
        var project = await fx.NewProjectAsync();
        var sessionId = Guid.NewGuid().ToString();
        var atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // The OTLP door: a server-side sender states the identity, so the evaluator registers it.
        var otlp = await AdmitAsync(OtlpLogs(project.Key, sessionId, atMs));
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), otlp);

        // The client door: the browser names the same identity, which the project now has.
        var relayed = await RelayAsync(project.Key, new ClientTelemetryRequest(
            sessionId, "test-agent",
            [new ClientEvent("script", "error", Message, Url, null, Stack, atMs, ErrorType)],
            ServiceName: Service, ServiceVersion: Version, DeploymentEnvironment: Environment));
        var client = await AdmitAsync(relayed);
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), client);

        // Read back through the API, as the UI reads them.
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        var start = (atMs - 3_600_000) * 1_000_000L;
        var end = (atMs + 3_600_000) * 1_000_000L;
        var page = await viewer.GetFromJsonAsync<LogPageView>($"/api/projects/{project.Id}/logs?start={start}&end={end}");
        Assert.Equal(2, page!.Logs.Count);
        var byReceipt = page.Logs.OrderBy(l => l.ReceivedAt).ToList();
        var (fromOtlp, fromClient) = (byReceipt[0], byReceipt[1]);

        // One project, and the identity the OTLP sender created: the browser attributed to it and created nothing.
        var services = await viewer.GetFromJsonAsync<List<ServiceSummary>>($"/api/projects/{project.Id}/services");
        var envs = await viewer.GetFromJsonAsync<List<EnvironmentSummary>>($"/api/projects/{project.Id}/environments");
        var versions = await viewer.GetFromJsonAsync<List<VersionSummary>>($"/api/projects/{project.Id}/versions");
        Assert.Equal([Service], services!.Select(s => s.ServiceName));
        Assert.Equal([Environment], envs!.Select(e => e.Name));
        Assert.Equal([Version], versions!.Select(v => v.VersionString));
        foreach (var log in page.Logs)
        {
            Assert.Equal(project.Id, log.ProjectId);
            Assert.Equal(services![0].Id, log.ServiceId);
            Assert.Equal(envs![0].Id, log.EnvironmentId);
            Assert.Equal(versions![0].Id, log.VersionId);
        }

        // The same admission outcome: same severity, same event time, same body, same Issue.
        Assert.Equal((fromOtlp.SeverityNumber, fromOtlp.SeverityText), (fromClient.SeverityNumber, fromClient.SeverityText));
        Assert.Equal(fromOtlp.TimeUnixNano, fromClient.TimeUnixNano);
        Assert.Equal(fromOtlp.Body, fromClient.Body);
        Assert.NotNull(fromOtlp.Fingerprint);
        Assert.Equal(fromOtlp.Fingerprint, fromClient.Fingerprint);
        var issue = Assert.Single((await viewer.GetFromJsonAsync<List<IssueListItem>>($"/api/projects/{project.Id}/issues"))!);
        Assert.Equal(fromOtlp.Fingerprint, issue.Fingerprint);
        Assert.Equal(ErrorType, issue.ErrorType);
        Assert.Equal(2, issue.Count);

        // The same masking, by the evaluator's one scan: the credential in the URL and the token in the message are
        // gone from what either door stored, and what is left is identical.
        foreach (var log in page.Logs)
        {
            Assert.DoesNotContain(Secret, log.Attributes["url.full"]);
            Assert.Contains(AttributeRedaction.NotCaptured, log.Attributes["url.full"]);
            Assert.DoesNotContain(Jwt, log.Attributes[ResourceKeys.ExceptionMessage]);
            Assert.DoesNotContain(Jwt, log.Body);
            Assert.DoesNotContain(Jwt, issue.Title);
        }
        foreach (var key in new[] { "url.full", ResourceKeys.ExceptionMessage, ResourceKeys.ExceptionType, ResourceKeys.ExceptionStacktrace, ResourceKeys.SessionId })
            Assert.Equal(fromOtlp.Attributes[key], fromClient.Attributes[key]);
        Assert.Equal(fromOtlp.Attributes[ResourceKeys.MaskedValues], fromClient.Attributes[ResourceKeys.MaskedValues]);
    }

    [Fact]
    public async Task An_unknown_project_key_is_admitted_by_neither_door()
    {
        // Both doors refuse to store telemetry under a key that names no project; they differ in where. The OTLP door
        // cannot see projects (the collector is dumb, ADR 0004), so the evaluator quarantines the resource, bytes kept
        // for triage and replay. The client door looks the key up before relaying, so the batch is refused with 401 and
        // never reaches the collector, the raw bucket or the quarantine.
        var key = "no-such-" + Guid.NewGuid().ToString("N");
        var atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var otlp = await AdmitAsync(OtlpLogs(key, Guid.NewGuid().ToString(), atMs));

        Assert.Equal(new DrainStats(Admitted: 0, Quarantined: 1), otlp);
        await using (var q = fx.Docs.QuerySession())
        {
            var quarantined = Assert.Single(await q.Query<QuarantinedEvent>().Where(e => e.ClaimedProjectKey == key).ToListAsync());
            Assert.Equal($"unknown project '{key}'", quarantined.Reason);
            Assert.Equal(Service, quarantined.ClaimedServiceName);
        }

        var clientKey = "no-such-" + Guid.NewGuid().ToString("N");
        await using var collector = await StubHttpEndpoint.StartAsync(200);
        await using var relay = fx.Boot(("OBSERVER_SELF_OTLP_HTTP", collector.BaseUrl));
        using var browser = relay.CreateClient();
        browser.DefaultRequestHeaders.Add("X-Tamp-Project-Key", clientKey);

        var response = await browser.PostAsJsonAsync("/ingest/client", new ClientTelemetryRequest(
            null, "test-agent", [new ClientEvent("script", "error", Message, Url, null, Stack, atMs, ErrorType)],
            ServiceName: Service, ServiceVersion: Version, DeploymentEnvironment: Environment));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, collector.Requests);
        await using (var q = fx.Docs.QuerySession())
        {
            Assert.False(await q.Query<QuarantinedEvent>().AnyAsync(e => e.ClaimedProjectKey == clientKey));
            Assert.False(await q.Query<Project>().AnyAsync(p => p.Key == key || p.Key == clientKey));
        }
    }

    // The error an OTLP sender writes for the same failure the browser reports: the attributes BuildOtlpLogs maps a
    // client event to, under the identity the browser will name.
    private static (string Signal, byte[] Payload) OtlpLogs(string projectKey, string sessionId, long atMs)
    {
        var record = new LogRecord
        {
            TimeUnixNano = (ulong)(atMs * 1_000_000L),
            SeverityNumber = SeverityNumber.Error,
            SeverityText = "ERROR",
            Body = new AnyValue { StringValue = Message },
        };
        record.Attributes.Add(Attr(ResourceKeys.SessionId, sessionId));
        record.Attributes.Add(Attr("url.full", Url));
        record.Attributes.Add(Attr(ResourceKeys.ExceptionType, ErrorType));
        record.Attributes.Add(Attr(ResourceKeys.ExceptionMessage, Message));
        record.Attributes.Add(Attr(ResourceKeys.ExceptionStacktrace, Stack));
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, projectKey));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, Service));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, Version));
        resource.Attributes.Add(Attr(ResourceKeys.DeploymentEnvironment, Environment));
        var logs = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = resource, ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        };
        return ("logs", logs.ToByteArray());
    }

    // Posts the batch to the client door with a stand-in collector behind it, and returns what the collector would land
    // in the raw bucket: the relayed OTLP/JSON, decoded with the official OTLP types and encoded as OTLP protobuf.
    private async Task<(string Signal, byte[] Payload)> RelayAsync(string projectKey, ClientTelemetryRequest request)
    {
        await using var collector = await StubHttpEndpoint.StartAsync(200);
        await using var relay = fx.Boot(("OBSERVER_SELF_OTLP_HTTP", collector.BaseUrl));
        using var browser = relay.CreateClient();
        browser.DefaultRequestHeaders.Add("X-Tamp-Project-Key", projectKey);

        var response = await browser.PostAsJsonAsync("/ingest/client", request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var sent = Assert.Single(collector.Received);
        Assert.Equal("/v1/logs", sent.Path);
        return ("logs", JsonParser.Default.Parse<LogsData>(sent.Body).ToByteArray());
    }

    // The real evaluator over the API's own database, with the credential scan on (OBSERVER_CREDENTIAL_SCAN_ENABLED).
    private async Task<DrainStats> AdmitAsync((string Signal, byte[] Payload) landed) =>
        await new IngestEvaluator(fx.Docs, new LandedPayloadBucket(landed), new MartenEventSink(fx.Docs),
            NullLogger<IngestEvaluator>.Instance, credentialScan: new CredentialScan(enabled: true)).DrainAsync();

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };
}
