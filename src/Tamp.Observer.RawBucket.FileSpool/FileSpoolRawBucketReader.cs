using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.RawBucket.Abstractions;

namespace Tamp.Observer.RawBucket.FileSpool;

/// <summary>
/// The floor raw-bucket provider (ADR 0004 section 2): reads the spool directory the Go rawfile exporter
/// writes to. An event is ready only when its <c>.json</c> envelope exists (the exporter writes it last),
/// events are delivered oldest-first by received-at (arrival order, ADR 0008), and acknowledging deletes
/// the pair. No infra beyond the filesystem.
/// </summary>
/// <remarks>
/// <para>A delete can fail while the read succeeded: the evaluator may be able to read the spool but not write to
/// it (TOBS-116). An acknowledged event whose files could not be deleted is held as consumed, in memory, by its
/// envelope path: later reads skip it without opening it, so it is never handed out (and admitted) again, and the
/// delete is retried every <see cref="RetryInterval"/> until it succeeds. The failure is logged as an error, at most
/// once per <see cref="ErrorLogInterval"/>, and reported through <see cref="IRawBucketFaultSource"/> so the
/// evaluator can surface it on the Storage and health page.</para>
/// <para>The hold is bounded by <see cref="MaxHeldItems"/>. A read never hands out more items than the hold has
/// room for, so a full hold pauses admission instead of forgetting an item it would then hand out twice.</para>
/// <para>The hold does not survive a restart: an event whose envelope and payload both failed to delete is admitted
/// once more by the next evaluator process, and held again. If either file was deleted, the event is never handed
/// out again (an envelope whose payload is gone is skipped, and a payload without an envelope is never ready).</para>
/// </remarks>
public sealed partial class FileSpoolRawBucketReader : IRawBucketReader, IRawBucketFaultSource
{
    /// <summary>The default cap on events held after a failed delete.</summary>
    public const int DefaultMaxHeldItems = 50_000;

    /// <summary>The default pause between attempts to delete held events.</summary>
    public static readonly TimeSpan DefaultRetryInterval = TimeSpan.FromSeconds(30);

    /// <summary>The default minimum gap between two delete-failure error log lines.</summary>
    public static readonly TimeSpan DefaultErrorLogInterval = TimeSpan.FromMinutes(1);

    private readonly string _dir;
    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly Action<string> _deleteFile;

    private readonly Lock _gate = new();
    // Acknowledged events with at least one file still on disk, by envelope path.
    private readonly Dictionary<string, HeldItem> _held = new(StringComparer.Ordinal);
    private DateTimeOffset _nextRetryAt = DateTimeOffset.MinValue;
    private DateTimeOffset? _lastErrorLoggedAt;
    private int _unloggedFailures;
    private DateTimeOffset? _lastPauseLoggedAt;
    private string _lastError = "";

    private sealed record FileHandle(string EnvelopePath, string PayloadPath);

    private sealed class HeldItem(string receiptId, string? payloadPath, string? envelopePath, DateTimeOffset since)
    {
        public string ReceiptId { get; } = receiptId;
        public string? PayloadPath { get; set; } = payloadPath;   // null once deleted
        public string? EnvelopePath { get; set; } = envelopePath; // null once deleted
        public DateTimeOffset Since { get; } = since;
    }

    public FileSpoolRawBucketReader(
        string spoolDirectory, ILogger<FileSpoolRawBucketReader>? logger = null, TimeProvider? timeProvider = null)
        : this(spoolDirectory, logger, timeProvider, File.Delete)
    {
    }

    /// <summary>Test seam: <paramref name="deleteFile"/> replaces <see cref="File.Delete"/>, so a delete that fails
    /// can be simulated the same way on every platform.</summary>
    internal FileSpoolRawBucketReader(string spoolDirectory, ILogger? logger, TimeProvider? timeProvider, Action<string> deleteFile)
    {
        _dir = spoolDirectory;
        _log = logger ?? NullLogger.Instance;
        _time = timeProvider ?? TimeProvider.System;
        _deleteFile = deleteFile;
    }

    /// <summary>The most events held after a failed delete. At the cap, reads hand out nothing new.</summary>
    public int MaxHeldItems { get; init; } = DefaultMaxHeldItems;

    /// <summary>How often held events are retried for delete. Retries run at the start of a read.</summary>
    public TimeSpan RetryInterval { get; init; } = DefaultRetryInterval;

    /// <summary>The minimum gap between two delete-failure error log lines. Failures in between are counted and the
    /// count is reported with the next line.</summary>
    public TimeSpan ErrorLogInterval { get; init; } = DefaultErrorLogInterval;

    public RawBucketFault? CurrentFault
    {
        get
        {
            lock (_gate)
            {
                if (_held.Count == 0)
                    return null;
                var since = _held.Values.Min(h => h.Since);
                return new RawBucketFault(_held.Count, since, _lastError, AdmissionPaused: _held.Count >= MaxHeldItems);
            }
        }
    }

