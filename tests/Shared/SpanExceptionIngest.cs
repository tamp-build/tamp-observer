using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Evaluator.Otlp;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// Drives the real evaluator over an exception recorded the OTel way, as a span event and with no
/// <c>exception.*</c> attributes on the span (TOBS-91), so the tier suites can read what the admit path actually
/// stored rather than a hand-built row. Linked into the suites that compare tiers.
/// </summary>
public static class SpanExceptionIngest
{
    public const string Type = "System.InvalidOperationException";
    public const string Message = "the cart is empty";
    public const string Stack =
        "System.InvalidOperationException: the cart is empty\n   at Shop.Cart.Checkout() in Cart.cs:line 42\n   at Shop.Api.Post()";

    /// <summary>What an admit produced: the project, the release the span was stamped with, and the Issue it formed.</summary>
    public sealed record Admitted(Guid ProjectId, Guid ServiceId, Guid VersionId, Issue Issue);

    /// <summary>
    /// Seeds a project under <paramref name="projectKey"/>, admits one Error span whose exception is carried only by
    /// an <c>exception</c> event (after an earlier, handled one), writes it through <paramref name="sink"/> and
    /// returns the Issue it formed.
    /// </summary>
    public static async Task<Admitted> AdmitEventOnlyErrorAsync(
        IDocumentStore store, IEventSink sink, string projectKey, long startUnixNano)
    {
        await using (var s = store.LightweightSession())
        {
            s.Store(new Project { Key = projectKey, Name = projectKey, CreatedAtUtc = DateTimeOffset.UtcNow });
            await s.SaveChangesAsync();
        }

        var span = new Span
        {
            TraceId = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            SpanId = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()[..8]),
            Name = "POST /checkout",
            Kind = 2,
            StartTimeUnixNano = (ulong)startUnixNano,
            EndTimeUnixNano = (ulong)(startUnixNano + 5_000_000),
            Status = new Status { Code = 2, Message = Message },
        };
        span.Attributes.Add(Attr("http.route", "/checkout"));
        span.Events.Add(Event(startUnixNano + 1_000_000,
            ("exception.type", "System.TimeoutException"), ("exception.message", "handled, retried"),
            ("exception.stacktrace", "System.TimeoutException: handled, retried\n   at Shop.Cart.Load()")));
        span.Events.Add(Event(startUnixNano + 4_000_000,
            ("exception.type", Type), ("exception.message", Message), ("exception.stacktrace", Stack)));

        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, projectKey));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "checkout-api"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "1.4.0"));
        resource.Attributes.Add(Attr(ResourceKeys.DeploymentEnvironment, "prod"));
        var data = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        };

        var bucket = new OneShotBucket("traces", data.ToByteArray());
        var stats = await new IngestEvaluator(store, bucket, sink, NullLogger<IngestEvaluator>.Instance).DrainAsync();
        if (stats != new DrainStats(Admitted: 1, Quarantined: 0))
            throw new InvalidOperationException($"expected one admitted event, got {stats}");

        await using var q = store.QuerySession();
        var project = await q.Query<Project>().SingleAsync(p => p.Key == projectKey);
        var issue = await q.Query<Issue>().SingleAsync(i => i.ProjectId == project.Id);
        var version = await q.Query<ServiceVersion>().SingleAsync(v => v.ProjectId == project.Id);
        return new Admitted(project.Id, issue.ServiceId, version.Id, issue);
    }

    private static Span.Types.Event Event(long timeUnixNano, params (string Key, string Value)[] attributes)
    {
        var e = new Span.Types.Event { Name = "exception", TimeUnixNano = (ulong)timeUnixNano };
        foreach (var (key, value) in attributes)
            e.Attributes.Add(Attr(key, value));
        return e;
    }

    private static KeyValue Attr(string key, string value) =>
        new() { Key = key, Value = new AnyValue { StringValue = value } };

    /// <summary>A raw bucket holding one landed payload until it is acknowledged.</summary>
    private sealed class OneShotBucket(string signal, byte[] payload) : IRawBucketReader
    {
        private readonly List<RawBucketItem> _items =
        [
            new(new RawEnvelope
            {
                ReceiptId = Guid.NewGuid().ToString("N"),
                ReceivedAt = DateTimeOffset.UtcNow,
                Source = "otlp",
                Signal = signal,
                Format = "otlp-proto",
                PayloadBytes = payload.Length,
            }, payload, new object()),
        ];

        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<RawBucketItem>>(_items.Take(maxItems).ToList());

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default)
        {
            _items.Remove(item);
            return Task.CompletedTask;
        }
    }
}
