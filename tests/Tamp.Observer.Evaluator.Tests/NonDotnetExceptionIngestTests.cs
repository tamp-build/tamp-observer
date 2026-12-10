using System.Text.Json;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Tamp.Observer.Domain;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.RawBucket.FileSpool;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-243 through the real pipeline: OTLP bytes landed on the spool, drained by the evaluator into Postgres. Per
/// language, an exception recorded the SDK way (a span <c>exception</c> event), the same bug after a redeploy, and its
/// log record land on one Issue, titled by type and throw site; the same type thrown elsewhere is a second Issue; and
/// every stored occurrence carries its Issue's fingerprint.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NonDotnetExceptionIngestTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private string _spoolDir = null!;
    private int _spanId;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _spoolDir = Path.Combine(Path.GetTempPath(), "tobs-spool-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_spoolDir);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
        try { Directory.Delete(_spoolDir, recursive: true); } catch { /* best effort */ }
    }

    [Theory]
    [InlineData("java", @"^java\.lang\.IllegalStateException in OrderService\.ship$")]
    [InlineData("python", @"^orders\.service\.OrderNotFound in ship$")]
    [InlineData("node", @"^TypeError in computeTotals$")]
    // A Go error is titled by a sample message, from whichever occurrence the spool drained first.
    [InlineData("go", @"^ship order (1042|77): load: sql: no rows in result set$")]
    public async Task One_bug_is_one_issue_and_another_throw_site_is_another(string language, string titlePattern)
    {
        var (first, redeployed, otherSite) = language switch
        {
            "java" => (NonDotnetExceptions.Java(), NonDotnetExceptions.Java(shipLine: 93, orderId: "77"), NonDotnetExceptions.Java(otherSite: true)),
            "python" => (NonDotnetExceptions.Python(), NonDotnetExceptions.Python(raiseLine: 52, orderId: "77"), NonDotnetExceptions.Python(otherSite: true)),
            "node" => (NonDotnetExceptions.Node(), NonDotnetExceptions.Node(line: 26, property: "subtotal"), NonDotnetExceptions.Node(otherSite: true)),
            _ => (NonDotnetExceptions.Go(), NonDotnetExceptions.Go(line: 61, orderId: "77"), NonDotnetExceptions.Go(otherSite: true)),
        };
        await SeedProjectAsync("acme");
        var service = "orders-" + language;

        LandSpan(service, first);
        LandSpan(service, redeployed);
        LandLog(service, first);
        LandSpan(service, otherSite);

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(4, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        var issues = await q.Query<Issue>().ToListAsync();
        Assert.Equal(2, issues.Count);
        Assert.All(issues, i => Assert.Equal(first.Type, i.ErrorType));
        var bug = Assert.Single(issues, i => i.Count == 3);
        var other = Assert.Single(issues, i => i.Count == 1);
        Assert.Matches(titlePattern, bug.Title);
        Assert.NotEqual(bug.Fingerprint, other.Fingerprint);

        var spans = await q.Query<IngestedSpan>().ToListAsync();
        var logs = await q.Query<IngestedLog>().ToListAsync();
        Assert.Equal(2, spans.Count(s => s.Fingerprint == bug.Fingerprint));
        Assert.Equal(bug.Fingerprint, Assert.Single(logs).Fingerprint);
        Assert.Equal(other.Fingerprint, Assert.Single(spans, s => s.Fingerprint != bug.Fingerprint).Fingerprint);
    }

    // TOBS-245: a nested Java exception is OrderService.ShipmentRejected on its span and OrderService$ShipmentRejected
    // from a log appender that wrote getName(); an anonymous one has no exception.type at all, and is typed by the
    // class its stack names. Each lands on one Issue, span and log together.
    [Fact]
    public async Task Java_nested_and_anonymous_exceptions_land_span_and_log_on_one_issue()
    {
        await SeedProjectAsync("acme");
        const string service = "orders-java";

        LandSpan(service, NonDotnetExceptions.JavaNested());
        LandLog(service, NonDotnetExceptions.JavaNested(binaryName: true));
        LandSpan(service, NonDotnetExceptions.JavaAnonymous());
        LandLog(service, NonDotnetExceptions.JavaAnonymous(classNumber: 2, line: 95, orderId: "77"));

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(4, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        var issues = await q.Query<Issue>().ToListAsync();
        Assert.Equal(2, issues.Count);
        Assert.All(issues, i => Assert.Equal(2, i.Count));
        var nested = Assert.Single(issues, i => i.ErrorType!.Contains("ShipmentRejected", StringComparison.Ordinal));
        var anonymous = Assert.Single(issues, i => i != nested);
        Assert.Matches(@"^com\.example\.orders\.OrderService[.$]ShipmentRejected in OrderService\$CarrierClient\.book$", nested.Title);
        Assert.Matches(@"^com\.example\.orders\.OrderService\$[12] in OrderService\.ship$", anonymous.Title);

        var spans = await q.Query<IngestedSpan>().ToListAsync();
        var logs = await q.Query<IngestedLog>().ToListAsync();
        var expected = new[] { anonymous.Fingerprint, nested.Fingerprint }.Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, spans.Select(s => s.Fingerprint!).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(expected, logs.Select(l => l.Fingerprint!).Order(StringComparer.Ordinal).ToArray());
    }

    // TOBS-247: a Go program's crash collected from its stderr is a log whose body is the runtime's dump, with no
    // exception.* attributes. Two crashes of one bug land on the Issue the same panic recovered and recorded on a span
    // does; a panic(string) crash is an Issue of its own, titled by its message.
    [Fact]
    public async Task Go_crash_dumps_in_log_bodies_land_on_issues_by_type_site_and_message()
    {
        await SeedProjectAsync("acme");
        const string service = "orders-go";

        LandSpan(service, NonDotnetExceptions.GoPanic());
        LandCrashLog(service, NonDotnetExceptions.GoCrashIndexOutOfRange());
        LandCrashLog(service, NonDotnetExceptions.GoCrashIndexOutOfRange(line: 48, index: 9, goRun: true));
        LandCrashLog(service, NonDotnetExceptions.GoCrashPanicString());

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(4, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        var issues = await q.Query<Issue>().ToListAsync();
        Assert.Equal(2, issues.Count);
        var bounds = Assert.Single(issues, i => i.ErrorType == "runtime.boundsError");
        var panic = Assert.Single(issues, i => i.ErrorType == "panic");
        Assert.Equal(3, bounds.Count);
        Assert.Equal("runtime.boundsError in pricing.Discount", bounds.Title);
        Assert.Equal(1, panic.Count);
        Assert.Equal("order 1042 has no line items", panic.Title);

        var logs = await q.Query<IngestedLog>().ToListAsync();
        Assert.Equal(2, logs.Count(l => l.Fingerprint == bounds.Fingerprint));
        Assert.Equal(1, logs.Count(l => l.Fingerprint == panic.Fingerprint));
        Assert.Equal(bounds.Fingerprint, Assert.Single(await q.Query<IngestedSpan>().ToListAsync()).Fingerprint);
    }

    // TOBS-248: a Go fatal error collected from stderr lands on an Issue of its class and site, a rerun with other
    // frame addresses included; and the Issue's detail, read from the latest occurrence, is the type, message and
    // stack its log body gives, a panic's (TOBS-247) as well.
    [Fact]
    public async Task Go_fatal_errors_in_log_bodies_land_on_issues_by_class_and_site_and_the_detail_reads_the_body()
    {
        await SeedProjectAsync("acme");
        const string service = "orders-go";

        LandCrashLog(service, NonDotnetExceptions.GoFatalStackOverflow());
        LandCrashLog(service, NonDotnetExceptions.GoFatalStackOverflow(line: 21, sp: "0xc0201a7d28", fp: "0xc0201a7d38"));
        LandCrashLog(service, NonDotnetExceptions.GoFatalDeadlock(goRun: true));
        LandCrashLog(service, NonDotnetExceptions.GoCrashPanicString());

        var evaluator = new IngestEvaluator(_store, new FileSpoolRawBucketReader(_spoolDir), new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance);
        Assert.Equal(4, (await evaluator.DrainAsync()).Admitted);

        await using var q = _store.QuerySession();
        var issues = await q.Query<Issue>().ToListAsync();
        Assert.Equal(3, issues.Count);
        var overflow = Assert.Single(issues, i => i.ErrorType == "fatal error: stack overflow");
        var deadlock = Assert.Single(issues, i => i.ErrorType == "fatal error: deadlock");
        var panic = Assert.Single(issues, i => i.ErrorType == "panic");
        Assert.Equal(2, overflow.Count);
        Assert.Equal("fatal error: stack overflow in catalog.(*Node).depth", overflow.Title);
        Assert.Equal("fatal error: deadlock in importer.(*Pipeline).Wait", deadlock.Title);

        var reads = new MartenObservabilityStore(_store, _conn);
        var detail = await reads.GetLatestExceptionAsync(overflow.ProjectId, overflow.Fingerprint);
        Assert.Equal(("fatal error: stack overflow", "stack overflow"), (detail!.Type, detail.Message));
        Assert.StartsWith("goroutine 1 gp=0xc0000021c0 m=0 mp=0x5c3a20 [running]:\n", detail.Stacktrace);
        Assert.DoesNotContain(" fp=", detail.Stacktrace, StringComparison.Ordinal);

        detail = await reads.GetLatestExceptionAsync(deadlock.ProjectId, deadlock.Fingerprint);
        Assert.Equal(GoCrash.Parse(NonDotnetExceptions.GoFatalDeadlock()), new GoCrash(detail!.Type!, detail.Message!, detail.Stacktrace));

        detail = await reads.GetLatestExceptionAsync(panic.ProjectId, panic.Fingerprint);
        Assert.Equal(GoCrash.Parse(NonDotnetExceptions.GoCrashPanicString()), new GoCrash(detail!.Type!, detail.Message!, detail.Stacktrace));
    }

    private void LandSpan(string service, ExceptionFixture exception)
    {
        var id = ++_spanId;
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(Enumerable.Repeat((byte)id, 16).ToArray()),
            SpanId = ByteString.CopyFrom(Enumerable.Repeat((byte)id, 8).ToArray()),
            Name = "POST /orders/ship",
            Kind = Span.Types.SpanKind.Server,
            StartTimeUnixNano = (ulong)(1000 * id),
            EndTimeUnixNano = (ulong)(1000 * id + 100),
            Status = new Status { Code = Status.Types.StatusCode.Error, Message = exception.Message },
        };
        // Every SDK records an exception as a span event named "exception" (ADR 0015 section 6).
        var e = new Span.Types.Event { Name = "exception", TimeUnixNano = (ulong)(1000 * id + 50) };
        e.Attributes.AddRange(ExceptionAttributes(exception));
        span.Events.Add(e);
        var data = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = Resource(service), ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        };
        Land("traces", data.ToByteArray());
    }

    private void LandLog(string service, ExceptionFixture exception)
    {
        var record = new LogRecord
        {
            TimeUnixNano = 5000,
            SeverityNumber = SeverityNumber.Error,
            SeverityText = "ERROR",
            Body = new AnyValue { StringValue = "request failed" },
        };
        record.Attributes.AddRange(ExceptionAttributes(exception));
        var data = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = Resource(service), ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        };
        Land("logs", data.ToByteArray());
    }

    // A log collected from stderr: the crash dump is the body, and there are no exception.* attributes.
    private void LandCrashLog(string service, string body)
    {
        var record = new LogRecord
        {
            TimeUnixNano = 5000,
            SeverityNumber = SeverityNumber.Error,
            SeverityText = "ERROR",
            Body = new AnyValue { StringValue = body },
        };
        var data = new LogsData
        {
            ResourceLogs = { new ResourceLogs { Resource = Resource(service), ScopeLogs = { new ScopeLogs { LogRecords = { record } } } } },
        };
        Land("logs", data.ToByteArray());
    }

    private static IEnumerable<KeyValue> ExceptionAttributes(ExceptionFixture exception)
    {
        if (exception.Type is not null)
            yield return Attr(ResourceKeys.ExceptionType, exception.Type);
        yield return Attr(ResourceKeys.ExceptionMessage, exception.Message);
        if (exception.Stacktrace is not null)
            yield return Attr(ResourceKeys.ExceptionStacktrace, exception.Stacktrace);
    }

    private async Task SeedProjectAsync(string key)
    {
        await using var s = _store.LightweightSession();
        s.Store(new Project { Key = key, Name = key, CreatedAtUtc = DateTimeOffset.UtcNow });
        await s.SaveChangesAsync();
    }

    private static Resource Resource(string service)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, "acme"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, service));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "v1"));
        resource.Attributes.Add(Attr(ResourceKeys.DeploymentEnvironment, "prod"));
        return resource;
    }

    private static KeyValue Attr(string key, string value) =>
        new() { Key = key, Value = new AnyValue { StringValue = value } };

    private void Land(string signal, byte[] payload)
    {
        var id = Guid.NewGuid().ToString("N");
        var payloadName = $"{id}.{signal}.otlp";
        File.WriteAllBytes(Path.Combine(_spoolDir, payloadName), payload);
        var env = new RawEnvelope
        {
            ReceiptId = id,
            ReceivedAt = DateTimeOffset.UtcNow,
            Source = "otlp",
            Signal = signal,
            Format = "otlp-proto",
            PayloadFile = payloadName,
            PayloadBytes = payload.Length,
        };
        // Envelope last, mirroring the exporter's completeness ordering.
        File.WriteAllBytes(Path.Combine(_spoolDir, $"{id}.{signal}.json"), JsonSerializer.SerializeToUtf8Bytes(env));
    }
}
