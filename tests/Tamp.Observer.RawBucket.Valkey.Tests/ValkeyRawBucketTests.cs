using System.Text;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.RawBucket.Valkey.Tests;

/// <summary>
/// Proves the Valkey Streams high tier of the raw-bucket dial (ADR 0004 section 2) behind the same
/// IRawBucketReader interface as the file-spool floor: events written by the landing writer are drained
/// in arrival order via a consumer group, and acknowledging removes them. Runs against a real Valkey
/// via Testcontainers.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ValkeyRawBucketTests(ValkeyFixture valkey) : IClassFixture<ValkeyFixture>
{
    private readonly string _conn = valkey.ConnectionString;

    [Fact]
    public async Task Round_trips_in_arrival_order_then_acks()
    {
        await using (var writer = new ValkeyRawBucketWriter(_conn))
        {
            await writer.WriteAsync(Envelope("r1", "traces"), Encoding.UTF8.GetBytes("payload-1"));
            await writer.WriteAsync(Envelope("r2", "logs"), Encoding.UTF8.GetBytes("payload-2"));
        }

        await using var reader = new ValkeyRawBucketReader(_conn);

        var items = await reader.ReadReadyAsync(10);
        Assert.Equal(2, items.Count);
        Assert.Equal("r1", items[0].Envelope.ReceiptId);
        Assert.Equal("traces", items[0].Envelope.Signal);
        Assert.Equal("payload-1", Encoding.UTF8.GetString(items[0].Payload));
        Assert.Equal("r2", items[1].Envelope.ReceiptId);
        Assert.Equal("payload-2", Encoding.UTF8.GetString(items[1].Payload));

        foreach (var item in items)
            await reader.AcknowledgeAsync(item);

        // After ack the entries are removed; nothing left undelivered.
        var again = await reader.ReadReadyAsync(10);
        Assert.Empty(again);
    }

    [Fact]
    public async Task A_consumer_group_lost_by_the_server_is_recreated_without_a_restart()
    {
        // The lab evaluator logged NOGROUP on every pass after its Valkey lost the group: the reader only created it
        // when it first connected. Losing the stream key (a restart without persistence) must not stall the drain.
        const string stream = "test.nogroup";
        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream);
        Assert.Empty(await reader.ReadReadyAsync(10)); // connects and creates the group

        await using (var mux = await StackExchange.Redis.ConnectionMultiplexer.ConnectAsync(_conn))
            await mux.GetDatabase().KeyDeleteAsync(stream);
        await using (var writer = new ValkeyRawBucketWriter(_conn, streamKey: stream))
            await writer.WriteAsync(Envelope("after-loss", "traces"), Encoding.UTF8.GetBytes("payload"));

        var items = await reader.ReadReadyAsync(10);
        Assert.Equal("after-loss", Assert.Single(items).Envelope.ReceiptId);
        await reader.AcknowledgeAsync(items[0]);
        Assert.Empty(await reader.ReadReadyAsync(10));
    }

    private static RawEnvelope Envelope(string receiptId, string signal) => new()
    {
        ReceiptId = receiptId,
        ReceivedAt = DateTimeOffset.UtcNow,
        Source = "otlp",
        Signal = signal,
        Format = "otlp-proto",
        PayloadBytes = 9,
    };
}
