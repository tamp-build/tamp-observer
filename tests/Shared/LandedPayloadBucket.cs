using Tamp.Observer.RawBucket.Abstractions;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// A raw bucket holding landed OTLP payloads, delivered in the order they landed, until each is acknowledged. Lets the
/// tier suites drive the real evaluator over bytes without a spool on disk.
/// </summary>
public sealed class LandedPayloadBucket : IRawBucketReader
{
    private readonly List<RawBucketItem> _items;

    public LandedPayloadBucket(params (string Signal, byte[] Payload)[] payloads) =>
        _items = [.. payloads.Select(p => new RawBucketItem(new RawEnvelope
        {
            ReceiptId = Guid.NewGuid().ToString("N"),
            ReceivedAt = DateTimeOffset.UtcNow,
            Source = "otlp",
            Signal = p.Signal,
            Format = "otlp-proto",
            PayloadBytes = p.Payload.Length,
        }, p.Payload, new object()))];

    public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<RawBucketItem>>(_items.Take(maxItems).ToList());

    public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default)
    {
        _items.Remove(item);
        return Task.CompletedTask;
    }
}
