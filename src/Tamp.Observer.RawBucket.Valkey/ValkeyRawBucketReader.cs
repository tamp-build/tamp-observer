using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Tamp.Observer.RawBucket.Abstractions;

namespace Tamp.Observer.RawBucket.Valkey;

/// <summary>
/// The high-tier raw-bucket provider (ADR 0004 section 2): drains a Valkey Stream with a consumer group
/// (<c>XREADGROUP</c>), delivering entries oldest-first (stream IDs are time-ordered, so arrival order holds,
/// ADR 0008). Acknowledging does <c>XACK</c> + <c>XDEL</c> so the stream does not grow unbounded. At-least-once: an
/// entry stays pending until acknowledged.
/// <para>
/// Every read pass first redelivers this consumer's own pending entries (TOBS-132): entries handed out and never
/// acknowledged, because the evaluator failed part way through a batch or was killed. Only when none are pending does
/// it read new entries (<c>&gt;</c>). Every <see cref="ClaimInterval"/> it also claims entries another consumer has
/// left pending for longer than <see cref="ClaimIdle"/> (a consumer that no longer runs, for example one named after
/// an old pod), and removes other consumers that hold nothing and have been idle as long.
/// </para>
/// <para>
/// Poison handling. The consumer works through a batch in order and acknowledges each entry before the next, so the
/// oldest pending entry is the one it was on when it stopped. Each redelivery counts against that entry alone (an
/// <c>XCLAIM</c> of it, which raises its delivery count), and waits out an exponential backoff first
/// (<see cref="RetryBackoff"/> doubling to <see cref="MaxRetryBackoff"/>), so a short outage of a downstream store does
/// not use up the count in seconds. The entries behind it are redelivered without being counted. Once the oldest
/// entry's delivery count passes <see cref="MaxDeliveries"/> it is handed out with a
/// <see cref="RawBucketItem.QuarantineReason"/> naming the last error the evaluator recorded for it
/// (<see cref="RecordFailureAsync"/>), and the evaluator quarantines it instead of blocking the stream.
/// </para>
/// <para>
/// A transient failure (TOBS-133: the store was unreachable or timed out) is not counted: the next redelivery of that
/// entry takes it back without raising its delivery count, after the same backoff, so an outage of any length never
/// quarantines it. A redelivery clears the transient mark, so if the evaluator is then killed while handling the entry,
/// that delivery does count.
/// </para>
/// </summary>
public sealed partial class ValkeyRawBucketReader : IRawBucketReader, IRawBucketFailureRecorder, IAsyncDisposable
{
    /// <summary>Default for <see cref="MaxDeliveries"/>.</summary>
    public const int DefaultMaxDeliveries = 10;

    /// <summary>Default for <see cref="ClaimIdle"/>.</summary>
    public static readonly TimeSpan DefaultClaimIdle = TimeSpan.FromMinutes(5);

    // How long the last error recorded for an entry is kept. Acknowledging removes it sooner; this only bounds what an
    // entry deleted some other way leaves behind.
    private static readonly TimeSpan FailureMemory = TimeSpan.FromDays(7);
    private const int MaxErrorLength = 2000;
    // Bounds one claim sweep. XAUTOCLAIM scans up to ten times its count per call, so this covers a large backlog.
    private const int MaxClaimPages = 100;

    private readonly string _connectionString;
    private readonly string _streamKey;
    private readonly string _group;
    private readonly string _consumer;
    private readonly ILogger _log;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private IConnectionMultiplexer? _mux;
    private IDatabase? _db;
    private long? _lastClaimTimestamp;

