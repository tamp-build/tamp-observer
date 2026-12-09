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
/// out again (an envelope whose payload is gone is never ready, and a payload without an envelope is never
/// ready).</para>
/// <para>One file that cannot be read never stops the pass (TOBS-118): a file that vanished between listing and
/// reading is skipped quietly, and one that fails with an IO or access error is skipped, logged as an error at most
/// once per <see cref="ErrorLogInterval"/> and reported as unreadable until a pass reads it.</para>
/// <para>Orphans are removed (TOBS-118): an envelope whose payload is gone, a payload (<c>.otlp</c>) no envelope
/// refers to, and an abandoned temporary file (<c>.tmp</c>), each once its last write is older than
/// <see cref="OrphanGrace"/>. The exporter writes the payload, then the envelope, each as a <c>.tmp</c> file renamed
/// into place, all within moments, so a pair still being written is never old enough to be taken for an orphan. An
/// event held as consumed is never an orphan: its files belong to the hold's retry. Removed orphans are counted and
/// reported; an orphan that cannot be removed is reported as a fault and retried on the next pass. Other files in
/// the spool directory are left alone.</para>
/// </remarks>
public sealed partial class FileSpoolRawBucketReader : IRawBucketReader, IRawBucketFaultSource
{
    /// <summary>The default cap on events held after a failed delete.</summary>
    public const int DefaultMaxHeldItems = 50_000;

    /// <summary>The default pause between attempts to delete held events.</summary>
    public static readonly TimeSpan DefaultRetryInterval = TimeSpan.FromSeconds(30);

    /// <summary>The default minimum gap between two error log lines of one kind.</summary>
    public static readonly TimeSpan DefaultErrorLogInterval = TimeSpan.FromMinutes(1);

    /// <summary>The default age, by last write, past which an unpaired spool file is an orphan. The exporter writes a
    /// pair within moments; this is far above that.</summary>
    public static readonly TimeSpan DefaultOrphanGrace = TimeSpan.FromMinutes(10);

    private const string EnvelopeSuffix = ".json";
    private const string PayloadSuffix = ".otlp";
    private const string TempSuffix = ".tmp";

    private readonly string _dir;
    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly Action<string> _deleteFile;
    private readonly Func<string, byte[]> _readFile;

    private readonly Lock _gate = new();
    // Acknowledged events with at least one file still on disk, by envelope path.
    private readonly Dictionary<string, HeldItem> _held = new(StringComparer.Ordinal);
    private DateTimeOffset _nextRetryAt = DateTimeOffset.MinValue;
    private string _lastError = "";

    // From the latest read pass (TOBS-118).
    private int _unreadable;
    private int _undeletableOrphans;
    private DateTimeOffset? _passFaultSince;
    private long _orphansRemoved;
    private DateTimeOffset? _lastOrphanRemovedAt;

    private readonly LogThrottle _deleteLog = new();
    private readonly LogThrottle _pauseLog = new();
    private readonly LogThrottle _readLog = new();
    private readonly LogThrottle _orphanLog = new();

    private sealed record FileHandle(string EnvelopePath, string PayloadPath);

    private sealed class HeldItem(string receiptId, string? payloadPath, string? envelopePath, DateTimeOffset since)
    {
        public string ReceiptId { get; } = receiptId;
        public string? PayloadPath { get; set; } = payloadPath;   // null once deleted
        public string? EnvelopePath { get; set; } = envelopePath; // null once deleted
        public DateTimeOffset Since { get; } = since;
    }

    // Rate limit for one kind of error line: at most one per interval, with a count of the ones in between.
    private sealed class LogThrottle
    {
        private DateTimeOffset? _lastAt;
        private int _suppressed;

        // The number suppressed since the last line when a line is due now, or null when this one is suppressed.
        public int? TryEnter(DateTimeOffset now, TimeSpan interval)
        {
            if (_lastAt is { } at && now - at < interval)
            {
                _suppressed++;
                return null;
            }
            _lastAt = now;
            var suppressed = _suppressed;
            _suppressed = 0;
            return suppressed;
        }

        public void ResetCount() => _suppressed = 0;
    }

    public FileSpoolRawBucketReader(
        string spoolDirectory, ILogger<FileSpoolRawBucketReader>? logger = null, TimeProvider? timeProvider = null)
        : this(spoolDirectory, logger, timeProvider, File.Delete)
    {
    }

