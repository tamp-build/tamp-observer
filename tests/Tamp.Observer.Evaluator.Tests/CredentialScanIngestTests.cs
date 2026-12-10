using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator.Otlp;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-213 on the floor: with the credential scan on, an admitted log is stored with the credential in its body and
/// in a string attribute masked and marked, its Issue is titled from the masked text, and a resource quarantined from
/// the same item keeps bytes with the credential masked. With the scan off, the default, the same item is stored as
/// sent. TOBS-227: error spans whose name, status message and exception message carry a token are stored masked and
/// group into one Issue whose title and fingerprint do not depend on the token, while the resource's identity values
/// resolve the Version as sent.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CredentialScanIngestTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Jwt =
        "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";

    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        await using var s = _store.LightweightSession();
        s.Store(new Project { Key = "acme", Name = "acme", CreatedAtUtc = DateTimeOffset.UtcNow });
        await s.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task With_the_scan_on_credentials_are_masked_in_what_is_stored_and_kept()
    {
        var stats = await Evaluator(new CredentialScan(enabled: true)).DrainAsync();

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 1), stats);
        await using var q = _store.QuerySession();
        var log = await q.Query<IngestedLog>().SingleAsync();
        Assert.Equal($"login failed for bob with {AttributeRedaction.NotCaptured}", log.Body);
        Assert.Equal($"postgres://{AttributeRedaction.NotCaptured}@db/app", log.Attributes["db.url"]);
        Assert.Equal(AttributeRedaction.NotCaptured, log.Attributes["db.password"]); // gated by key, as before
        Assert.Equal("2", log.Attributes[ResourceKeys.MaskedValues]);
        var issue = await q.Query<Issue>().SingleAsync();
        Assert.DoesNotContain(Jwt, issue.Title);
        Assert.Equal(log.Fingerprint, issue.Fingerprint);

        var quarantined = await q.Query<QuarantinedEvent>().SingleAsync();
        var kept = await QuarantinePayloads.ReadAsync(_conn, quarantined.Id);
        Assert.NotNull(kept);
        var body = LogsData.Parser.ParseFrom(kept.Payload).ResourceLogs.Single().ScopeLogs.Single().LogRecords.Single().Body;
        Assert.Equal($"ghost login with {AttributeRedaction.NotCaptured}", body.StringValue);
    }

    [Fact]
    public async Task With_the_scan_off_the_item_is_stored_as_sent()
    {
        var stats = await Evaluator(credentialScan: null).DrainAsync();

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 1), stats);
        await using var q = _store.QuerySession();
        var log = await q.Query<IngestedLog>().SingleAsync();
        Assert.Equal($"login failed for bob with {Jwt}", log.Body);
        Assert.Equal("postgres://app:s3cr3t@db/app", log.Attributes["db.url"]);
        Assert.False(log.Attributes.ContainsKey(ResourceKeys.MaskedValues));
    }

    private const string OtherJwt =
        "eyJhbGciOiJSUzI1NiIsImtpZCI6IjEifQ.eyJzdWIiOiJhbGljZSJ9.c2lnbmF0dXJlLW9mLWFub3RoZXItdG9rZW4";

    private const string VersionWithKeyShape = "1.0.0-AKIAIOSFODNN7EXAMPLE";

    [Fact]
    public async Task With_the_scan_on_span_fields_are_masked_and_the_issue_does_not_depend_on_the_token()
    {
        var stats = await TraceEvaluator(new CredentialScan(enabled: true)).DrainAsync();

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), stats);
        await using var q = _store.QuerySession();
        var spans = await q.Query<IngestedSpan>().ToListAsync();
        Assert.Equal(2, spans.Count);
        foreach (var span in spans)
        {
            Assert.Equal($"POST /token/{AttributeRedaction.NotCaptured}", span.Name);
            Assert.Equal($"upstream rejected Bearer {AttributeRedaction.NotCaptured}", span.StatusMessage);
            Assert.Equal($"401 for Bearer {AttributeRedaction.NotCaptured}", span.Attributes[ResourceKeys.ExceptionMessage]);
            // Name, status message and exception message, and the resource's command line.
            Assert.Equal("4", span.Attributes[ResourceKeys.MaskedValues]);
        }
        var issue = await q.Query<Issue>().SingleAsync();
        Assert.Equal(2, issue.Count);
        Assert.DoesNotContain(Jwt, issue.Title);
        Assert.DoesNotContain(OtherJwt, issue.Title);
        Assert.All(spans, s => Assert.Equal(issue.Fingerprint, s.Fingerprint));
        // The identity values are resolved as sent, credential-shaped or not.
        var version = await q.Query<ServiceVersion>().SingleAsync();
        Assert.Equal(VersionWithKeyShape, version.VersionString);
    }

    [Fact]
    public async Task With_the_scan_off_span_fields_are_stored_as_sent()
    {
        await TraceEvaluator(credentialScan: null).DrainAsync();

        await using var q = _store.QuerySession();
        var spans = await q.Query<IngestedSpan>().ToListAsync();
        Assert.Equal(
            [$"POST /token/{Jwt}", $"POST /token/{OtherJwt}"],
            spans.Select(s => s.Name).Order(StringComparer.Ordinal));
        Assert.All(spans, s => Assert.False(s.Attributes.ContainsKey(ResourceKeys.MaskedValues)));
        // Each token made its own Issue.
        Assert.Equal(2, await q.Query<Issue>().CountAsync());
    }

    // Two failures of the same operation, each carrying a different token in its name, status and exception message.
    private IngestEvaluator TraceEvaluator(CredentialScan? credentialScan)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, "acme"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "api"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, VersionWithKeyShape));
        resource.Attributes.Add(Attr("process.command_line", "app --password=hunter2"));
        var scope = new ScopeSpans { Spans = { FailedSpan(Jwt, 1), FailedSpan(OtherJwt, 2) } };
        var payload = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { scope } } },
        }.ToByteArray();
        return new IngestEvaluator(_store, new LandedPayloadBucket(("traces", payload)), new MartenEventSink(_store),
            NullLogger<IngestEvaluator>.Instance, credentialScan: credentialScan);
    }

    private static Span FailedSpan(string jwt, byte id)
    {
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(Enumerable.Repeat(id, 16).ToArray()),
            SpanId = ByteString.CopyFrom(Enumerable.Repeat(id, 8).ToArray()),
            Name = $"POST /token/{jwt}",
            StartTimeUnixNano = 1000,
            EndTimeUnixNano = 2000,
            Status = new Status { Code = 2, Message = $"upstream rejected Bearer {jwt}" },
        };
        var exception = new Span.Types.Event { Name = ResourceKeys.ExceptionEventName };
        exception.Attributes.Add(Attr(ResourceKeys.ExceptionMessage, $"401 for Bearer {jwt}"));
        span.Events.Add(exception);
        return span;
    }

    // One item, as the collector batches it: an admitted resource and one for a project that does not exist.
    private IngestEvaluator Evaluator(CredentialScan? credentialScan)
    {
        var admitted = new LogRecord
        {
            TimeUnixNano = 2000,
            SeverityNumber = 17,
            SeverityText = "ERROR",
            Body = new AnyValue { StringValue = $"login failed for bob with {Jwt}" },
        };
        admitted.Attributes.Add(Attr("db.url", "postgres://app:s3cr3t@db/app"));
        admitted.Attributes.Add(Attr("db.password", "hunter2"));
        var ghost = new LogRecord { TimeUnixNano = 2000, Body = new AnyValue { StringValue = $"ghost login with {Jwt}" } };
        var payload = new LogsData
        {
            ResourceLogs = { ResourceLogs("acme", admitted), ResourceLogs("ghost", ghost) },
        }.ToByteArray();
        return new IngestEvaluator(_store, new LandedPayloadBucket(("logs", payload)), new MartenEventSink(_store),
            NullLogger<IngestEvaluator>.Instance, credentialScan: credentialScan);
    }

    private static ResourceLogs ResourceLogs(string project, LogRecord record)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, project));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "api"));
        return new ResourceLogs { Resource = resource, ScopeLogs = { new ScopeLogs { LogRecords = { record } } } };
    }

    private static KeyValue Attr(string key, string value) => new() { Key = key, Value = new AnyValue { StringValue = value } };
}