    /// <param name="connectionString">The Valkey connection string.</param>
    /// <param name="streamKey">The stream the collector lands into.</param>
    /// <param name="consumerGroup">The consumer group the evaluator drains with.</param>
    /// <param name="consumerName">This consumer's name in the group. It must be the same across restarts (TOBS-132):
    /// the pending entries a consumer left are redelivered to the consumer of the same name at once, while another
    /// name only claims them after <see cref="ClaimIdle"/>. Defaults to <see cref="ValkeyStream.DefaultConsumerName"/>;
    /// give each concurrently running evaluator its own.</param>
    /// <param name="logger">Optional logger.</param>
    public ValkeyRawBucketReader(
        string connectionString,
        string streamKey = ValkeyStream.DefaultStreamKey,
        string consumerGroup = ValkeyStream.DefaultConsumerGroup,
        string? consumerName = null,
        ILogger<ValkeyRawBucketReader>? logger = null)
    {
        _connectionString = connectionString;
        _streamKey = streamKey;
        _group = consumerGroup;
        _consumer = string.IsNullOrWhiteSpace(consumerName) ? ValkeyStream.DefaultConsumerName : consumerName;
        _log = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>The consumer name this reader reads as.</summary>
    public string ConsumerName => _consumer;

    /// <summary>Deliveries of one entry before it is handed out for quarantine: the delivery after this many is
    /// flagged. At least 1.</summary>
    public int MaxDeliveries { get; init; } = DefaultMaxDeliveries;

    /// <summary>How long another consumer's pending entry must sit unacknowledged before this reader claims it.
    /// Keep it well above the time one batch takes, or a live consumer's batch is claimed from under it.</summary>
    public TimeSpan ClaimIdle { get; init; } = DefaultClaimIdle;

    /// <summary>How often a read pass also looks for other consumers' idle entries. Zero checks on every pass.</summary>
    public TimeSpan ClaimInterval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The wait before the first redelivery of an entry that was not acknowledged; it doubles with each
    /// further delivery up to <see cref="MaxRetryBackoff"/>, counted from the entry's last delivery.</summary>
    public TimeSpan RetryBackoff { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between redeliveries of one entry.</summary>
    public TimeSpan MaxRetryBackoff { get; init; } = TimeSpan.FromMinutes(1);

    public async Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default)
    {
        var db = await DatabaseAsync(ct);
        try
        {
            return await ReadPassAsync(db, maxItems);
        }
        catch (RedisServerException ex) when (IsNoGroup(ex))
        {
            // The group was created when this reader connected, but the server has since lost it: Valkey restarted
            // without persistence, or the stream key was deleted and a writer recreated it. Without this the reader
            // failed with NOGROUP on every pass until the process restarted. Recreate it at the start of the stream,
            // so entries written since the loss are still consumed, and read again.
            await EnsureGroupAsync(db);
            return await ReadPassAsync(db, maxItems);
        }
    }

    private async Task<IReadOnlyList<RawBucketItem>> ReadPassAsync(IDatabase db, int maxItems)
    {
        if (ClaimDue())
            await ClaimIdleEntriesAsync(db, maxItems);

        // Pending entries first, oldest first, so arrival order holds across a failure or a restart.
        while (true)
        {
            var pending = await db.StreamPendingMessagesAsync(_streamKey, _group, maxItems, _consumer);
            if (pending.Length == 0)
                break;
            var redelivered = await RedeliverAsync(db, pending);
            if (redelivered is not null)
                return redelivered;
            // The oldest pending entry was no longer in the stream and has been dropped; look again.
        }

        // ">" delivers entries not yet handed to this consumer group (undelivered), oldest-first.
        var entries = await db.StreamReadGroupAsync(_streamKey, _group, _consumer, position: ">", count: maxItems);
        var items = new List<RawBucketItem>(entries.Length);
        foreach (var entry in entries)
            items.Add(ToItem(entry, quarantineReason: null));
        return items;
    }

    // Returns null when the oldest pending entry was gone from the stream (it is acknowledged here, so the caller looks
    // again), an empty list when it is still waiting out its backoff, and otherwise the pending entries, oldest first.
    private async Task<IReadOnlyList<RawBucketItem>?> RedeliverAsync(IDatabase db, StreamPendingMessageInfo[] pending)
    {
        var head = pending[0];
        if (head.IdleTimeInMilliseconds < BackoffAfter(head.DeliveryCount).TotalMilliseconds)
            return [];

        // The last failure was transient (TOBS-133): take the entry back without raising its delivery count, so it is
        // retried for as long as the outage lasts. Deleting the mark means a delivery that is then not acknowledged,
        // with no failure recorded (the evaluator was killed), counts as usual.
        if (await db.KeyDeleteAsync(TransientKey(head.MessageId)))
        {
            var ids = pending.Select(p => p.MessageId).ToArray();
            await db.StreamClaimIdsOnlyAsync(_streamKey, _group, _consumer, 0, ids);
            LogRetryingTransient(_log, pending.Length, head.MessageId.ToString(), head.DeliveryCount);
            var retried = await BodiesAsync(db, ids);
            return retried.Count == 0 ? null : retried;
        }

        // XCLAIM with the entry body raises its delivery count: this is the delivery that counts.
        var claimed = await db.StreamClaimAsync(_streamKey, _group, _consumer, 0, [head.MessageId]);
        if (claimed.Length == 0 || claimed[0].IsNull)
        {
            await db.StreamAcknowledgeAsync(_streamKey, _group, head.MessageId);
            return null;
        }

        var deliveries = head.DeliveryCount + 1;
        string? reason = null;
        if (deliveries > Math.Max(1, MaxDeliveries))
        {
            var lastError = (string?)await db.StringGetAsync(ErrorKey(head.MessageId));
            reason = $"delivered {deliveries} times without being consumed (limit {Math.Max(1, MaxDeliveries)}); last error: "
                + (lastError ?? "none recorded (the evaluator stopped while handling it)");
            LogGivingUp(_log, head.MessageId.ToString(), deliveries);
        }
        else
        {
            LogRedelivering(_log, pending.Length, head.MessageId.ToString(), deliveries);
        }

        var items = new List<RawBucketItem>(pending.Length) { ToItem(claimed[0], reason) };
        if (pending.Length == 1)
            return items;

        // The rest were handed out behind the oldest and never reached. Taking them back without the body (JUSTID)
        // resets their idle time, so no other consumer claims them while they are redelivered here, and leaves their
        // delivery count alone: the oldest one's failures are not counted against them.
        var rest = pending.Skip(1).Select(p => p.MessageId).ToArray();
        await db.StreamClaimIdsOnlyAsync(_streamKey, _group, _consumer, 0, rest);
        items.AddRange(await BodiesAsync(db, rest));
        return items;
    }

    // The entries with these ids, in order, as items to hand out. An id no longer in the stream is acknowledged and
    // left out.
    private async Task<List<RawBucketItem>> BodiesAsync(IDatabase db, RedisValue[] ids)
    {
        var items = new List<RawBucketItem>(ids.Length);
        var bodies = await Task.WhenAll(ids.Select(id => db.StreamRangeAsync(_streamKey, id, id, 1)));
        for (var i = 0; i < ids.Length; i++)
        {
            if (bodies[i] is [{ IsNull: false } entry])
                items.Add(ToItem(entry, quarantineReason: null));
            else
                await db.StreamAcknowledgeAsync(_streamKey, _group, ids[i]);
        }
        return items;
    }

    // Exponential: RetryBackoff before the second delivery, doubling up to MaxRetryBackoff.
    private TimeSpan BackoffAfter(int deliveries)
    {
        if (deliveries <= 0 || RetryBackoff <= TimeSpan.Zero)
            return TimeSpan.Zero;
        var ms = RetryBackoff.TotalMilliseconds * Math.Pow(2, Math.Min(deliveries - 1, 30));
        return TimeSpan.FromMilliseconds(Math.Min(ms, MaxRetryBackoff.TotalMilliseconds));
    }

    private bool ClaimDue()
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastClaimTimestamp is { } last && Stopwatch.GetElapsedTime(last, now) < ClaimInterval)
            return false;
        _lastClaimTimestamp = now;
        return true;
    }

    // Claim the entries other consumers left pending too long, and remove consumers that hold nothing and are idle.
    private async Task ClaimIdleEntriesAsync(IDatabase db, int pageSize)
    {
        var idleMs = (long)ClaimIdle.TotalMilliseconds;
        var holders = new List<string>();
        foreach (var consumer in await db.StreamConsumerInfoAsync(_streamKey, _group))
        {
            if (consumer.Name == _consumer)
                continue;
            if (consumer.PendingMessageCount > 0)
                holders.Add($"{consumer.Name} ({consumer.PendingMessageCount} pending)");
            else if (consumer.IdleTimeInMilliseconds >= idleMs)
            {
                await db.StreamDeleteConsumerAsync(_streamKey, _group, consumer.Name);
                LogRemovedConsumer(_log, consumer.Name);
            }
        }
        if (holders.Count == 0)
            return;

        // JUSTID: moving the entries here is not a delivery. They are counted when they are handed out.
        var claimed = 0;
        RedisValue cursor = "0-0";
        for (var page = 0; page < MaxClaimPages; page++)
        {
            var result = await db.StreamAutoClaimIdsOnlyAsync(_streamKey, _group, _consumer, idleMs, cursor, pageSize);
            claimed += result.ClaimedIds.Length;
            cursor = result.NextStartId;
            if (cursor == "0-0")
                break;
        }
        if (claimed > 0)
            LogClaimed(_log, claimed, string.Join(", ", holders));
    }

    private static RawBucketItem ToItem(StreamEntry entry, string? quarantineReason)
    {
        var payload = (byte[]?)entry[ValkeyStream.PayloadField] ?? [];
        var envJson = (string?)entry[ValkeyStream.EnvelopeField];
        string problem;
        if (envJson is null)
            problem = $"has no '{ValkeyStream.EnvelopeField}' field";
        else
        {
            try
            {
                if (JsonSerializer.Deserialize<RawEnvelope>(envJson) is { } env)
                    return new RawBucketItem(env, payload, entry.Id, quarantineReason);
                problem = "has a null envelope";
            }
            catch (JsonException ex)
            {
                problem = $"has an envelope that is not valid JSON: {ex.Message}";
            }
        }

        // A malformed entry used to be skipped and left pending forever. Now that pending entries are redelivered
        // first it would block the stream, so it goes to quarantine like any other item that cannot be admitted.
        var id = entry.Id.ToString();
        return new RawBucketItem(
            new RawEnvelope { ReceiptId = $"valkey-{id}", ReceivedAt = ReceivedAtOf(id), Signal = "" },
            payload, entry.Id, $"malformed stream entry {id}: {problem}");
    }

    // A stream ID is "<unix ms>-<seq>": the time the entry was added.
    private static DateTimeOffset ReceivedAtOf(string id) =>
        long.TryParse(id.AsSpan(0, Math.Max(0, id.IndexOf('-'))), out var ms)
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
            : DateTimeOffset.UtcNow;

    public async Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default)
    {
        if (item.Handle is not RedisValue id)
            return;
        var db = await DatabaseAsync(ct);
        await db.StreamAcknowledgeAsync(_streamKey, _group, id);
        await db.StreamDeleteAsync(_streamKey, [id]);
        _ = db.KeyDeleteAsync([ErrorKey(id), TransientKey(id)], CommandFlags.FireAndForget);
    }

    /// <summary>Keep the error for the quarantine reason if the entry is given up on, and mark a transient failure so
    /// the next redelivery does not count (TOBS-133). Never throws.</summary>
    public async Task RecordFailureAsync(RawBucketItem item, Exception error, bool transient, CancellationToken ct = default)
    {
        if (item.Handle is not RedisValue id)
            return;
        try
        {
            var db = await DatabaseAsync(ct);
            var text = $"{error.GetType().Name}: {error.Message}";
            if (text.Length > MaxErrorLength)
                text = text[..MaxErrorLength];
            await db.StringSetAsync(ErrorKey(id), text, FailureMemory);
            if (transient)
                await db.StringSetAsync(TransientKey(id), 1, FailureMemory);
            else
                await db.KeyDeleteAsync(TransientKey(id));
        }
        catch (Exception ex)
        {
            LogRecordFailed(_log, ex, id.ToString());
        }
    }

    private RedisKey ErrorKey(RedisValue id) => $"{_streamKey}:error:{id}";

    private RedisKey TransientKey(RedisValue id) => $"{_streamKey}:transient:{id}";

    private async Task<IDatabase> DatabaseAsync(CancellationToken ct)
    {
        if (_db is not null)
            return _db;

        await _gate.WaitAsync(ct);
        try
        {
            if (_db is null)
            {
                _mux = await ConnectionMultiplexer.ConnectAsync(ValkeyStream.ConnectionOptions(_connectionString));
                var db = _mux.GetDatabase();
                await EnsureGroupAsync(db);
                _db = db;
            }
        }
        finally
        {
            _gate.Release();
        }
        return _db;
    }

    // Create the group at the start of the stream (consume everything), making the stream if absent. Idempotent.
    private async Task EnsureGroupAsync(IDatabase db)
    {
        try
        {
            await db.StreamCreateConsumerGroupAsync(_streamKey, _group, StreamPosition.Beginning, createStream: true);
        }
        catch (RedisServerException ex) when (ex.Message.Contains("BUSYGROUP", StringComparison.Ordinal))
        {
            // Group already exists; fine.
        }
    }

    // XINFO CONSUMERS, used by the claim sweep, reports a missing stream as "no such key" rather than NOGROUP.
    private static bool IsNoGroup(RedisServerException ex) =>
        ex.Message.StartsWith("NOGROUP", StringComparison.Ordinal)
        || ex.Message.Contains("no such key", StringComparison.OrdinalIgnoreCase);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "redelivering {Count} pending raw-bucket entries, oldest {Id} (delivery {Deliveries})")]
    private static partial void LogRedelivering(ILogger logger, int count, string id, int deliveries);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "redelivering {Count} pending raw-bucket entries after a transient failure on {Id}, not counted (still at delivery {Deliveries})")]
    private static partial void LogRetryingTransient(ILogger logger, int count, string id, int deliveries);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "raw-bucket entry {Id} was delivered {Deliveries} times without being consumed; handing it out for quarantine")]
    private static partial void LogGivingUp(ILogger logger, string id, int deliveries);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "claimed {Count} raw-bucket entries left pending by other consumers: {Holders}")]
    private static partial void LogClaimed(ILogger logger, int count, string holders);

    [LoggerMessage(Level = LogLevel.Information, Message = "removed idle raw-bucket consumer {Consumer}, which held nothing")]
    private static partial void LogRemovedConsumer(ILogger logger, string consumer);

    [LoggerMessage(Level = LogLevel.Warning, Message = "could not record why raw-bucket entry {Id} failed")]
    private static partial void LogRecordFailed(ILogger logger, Exception ex, string id);

    public async ValueTask DisposeAsync()
    {
        if (_mux is not null)
            await _mux.DisposeAsync();
        _gate.Dispose();
    }
}