    /// <summary>Test seams: <paramref name="deleteFile"/> replaces <see cref="File.Delete"/> and
    /// <paramref name="readFile"/> replaces <see cref="File.ReadAllBytes(string)"/>, so a delete or read that fails
    /// can be simulated the same way on every platform.</summary>
    internal FileSpoolRawBucketReader(
        string spoolDirectory, ILogger? logger, TimeProvider? timeProvider, Action<string> deleteFile,
        Func<string, byte[]>? readFile = null)
    {
        _dir = spoolDirectory;
        _log = logger ?? NullLogger.Instance;
        _time = timeProvider ?? TimeProvider.System;
        _deleteFile = deleteFile;
        _readFile = readFile ?? File.ReadAllBytes;
    }

    /// <summary>The most events held after a failed delete. At the cap, reads hand out nothing new.</summary>
    public int MaxHeldItems { get; init; } = DefaultMaxHeldItems;

    /// <summary>How often held events are retried for delete. Retries run at the start of a read.</summary>
    public TimeSpan RetryInterval { get; init; } = DefaultRetryInterval;

    /// <summary>The minimum gap between two error log lines of one kind (delete, read, orphan delete). Failures in
    /// between are counted and the count is reported with the next line.</summary>
    public TimeSpan ErrorLogInterval { get; init; } = DefaultErrorLogInterval;

    /// <summary>How old, by last write, an unpaired spool file must be before it is removed as an orphan. Keep it well
    /// above the exporter's write window.</summary>
    public TimeSpan OrphanGrace { get; init; } = DefaultOrphanGrace;

    public RawBucketFault? CurrentFault
    {
        get
        {
            lock (_gate)
            {
                var faulted = _held.Count > 0 || _unreadable > 0 || _undeletableOrphans > 0;
                if (!faulted && _orphansRemoved == 0)
                    return null;
                DateTimeOffset? since = _held.Count > 0 ? _held.Values.Min(h => h.Since) : null;
                if (_passFaultSince is { } passSince && (since is null || passSince < since))
                    since = passSince;
                return new RawBucketFault(
                    _held.Count, faulted ? since : null, faulted ? _lastError : "", AdmissionPaused: _held.Count >= MaxHeldItems,
                    _unreadable, _undeletableOrphans, _orphansRemoved, _lastOrphanRemovedAt);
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

        List<FileInfo> files;
        try
        {
            files = Directory.Exists(_dir) ? new DirectoryInfo(_dir).EnumerateFiles().ToList() : [];
        }
        catch (DirectoryNotFoundException)
        {
            files = []; // removed since the check
        }
        if (files.Count == 0)
        {
            lock (_gate)
                EndPass([], unreadable: 0);
            return Task.FromResult<IReadOnlyList<RawBucketItem>>([]);
        }

        var listed = new HashSet<string>(files.Select(f => f.FullName), StringComparer.Ordinal);
        var now = _time.GetUtcNow();
        var items = new List<(DateTimeOffset At, string Receipt, RawBucketItem Item)>();
        var orphans = new List<string>();
        var unreadable = 0;
        // Payloads an envelope accounts for: by its payload_file, or by sharing its name (an envelope that could not
        // be read or parsed still claims its payload; the exporter names the pair <id>.<signal>.otlp/.json).
        var pairedPayloads = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var envPath = file.FullName;
            if (!envPath.EndsWith(EnvelopeSuffix, StringComparison.Ordinal))
                continue;
            pairedPayloads.Add(envPath[..^EnvelopeSuffix.Length] + PayloadSuffix);
            if (IsHeld(envPath))
                continue; // consumed already; only its delete is outstanding

            if (!TryRead(envPath, ref unreadable, out var envBytes))
                continue;
            RawEnvelope? env;
            try
            {
                env = JsonSerializer.Deserialize<RawEnvelope>(envBytes);
            }
            catch (JsonException)
            {
                continue; // a malformed envelope is left for the caller's policy; skip here
            }
            if (env is null || string.IsNullOrEmpty(env.PayloadFile))
                continue;

            var payloadPath = Path.GetFullPath(Path.Combine(_dir, env.PayloadFile));
            pairedPayloads.Add(payloadPath);
            if (!File.Exists(payloadPath) && !listed.Contains(payloadPath))
            {
                // The payload is always written before its envelope, so it is gone, not late.
                if (IsPastGrace(file, now))
                    orphans.Add(envPath);
                continue;
            }

            if (!TryRead(payloadPath, ref unreadable, out var payload))
                continue;
            var item = new RawBucketItem(env, payload, new FileHandle(envPath, payloadPath));
            items.Add((env.ReceivedAt, env.ReceiptId, item));
        }

        foreach (var file in files)
        {
            var path = file.FullName;
            var unpairedPayload = path.EndsWith(PayloadSuffix, StringComparison.Ordinal) && !pairedPayloads.Contains(path);
            var temp = path.EndsWith(TempSuffix, StringComparison.Ordinal);
            if ((unpairedPayload || temp) && IsPastGrace(file, now))
                orphans.Add(path);
        }

        lock (_gate)
            EndPass(orphans, unreadable);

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
            if (_deleteLog.TryEnter(_time.GetUtcNow(), ErrorLogInterval) is { } unlogged)
                LogDeleteFailed(error, envelopeError is null ? h.PayloadPath : h.EnvelopePath, item.Envelope.ReceiptId,
                    RetryInterval, _held.Count, unlogged);
        }
        return Task.CompletedTask;
    }

