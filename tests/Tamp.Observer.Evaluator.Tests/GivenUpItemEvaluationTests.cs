using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator.Otlp;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-132: a raw-bucket item that fails the evaluator on every delivery must not block the bucket. The evaluator
/// tells a bucket that redelivers why an item failed, and quarantines an item the bucket has given up on with the
/// bucket's reason, without evaluating it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class GivenUpItemEvaluationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task An_item_the_bucket_gave_up_on_is_quarantined_with_its_reason_and_never_evaluated()
    {
        await SeedProjectAsync("acme");
        const string reason = "delivered 11 times without being consumed (limit 10); last error: InvalidOperationException: boom";
        var bucket = new ListBucket(
            new RawBucketItem(Envelope("given-up"), Traces("acme"), "h1", reason),
            new RawBucketItem(Envelope("fine"), Traces("acme"), "h2"));
        var sink = new CountingSink(new MartenEventSink(_store));

        var stats = await new IngestEvaluator(_store, bucket, sink, NullLogger<IngestEvaluator>.Instance).DrainAsync();

        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 1), stats);
        Assert.Equal(new object[] { "h1", "h2" }, bucket.Acknowledged);
        Assert.Equal(1, sink.Writes); // only the item behind it was written
        await using var q = _store.QuerySession();
        var quarantined = await q.Query<QuarantinedEvent>().SingleAsync();
        Assert.Equal("given-up", quarantined.ReceiptId);
        Assert.Equal(reason, quarantined.Reason);
    }

    [Fact]
    public async Task A_failure_is_recorded_with_the_bucket_and_the_item_is_left_unacknowledged()
    {
        await SeedProjectAsync("acme");
        var bucket = new ListBucket(new RawBucketItem(Envelope("r1"), Traces("acme"), "h1"));
        var evaluator = new IngestEvaluator(_store, bucket, new FailingSink(), NullLogger<IngestEvaluator>.Instance);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => evaluator.DrainAsync());

        var (item, error, transient) = Assert.Single(bucket.Failures);
        Assert.Equal("h1", item.Handle);
        Assert.Same(thrown, error);
        Assert.False(transient); // an error the store did not call transient counts towards quarantine (TOBS-133)
        Assert.Empty(bucket.Acknowledged); // stays in the bucket, to be delivered again
    }

    private async Task SeedProjectAsync(string key)
    {
        await using var s = _store.LightweightSession();
        s.Store(new Project { Key = key, Name = key, CreatedAtUtc = DateTimeOffset.UtcNow });
        await s.SaveChangesAsync();
    }

    private static RawEnvelope Envelope(string receiptId) => new()
    {
        ReceiptId = receiptId,
        ReceivedAt = DateTimeOffset.UtcNow,
        Source = "otlp",
        Signal = "traces",
        Format = "otlp-proto",
    };

    private static byte[] Traces(string projectKey)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, projectKey));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "api"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "1.0"));
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
            Name = "GET /",
            Kind = 2,
            StartTimeUnixNano = 1000,
            EndTimeUnixNano = 1250,
            Status = new Status { Code = 1 },
        };
        return new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        }.ToByteArray();
    }

    private static KeyValue Attr(string key, string value) =>
        new() { Key = key, Value = new AnyValue { StringValue = value } };

    // Hands out its items once, records acknowledgements and failures.
    private sealed class ListBucket(params RawBucketItem[] items) : IRawBucketReader, IRawBucketFailureRecorder
    {
        private bool _read;
        public List<object> Acknowledged { get; } = [];
        public List<(RawBucketItem Item, Exception Error, bool Transient)> Failures { get; } = [];

        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default)
        {
            IReadOnlyList<RawBucketItem> result = _read ? [] : items;
            _read = true;
            return Task.FromResult(result);
        }

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default)
        {
            Acknowledged.Add(item.Handle);
            return Task.CompletedTask;
        }

        public Task RecordFailureAsync(RawBucketItem item, Exception error, bool transient, CancellationToken ct = default)
        {
            Failures.Add((item, error, transient));
            return Task.CompletedTask;
        }
    }

    private sealed class CountingSink(IEventSink inner) : IEventSink
    {
        public bool WritesTelemetryTier => inner.WritesTelemetryTier;
        public int Writes { get; private set; }

        public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            await inner.WriteAsync(batch, ct);
            Writes++;
        }
    }

    private sealed class FailingSink : IEventSink
    {
        public bool WritesTelemetryTier => false;
        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default) =>
            throw new InvalidOperationException("the telemetry store is down");
    }
}
