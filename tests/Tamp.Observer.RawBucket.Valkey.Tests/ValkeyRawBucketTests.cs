using System.Text;
using StackExchange.Redis;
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
public sealed class ValkeyRawBucketTests(ValkeyFixture valkey) : IClassFixture<ValkeyFixture>, IDisposable
{
    private readonly string _conn = valkey.ConnectionString;

    public void Dispose() => _mux?.Dispose();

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
        // Claiming on every pass too: its sweep meets the lost stream first (TOBS-132).
        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream) { ClaimInterval = TimeSpan.Zero };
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

    [Fact]
    public async Task A_reader_abandoned_mid_batch_loses_nothing_to_its_successor()
    {
        // TOBS-132: the reader only read new entries, so a batch the evaluator was killed in the middle of stayed
        // delivered but unacknowledged for good. The successor, under the same (default) consumer name, gets it back.
        var stream = NewStream();
        await WriteAsync(stream, 20);

        var crashed = new ValkeyRawBucketReader(_conn, streamKey: stream);
        var batch = await crashed.ReadReadyAsync(20);
        Assert.Equal(20, batch.Count);
        for (var i = 0; i < 5; i++)
            await crashed.AcknowledgeAsync(batch[i]);
        await crashed.DisposeAsync(); // killed: r5..r19 were handed out and never acknowledged

        await using var successor = new ValkeyRawBucketReader(_conn, streamKey: stream) { RetryBackoff = TimeSpan.Zero };
        Assert.Equal(Ids(5, 15), await DrainAsync(successor, batchSize: 4));
        Assert.Equal(0, await Db.StreamLengthAsync(stream));
    }

    [Fact]
    public async Task Entries_after_a_failure_are_redelivered_in_order_before_new_ones()
    {
        var stream = NewStream();
        await WriteAsync(stream, 5);
        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream) { RetryBackoff = TimeSpan.Zero };

        var first = await reader.ReadReadyAsync(10);
        await reader.AcknowledgeAsync(first[0]);
        await reader.AcknowledgeAsync(first[1]); // then the evaluator fails on r2
        await WriteAsync(stream, 2, from: 5);

        var again = await reader.ReadReadyAsync(10);
        Assert.Equal(Ids(2, 3), again.Select(i => i.Envelope.ReceiptId));
        foreach (var item in again)
            await reader.AcknowledgeAsync(item);
        Assert.Equal(Ids(5, 2), await DrainAsync(reader));
    }

    [Fact]
    public async Task Entries_left_pending_by_a_consumer_that_is_gone_are_claimed_once_idle()
    {
        // A consumer named after an old pod or container holds entries nobody will acknowledge. They are claimed once
        // they have been idle for the claim time, and the consumer, now empty, is removed from the group.
        var stream = NewStream();
        await WriteAsync(stream, 10);
        var gone = new ValkeyRawBucketReader(_conn, streamKey: stream, consumerName: "old-pod-7f9c");
        var batch = await gone.ReadReadyAsync(10);
        await gone.AcknowledgeAsync(batch[0]);
        await gone.DisposeAsync();

        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream)
        {
            ClaimIdle = TimeSpan.FromMilliseconds(500),
            ClaimInterval = TimeSpan.Zero,
            RetryBackoff = TimeSpan.Zero,
        };
        Assert.Empty(await reader.ReadReadyAsync(10)); // not idle long enough: still the other consumer's

        await Task.Delay(TimeSpan.FromMilliseconds(700));
        Assert.Equal(Ids(1, 9), await DrainAsync(reader));

        await Task.Delay(TimeSpan.FromMilliseconds(700));
        Assert.Empty(await reader.ReadReadyAsync(10));
        var consumers = await Db.StreamConsumerInfoAsync(stream, ValkeyStream.DefaultConsumerGroup);
        Assert.Equal(ValkeyStream.DefaultConsumerName, Assert.Single(consumers).Name.ToString());
    }

    [Fact]
    public async Task An_entry_that_keeps_failing_is_handed_out_for_quarantine_after_the_delivery_limit()
    {
        var stream = NewStream();
        await WriteAsync(stream, 3);
        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream)
        {
            MaxDeliveries = 3,
            RetryBackoff = TimeSpan.Zero,
        };

        for (var delivery = 1; delivery <= 3; delivery++)
        {
            var items = await reader.ReadReadyAsync(10);
            Assert.Equal(Ids(0, 3), items.Select(i => i.Envelope.ReceiptId));
            Assert.All(items, i => Assert.Null(i.QuarantineReason));
            // The evaluator fails on r0 and stops: nothing in the batch is acknowledged.
            await reader.RecordFailureAsync(items[0], new InvalidOperationException($"failure {delivery}"), transient: false);
        }

        var last = await reader.ReadReadyAsync(10);
        Assert.Equal(Ids(0, 3), last.Select(i => i.Envelope.ReceiptId));
        Assert.NotNull(last[0].QuarantineReason);
        Assert.Contains("delivered 4 times", last[0].QuarantineReason);
        Assert.Contains("InvalidOperationException: failure 3", last[0].QuarantineReason);
        Assert.All(last.Skip(1), i => Assert.Null(i.QuarantineReason));

        // Only the entry that was failing was charged for it; the ones behind it are still on their first delivery.
        var pending = await Db.StreamPendingMessagesAsync(stream, ValkeyStream.DefaultConsumerGroup, 10, ValkeyStream.DefaultConsumerName);
        Assert.Equal(new[] { 4, 1, 1 }, pending.Select(p => p.DeliveryCount));

        foreach (var item in last)
            await reader.AcknowledgeAsync(item);
        Assert.Empty(await reader.ReadReadyAsync(10));
        Assert.False(await Db.KeyExistsAsync($"{stream}:error:{last[0].Handle}"));
    }

    /// <summary>TOBS-133: a transient failure (the store unreachable or timed out) is redelivered without raising the
    /// entry's delivery count, so an outage of any length never quarantines it; failures that are not transient still
    /// count, and the quarantine reason names the last one.</summary>
    [Fact]
    public async Task Transient_failures_are_redelivered_without_counting_against_the_entry()
    {
        var stream = NewStream();
        await WriteAsync(stream, 2);
        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream) { MaxDeliveries = 2, RetryBackoff = TimeSpan.Zero };

        for (var outage = 0; outage < 6; outage++)
        {
            var items = await reader.ReadReadyAsync(10);
            Assert.Equal(Ids(0, 2), items.Select(i => i.Envelope.ReceiptId));
            Assert.All(items, i => Assert.Null(i.QuarantineReason));
            await reader.RecordFailureAsync(items[0], new TimeoutException("the store did not answer"), transient: true);
        }
        var pending = await Db.StreamPendingMessagesAsync(stream, ValkeyStream.DefaultConsumerGroup, 10, ValkeyStream.DefaultConsumerName);
        Assert.Equal(new[] { 1, 1 }, pending.Select(p => p.DeliveryCount));

        // Two failures that are not transient: the second delivery counts, the third is past the limit.
        var counted = await reader.ReadReadyAsync(10);
        await reader.RecordFailureAsync(counted[0], new InvalidOperationException("refused 1"), transient: false);
        counted = await reader.ReadReadyAsync(10);
        Assert.Null(counted[0].QuarantineReason);
        await reader.RecordFailureAsync(counted[0], new InvalidOperationException("refused 2"), transient: false);
        var given = await reader.ReadReadyAsync(10);
        Assert.Contains("delivered 3 times", given[0].QuarantineReason);
        Assert.Contains("InvalidOperationException: refused 2", given[0].QuarantineReason);
        Assert.Null(given[1].QuarantineReason);

        foreach (var item in given)
            await reader.AcknowledgeAsync(item);
        Assert.False(await Db.KeyExistsAsync($"{stream}:transient:{given[0].Handle}"));
    }

    /// <summary>TOBS-133: the transient mark covers one redelivery only. If the evaluator is then killed while handling
    /// the entry (no failure recorded), that delivery counts as before.</summary>
    [Fact]
    public async Task A_delivery_after_a_transient_failure_that_is_never_finished_still_counts()
    {
        var stream = NewStream();
        await WriteAsync(stream, 1);
        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream) { RetryBackoff = TimeSpan.Zero };

        var first = Assert.Single(await reader.ReadReadyAsync(10));
        await reader.RecordFailureAsync(first, new TimeoutException("the store did not answer"), transient: true);
        Assert.Single(await reader.ReadReadyAsync(10)); // not counted; the evaluator then dies without recording
        Assert.Single(await reader.ReadReadyAsync(10)); // counted

        var pending = await Db.StreamPendingMessagesAsync(stream, ValkeyStream.DefaultConsumerGroup, 10, ValkeyStream.DefaultConsumerName);
        Assert.Equal(2, Assert.Single(pending).DeliveryCount);
    }

    [Fact]
    public async Task An_entry_that_stopped_the_reader_without_an_error_says_so()
    {
        var stream = NewStream();
        await WriteAsync(stream, 1);
        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream) { MaxDeliveries = 1, RetryBackoff = TimeSpan.Zero };

        Assert.Null(Assert.Single(await reader.ReadReadyAsync(10)).QuarantineReason);
        var given = Assert.Single(await reader.ReadReadyAsync(10));
        Assert.Contains("none recorded", given.QuarantineReason);
    }

    [Fact]
    public async Task A_failed_entry_waits_out_its_backoff_and_holds_back_the_entries_behind_it()
    {
        var stream = NewStream();
        await WriteAsync(stream, 2);
        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream) { RetryBackoff = TimeSpan.FromHours(1) };

        Assert.Equal(2, (await reader.ReadReadyAsync(10)).Count); // the evaluator fails on r0
        await WriteAsync(stream, 1, from: 2);

        // Arrival order (ADR 0008): nothing overtakes r0 while it waits.
        Assert.Empty(await reader.ReadReadyAsync(10));
    }

    [Fact]
    public async Task A_malformed_entry_is_handed_out_for_quarantine_instead_of_blocking()
    {
        var stream = NewStream();
        await Db.StreamAddAsync(stream, [new NameValueEntry(ValkeyStream.PayloadField, "no envelope")]);
        await Db.StreamAddAsync(stream,
        [
            new NameValueEntry(ValkeyStream.EnvelopeField, "{not json"),
            new NameValueEntry(ValkeyStream.PayloadField, "bad envelope"),
        ]);
        await WriteAsync(stream, 1);
        await using var reader = new ValkeyRawBucketReader(_conn, streamKey: stream);

        var items = await reader.ReadReadyAsync(10);
        Assert.Equal(3, items.Count);
        Assert.Contains("malformed stream entry", items[0].QuarantineReason);
        Assert.Contains("has no 'envelope' field", items[0].QuarantineReason);
        Assert.StartsWith("valkey-", items[0].Envelope.ReceiptId);
        Assert.Contains("not valid JSON", items[1].QuarantineReason);
        Assert.Null(items[2].QuarantineReason);
        Assert.Equal("r0", items[2].Envelope.ReceiptId);

        foreach (var item in items)
            await reader.AcknowledgeAsync(item);
        Assert.Empty(await reader.ReadReadyAsync(10));
        Assert.Equal(0, await Db.StreamLengthAsync(stream));
    }

    private IDatabase Db => (_mux ??= ConnectionMultiplexer.Connect(_conn)).GetDatabase();
    private ConnectionMultiplexer? _mux;

    private static string NewStream() => $"test.{Guid.NewGuid():N}";

    private static IEnumerable<string> Ids(int from, int count) => Enumerable.Range(from, count).Select(i => $"r{i}");

    private async Task WriteAsync(string stream, int count, int from = 0)
    {
        await using var writer = new ValkeyRawBucketWriter(_conn, streamKey: stream);
        for (var i = from; i < from + count; i++)
            await writer.WriteAsync(Envelope($"r{i}", "traces"), Encoding.UTF8.GetBytes($"payload-{i}"));
    }

    // Read and acknowledge until a pass hands out nothing, as the evaluator does; returns the receipt ids in order.
    private static async Task<List<string>> DrainAsync(ValkeyRawBucketReader reader, int batchSize = 10)
    {
        var drained = new List<string>();
        while (true)
        {
            var items = await reader.ReadReadyAsync(batchSize);
            if (items.Count == 0)
                return drained;
            foreach (var item in items)
            {
                drained.Add(item.Envelope.ReceiptId);
                await reader.AcknowledgeAsync(item);
            }
        }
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