    private bool IsHeld(string envelopePath)
    {
        lock (_gate)
            return _held.ContainsKey(envelopePath);
    }

    // Reads one file. False when it is skipped this pass: it vanished since the listing (quietly), or it could not be
    // read (counted as unreadable and logged).
    private bool TryRead(string path, ref int unreadable, out byte[] bytes)
    {
        try
        {
            bytes = _readFile(path);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            LogVanished(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            unreadable++;
            lock (_gate)
            {
                _lastError = ex.Message;
                if (_readLog.TryEnter(_time.GetUtcNow(), ErrorLogInterval) is { } unlogged)
                    LogReadFailed(ex, path, unlogged);
            }
        }
        bytes = [];
        return false;
    }

    // An unknown age (the file vanished or cannot be inspected) is never past the grace period.
    private bool IsPastGrace(FileInfo file, DateTimeOffset now)
    {
        try
        {
            file.Refresh();
            return file.Exists && now - new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero) > OrphanGrace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Caller holds _gate. Removes this pass's orphans and records what the pass could not read or remove.
    private void EndPass(List<string> orphans, int unreadable)
    {
        var now = _time.GetUtcNow();
        // Files the hold owns are retried by the hold, even if they look unpaired by now.
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, h) in _held)
        {
            held.Add(key);
            if (h.PayloadPath is { } p)
                held.Add(p);
        }

        int removed = 0, undeletable = 0;
        foreach (var path in orphans)
        {
            if (held.Contains(path) || !File.Exists(path))
                continue;
            if (TryDelete(path) is { } error)
            {
                undeletable++;
                _lastError = error.Message;
                if (_orphanLog.TryEnter(now, ErrorLogInterval) is { } unlogged)
                    LogOrphanDeleteFailed(error, path, OrphanGrace, unlogged);
            }
            else
            {
                removed++;
                LogOrphanDeleted(path);
            }
        }

        if (removed > 0)
        {
            _orphansRemoved += removed;
            _lastOrphanRemovedAt = now;
            LogOrphansRemoved(removed, OrphanGrace, _orphansRemoved);
        }

        _unreadable = unreadable;
        _undeletableOrphans = undeletable;
        if (unreadable > 0 || undeletable > 0)
            _passFaultSince ??= now;
        else
            _passFaultSince = null;
        ClearErrorIfHealthy();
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
            _deleteLog.ResetCount();
        ClearErrorIfHealthy();
    }

    // Caller holds _gate.
    private void ClearErrorIfHealthy()
    {
        if (_held.Count == 0 && _unreadable == 0 && _undeletableOrphans == 0)
            _lastError = "";
    }

    // Caller holds _gate.
    private void LogPausedIfDue()
    {
        if (_pauseLog.TryEnter(_time.GetUtcNow(), ErrorLogInterval) is not null)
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

    [LoggerMessage(Level = LogLevel.Debug, Message = "spool file {Path} vanished before it could be read; skipped")]
    private partial void LogVanished(string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "could not read spool file {Path}; it is skipped and read again on the "
        + "next pass, and the rest of the pass continues. {Unlogged} further read failure(s) since the last report")]
    private partial void LogReadFailed(Exception error, string path, int unlogged);

    [LoggerMessage(Level = LogLevel.Debug, Message = "removed orphaned spool file {Path}")]
    private partial void LogOrphanDeleted(string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "removed {Removed} orphaned spool file(s) older than {Grace} (an envelope "
        + "without its payload, a payload without its envelope, or an abandoned temporary file); {Total} removed since start")]
    private partial void LogOrphansRemoved(int removed, TimeSpan grace, long total);

    [LoggerMessage(Level = LogLevel.Error, Message = "could not delete orphaned spool file {Path} (unpaired for longer than "
        + "{Grace}); it is never admitted, and the delete is retried on the next pass. {Unlogged} further orphan delete "
        + "failure(s) since the last report")]
    private partial void LogOrphanDeleteFailed(Exception error, string path, TimeSpan grace, int unlogged);
}
