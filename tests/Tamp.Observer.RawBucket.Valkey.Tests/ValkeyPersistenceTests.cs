using System.Text;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Tests.Shared;
using Testcontainers.Redis;
using Xunit;

namespace Tamp.Observer.RawBucket.Valkey.Tests;

/// <summary>
/// TOBS-132: the collector acknowledges a sender once its <c>XADD</c> succeeds, so Valkey has to keep undrained
/// entries across a restart. With the deployed settings (AOF on, fsync every second) a restart keeps them, the
/// consumer group, and what was delivered but not yet acknowledged; with persistence off, as before, it loses them all.
/// Each test runs its own Valkey, because it restarts it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ValkeyPersistenceTests
{
    // The flags deploy/compose.valkey.yml and the Helm chart run Valkey with.
    private static readonly string[] Aof = ["--appendonly", "yes", "--appendfsync", "everysec", "--save", ""];
    private static readonly string[] NoPersistence = ["--appendonly", "no", "--save", ""];

    [Fact]
    public async Task With_AOF_a_restart_keeps_undrained_and_unacknowledged_entries()
    {
        await using var valkey = new RedisBuilder(ValkeyFixture.Image).WithCommand(Aof).Build();
        await valkey.StartAsync();
        await WriteAsync(valkey.GetConnectionString(), 6);

        await using (var before = new ValkeyRawBucketReader(valkey.GetConnectionString()))
        {
            var batch = await before.ReadReadyAsync(4);
            await before.AcknowledgeAsync(batch[0]);
            await before.AcknowledgeAsync(batch[1]); // r2, r3 delivered and not acknowledged; r4, r5 never delivered
        }

        await RestartAsync(valkey);

        await using var after = new ValkeyRawBucketReader(valkey.GetConnectionString()) { RetryBackoff = TimeSpan.Zero };
        Assert.Equal(new[] { "r2", "r3", "r4", "r5" }, await DrainAsync(after));
    }

    [Fact]
    public async Task Without_persistence_a_restart_loses_every_undrained_entry()
    {
        // The control for the test above: the settings this replaced.
        await using var valkey = new RedisBuilder(ValkeyFixture.Image).WithCommand(NoPersistence).Build();
        await valkey.StartAsync();
        await WriteAsync(valkey.GetConnectionString(), 3);

        await RestartAsync(valkey);

        await using var after = new ValkeyRawBucketReader(valkey.GetConnectionString());
        Assert.Empty(await DrainAsync(after));
    }

    // Past the one-second fsync, then a stop and a start of the same container (same data directory).
    private static async Task RestartAsync(RedisContainer valkey)
    {
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        await valkey.StopAsync();
        await valkey.StartAsync();
    }

    private static async Task WriteAsync(string conn, int count)
    {
        await using var writer = new ValkeyRawBucketWriter(conn);
        for (var i = 0; i < count; i++)
            await writer.WriteAsync(new RawEnvelope { ReceiptId = $"r{i}", ReceivedAt = DateTimeOffset.UtcNow, Signal = "traces" },
                Encoding.UTF8.GetBytes($"payload-{i}"));
    }

    private static async Task<List<string>> DrainAsync(ValkeyRawBucketReader reader)
    {
        var drained = new List<string>();
        while (true)
        {
            var items = await reader.ReadReadyAsync(10);
            if (items.Count == 0)
                return drained;
            foreach (var item in items)
            {
                drained.Add(item.Envelope.ReceiptId);
                await reader.AcknowledgeAsync(item);
            }
        }
    }
}