    public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default)
    {
        int room;
        lock (_gate)
        {
            RetryHeldDeletesIfDue();
            room = MaxHeldItems - _held.Count;
            if (room <= 0)
            {
                LogPausedIfDue();
                return Task.FromResult<IReadOnlyList<RawBucketItem>>([]);
            }
        }

        if (!Directory.Exists(_dir))
            return Task.FromResult<IReadOnlyList<RawBucketItem>>([]);

        var items = new List<(DateTimeOffset At, string Receipt, RawBucketItem Item)>();
        foreach (var envPath in Directory.EnumerateFiles(_dir, "*.json"))
        {
            ct.ThrowIfCancellationRequested();
            if (IsHeld(envPath))
                continue; // consumed already; only its delete is outstanding
            try
            {
                var env = JsonSerializer.Deserialize<RawEnvelope>(File.ReadAllBytes(envPath));
                if (env is null || string.IsNullOrEmpty(env.PayloadFile))
                    continue;

                var payloadPath = Path.Combine(_dir, env.PayloadFile);
                if (!File.Exists(payloadPath))
                    continue; // payload missing; skip (do not delete the envelope)

                var item = new RawBucketItem(env, File.ReadAllBytes(payloadPath), new FileHandle(envPath, payloadPath));
                items.Add((env.ReceivedAt, env.ReceiptId, item));
            }
            catch (JsonException)
            {
                // A malformed envelope is left for the caller's policy; skip here.
            }
        }

        IReadOnlyList<RawBucketItem> ordered = items
            .OrderBy(i => i.At)
            .ThenBy(i => i.Receipt, StringComparer.Ordinal)
            .Take(Math.Min(maxItems, room))
            .Select(i => i.Item)
            .ToList();
        return Task.FromResult(ordered);
    }

    public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default)
    {
        if (item.Handle is not FileHandle h)
            return Task.CompletedTask;

        // Both deletes are always attempted: if either file goes, the event can never be handed out again, not even
        // by a restarted reader that has lost the hold.
        var payloadError = TryDelete(h.PayloadPath);
        var envelopeError = TryDelete(h.EnvelopePath);
        if (payloadError is null && envelopeError is null)
            return Task.CompletedTask;

        var error = envelopeError ?? payloadError!;
        lock (_gate)
        {
            _held[h.EnvelopePath] = new HeldItem(
                item.Envelope.ReceiptId,
                payloadError is null ? null : h.PayloadPath,
                envelopeError is null ? null : h.EnvelopePath,
                _time.GetUtcNow());
            _lastError = error.Message;
            if (_held.Count == 1)
                _nextRetryAt = _time.GetUtcNow() + RetryInterval;
            LogFailureIfDue(envelopeError is null ? h.PayloadPath : h.EnvelopePath, item.Envelope.ReceiptId, error);
        }
        return Task.CompletedTask;
    }

    private bool IsHeld(string envelopePath)
    {
        lock (_gate)
            return _held.ContainsKey(envelopePath);
    }

    // Caller holds _gate.
    private void RetryHeldDeletesIfDue()
    {
        if (_held.Count == 0)
            return;
        var now = _time.GetUtcNow();
        if (now < _nextRetryAt)
            return;
        _nextRetryAt = now + RetryInterval;

        var deleted = 0;
        foreach (var (key, held) in _held.ToList())
        {
            if (held.PayloadPath is { } payload)
            {
                if (TryDelete(payload) is { } error)
                    _lastError = error.Message;
                else
                    held.PayloadPath = null;
            }
            if (held.EnvelopePath is { } envelope)
            {
                if (TryDelete(envelope) is { } error)
                    _lastError = error.Message;
                else
                    held.EnvelopePath = null;
            }
            if (held.PayloadPath is null && held.EnvelopePath is null)
            {
                _held.Remove(key);
                deleted++;
                LogHeldDeleted(held.ReceiptId);
            }
        }

        if (deleted > 0)
            LogRetryDeleted(deleted, _held.Count);
        if (_held.Count == 0)
        {
            _lastError = "";
            _unloggedFailures = 0;
        }
    }

    // Caller holds _gate.
    private void LogFailureIfDue(string path, string receiptId, Exception error)
    {
        var now = _time.GetUtcNow();
        if (_lastErrorLoggedAt is { } at && now - at < ErrorLogInterval)
        {
            _unloggedFailures++;
            return;
        }
        _lastErrorLoggedAt = now;
        LogDeleteFailed(error, path, receiptId, RetryInterval, _held.Count, _unloggedFailures);
        _unloggedFailures = 0;
    }

    // Caller holds _gate.
    private void LogPausedIfDue()
    {
        var now = _time.GetUtcNow();
        if (_lastPauseLoggedAt is { } at && now - at < ErrorLogInterval)
            return;
        _lastPauseLoggedAt = now;
        LogAdmissionPaused(_held.Count, _lastError);
    }

    // The error, or null when the file is gone. A missing file or directory counts as deleted.
    private Exception? TryDelete(string path)
    {
        try
        {
            _deleteFile(path);
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "could not delete consumed spool file {Path} (receipt {ReceiptId}); "
        + "the event is held as consumed and will not be admitted again, and the delete is retried every {RetryInterval}. "
        + "{Held} event(s) held; {Unlogged} further delete failure(s) since the last report")]
    private partial void LogDeleteFailed(Exception error, string path, string receiptId, TimeSpan retryInterval, int held, int unlogged);

    [LoggerMessage(Level = LogLevel.Debug, Message = "deleted held spool event {ReceiptId} on retry")]
    private partial void LogHeldDeleted(string receiptId);

    [LoggerMessage(Level = LogLevel.Information, Message = "deleted {Deleted} held spool event(s) on retry; {Remaining} still held")]
    private partial void LogRetryDeleted(int deleted, int remaining);

    [LoggerMessage(Level = LogLevel.Error, Message = "spool admission paused: {Held} consumed event(s) could not be deleted, "
        + "which is as many as the reader holds; no new event is read until deletes succeed. Last error: {LastError}")]
    private partial void LogAdmissionPaused(int held, string lastError);
}
