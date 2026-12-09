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
/// <para>A malformed envelope (not JSON, not an envelope, or naming no payload) can never be delivered (TOBS-123). It is
/// skipped and reported as malformed until its last write is older than <see cref="OrphanGrace"/>; then it is an
/// orphan and is removed with the payload it names, when that can be read from it and no other envelope claims it, or
/// on its own otherwise. An envelope whose <c>payload_file</c> is rooted or resolves outside the spool directory is
/// rejected: its payload is never read or deleted, and it is reported until an operator removes it.</para>
/// <para>A spool directory that cannot be listed (a permission error on the directory itself) never fails the read: the
/// read hands out nothing and the reader reports the spool as unreadable until a listing succeeds (TOBS-123).</para>
/// <para>A full hold pauses admission only: held deletes are retried, orphans removed and read errors tracked on every
/// read while paused, and only the handing out of new events waits (TOBS-123).</para>
/// <para>An event the evaluator cannot consume is not retried forever (TOBS-133), matching the Valkey tier
/// (TOBS-132). The evaluator records each failure (<see cref="RecordFailureAsync"/>). A failure that is not transient
/// counts against the event, and its next attempt waits out an exponential backoff (<see cref="RetryBackoff"/>
/// doubling to <see cref="MaxRetryBackoff"/>) during which nothing behind it is handed out, so arrival order holds
/// (ADR 0008). Once it has failed <see cref="MaxAttempts"/> times it is handed out with a
/// <see cref="RawBucketItem.QuarantineReason"/> naming the last error, and the evaluator quarantines it instead of
/// letting it stop the spool. A transient failure (the store was unreachable or timed out) is never counted, so an
/// outage of any length quarantines nothing. The counts are kept in memory: a restart starts them again, and an event
/// that kills the evaluator outright is not counted (the Valkey tier counts that case through its delivery
/// count).</para>
/// <para>A read never loads the backlog (TOBS-168). The arrival order is the envelope's received-at (then receipt id),
/// so every envelope is read once, parsed and remembered by path (with the length and last write time it had) until
/// its file leaves the spool; later reads order from that memory without opening it again. Payloads are read only for
/// the events a read hands out, in order, so memory for payload bytes is bounded by the batch whatever the size of the
/// backlog, and draining N events reads each file once instead of once per batch. What stays per event is its envelope
/// metadata, the same order of size as the directory listing every pass already holds. A payload that cannot be read is
/// found when its event comes up to be handed out, and is reported as unreadable until a read succeeds.</para>
/// </remarks>
public sealed partial class FileSpoolRawBucketReader : IRawBucketReader, IRawBucketFaultSource, IRawBucketFailureRecorder
{
    /// <summary>The default for <see cref="MaxAttempts"/>: the same as the Valkey tier's delivery limit.</summary>
    public const int DefaultMaxAttempts = 10;

    // The longest error kept for a quarantine reason.
    private const int MaxErrorLength = 2000;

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
    private readonly string _dirPrefix; // the spool directory's full path, ending in a separator
    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly Action<string> _deleteFile;
    private readonly Func<string, byte[]> _readFile;
    private readonly Func<string, IReadOnlyList<FileInfo>> _listFiles;

    private readonly Lock _gate = new();
    // Acknowledged events with at least one file still on disk, by envelope path.
    private readonly Dictionary<string, HeldItem> _held = new(StringComparer.Ordinal);
    private DateTimeOffset _nextRetryAt = DateTimeOffset.MinValue;
    private string _lastError = "";
    // Events the evaluator failed to consume, by envelope path (TOBS-133). Only the event a drain stopped on gets an
    // entry, so this stays small; an entry goes when its event is acknowledged or leaves the spool.
    private readonly Dictionary<string, FailedItem> _failed = new(StringComparer.Ordinal);

    // From the latest read pass (TOBS-118).
    private int _unreadable;
    private int _undeletableOrphans;
    private int _malformed;
    private int _unsafePayloadPaths;
    private bool _spoolUnreadable;
    private DateTimeOffset? _passFaultSince;
    private long _orphansRemoved;
    private DateTimeOffset? _lastOrphanRemovedAt;

    private readonly LogThrottle _deleteLog = new();
    private readonly LogThrottle _pauseLog = new();
    private readonly LogThrottle _readLog = new();
    private readonly LogThrottle _orphanLog = new();
    private readonly LogThrottle _malformedLog = new();
    private readonly LogThrottle _unsafeLog = new();
    private readonly LogThrottle _listLog = new();

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private sealed record FileHandle(string EnvelopePath, string PayloadPath);

    // Serializes read passes: the envelope memory below is only touched by a pass.
    private readonly Lock _passGate = new();
    // Envelopes already read, by envelope path (TOBS-168). An entry goes when its file leaves the listing, or when the
    // file's length or last write time no longer match.
    private readonly Dictionary<string, KnownEnvelope> _envelopes = new(StringComparer.Ordinal);
    // Envelope paths whose payload could not be read on the last attempt; still reported while not attempted again.
    private readonly HashSet<string> _unreadablePayloads = new(StringComparer.Ordinal);

    private enum EnvelopeKind
    {
        Ready,     // a valid envelope; PayloadPath is its resolved payload
        Malformed, // never deliverable; PayloadPath is the payload it names, when that resolves inside the spool
        Unsafe,    // names a payload outside the spool; UnsafePayloadFile is what it names
    }

    // What one envelope file said, kept so a later pass need not read it again.
    private sealed record KnownEnvelope(
        long Length, DateTime LastWriteUtc, EnvelopeKind Kind, RawEnvelope? Envelope, string? PayloadPath, string? UnsafePayloadFile);

    // An event a pass may hand out: its payload is not read until it is.
    private readonly record struct Candidate(string EnvelopePath, string PayloadPath, RawEnvelope Envelope);

    // Arrival order (ADR 0008): received-at, then receipt id, then envelope path so equal keys still sort the same way.
    private sealed class ArrivalOrder : IComparer<Candidate>
    {
        public static readonly ArrivalOrder Instance = new();

        public int Compare(Candidate x, Candidate y)
        {
            var c = x.Envelope.ReceivedAt.CompareTo(y.Envelope.ReceivedAt);
            if (c == 0)
                c = string.CompareOrdinal(x.Envelope.ReceiptId, y.Envelope.ReceiptId);
            return c != 0 ? c : string.CompareOrdinal(x.EnvelopePath, y.EnvelopePath);
        }
    }

    // What one pass could not use (TOBS-118, TOBS-123).
    private struct PassCounts
    {
        public int Unreadable;
        public int Malformed;
        public int UnsafePayloadPaths;
    }

    private sealed class FailedItem
    {
        public int Counted { get; set; }        // failures that were not transient
        public string LastError { get; set; } = "";
        public DateTimeOffset LastFailedAt { get; set; }
    }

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

    /// <summary>Test seams: <paramref name="deleteFile"/> replaces <see cref="File.Delete"/>,
    /// <paramref name="readFile"/> replaces <see cref="File.ReadAllBytes(string)"/> and <paramref name="listFiles"/>
    /// replaces listing the spool directory (a missing directory lists as empty), so a delete, read or listing that
    /// fails can be simulated the same way on every platform.</summary>
    internal FileSpoolRawBucketReader(
        string spoolDirectory, ILogger? logger, TimeProvider? timeProvider, Action<string> deleteFile,
        Func<string, byte[]>? readFile = null, Func<string, IReadOnlyList<FileInfo>>? listFiles = null)
    {
        _dir = spoolDirectory;
        var full = Path.GetFullPath(spoolDirectory);
        _dirPrefix = Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
        _log = logger ?? NullLogger.Instance;
        _time = timeProvider ?? TimeProvider.System;
        _deleteFile = deleteFile;
        _readFile = readFile ?? File.ReadAllBytes;
        _listFiles = listFiles ?? ListSpool;
    }

    private static IReadOnlyList<FileInfo> ListSpool(string dir) =>
        Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles().ToList() : [];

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

    /// <summary>Failures, not counting transient ones, after which an event is handed out for quarantine instead of
    /// being retried (TOBS-133). At least 1.</summary>
    public int MaxAttempts { get; init; } = DefaultMaxAttempts;

    /// <summary>The wait before retrying an event after its first counted failure; it doubles with each further one up
    /// to <see cref="MaxRetryBackoff"/>. Nothing behind the event is handed out while it waits.</summary>
    public TimeSpan RetryBackoff { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait between retries of one event.</summary>
    public TimeSpan MaxRetryBackoff { get; init; } = TimeSpan.FromMinutes(1);

    public RawBucketFault? CurrentFault
    {
        get
        {
            lock (_gate)
            {
                var faulted = _held.Count > 0 || _unreadable > 0 || _undeletableOrphans > 0 || _malformed > 0
                    || _unsafePayloadPaths > 0 || _spoolUnreadable;
                if (!faulted && _orphansRemoved == 0)
                    return null;
                DateTimeOffset? since = _held.Count > 0 ? _held.Values.Min(h => h.Since) : null;
                if (_passFaultSince is { } passSince && (since is null || passSince < since))
                    since = passSince;
                return new RawBucketFault(
                    _held.Count, faulted ? since : null, faulted ? _lastError : "", AdmissionPaused: _held.Count >= MaxHeldItems,
                    _unreadable, _undeletableOrphans, _orphansRemoved, _lastOrphanRemovedAt,
                    _malformed, _unsafePayloadPaths, _spoolUnreadable);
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
        }

        // A full hold (room <= 0) pauses admission only: the pass still runs, so orphans are removed and read errors,
        // malformed envelopes and unsafe payload paths are tracked while paused (TOBS-123).
        IReadOnlyList<RawBucketItem> ordered = [];
        lock (_passGate)
        {
            if (TryList(out var files))
                ordered = Pass(files, Math.Min(maxItems, room), ct);
        }

        if (room <= 0)
        {
            lock (_gate)
                LogPausedIfDue();
        }
        return Task.FromResult(ordered);
    }

    // Hands out up to <paramref name="take"/> candidates in arrival order, reading the payload of each as it goes
    // (TOBS-168): nothing past the batch is read. A payload that cannot be read is skipped and the next one taken.
    // TOBS-133: an event that has failed too often goes out flagged for quarantine; one still waiting out its backoff
    // holds back itself and everything after it, so arrival order holds.
    private List<RawBucketItem> TakeInOrder(List<Candidate> candidates, int take, ref int unreadable, CancellationToken ct)
    {
        var result = new List<RawBucketItem>();
        var attempted = new HashSet<string>(StringComparer.Ordinal);
        if (take > 0 && candidates.Count > 0)
        {
            // Heapify is linear, and each event taken costs a log: no full sort of the backlog per batch.
            var queue = new PriorityQueue<Candidate, Candidate>(candidates.Select(c => (c, c)), ArrivalOrder.Instance);
            var limit = Math.Max(1, MaxAttempts);
            var now = _time.GetUtcNow();
            while (result.Count < take && queue.TryDequeue(out var next, out _))
            {
                ct.ThrowIfCancellationRequested();
                attempted.Add(next.EnvelopePath);
                if (!TryRead(next.PayloadPath, ref unreadable, out var payload, out var failedToRead))
                {
                    if (failedToRead)
                        _unreadablePayloads.Add(next.EnvelopePath);
                    else
                        _unreadablePayloads.Remove(next.EnvelopePath);
                    continue;
                }
                _unreadablePayloads.Remove(next.EnvelopePath);

                var item = new RawBucketItem(next.Envelope, payload, new FileHandle(next.EnvelopePath, next.PayloadPath));
                lock (_gate)
                {
                    if (_failed.TryGetValue(next.EnvelopePath, out var failed))
                    {
                        if (failed.Counted >= limit)
                        {
                            LogGivingUp(item.Envelope.ReceiptId, failed.Counted);
                            result.Add(item with
                            {
                                QuarantineReason = $"failed {failed.Counted} times without being consumed (limit {limit}); "
                                    + $"last error: {failed.LastError}",
                            });
                            continue;
                        }
                        if (now - failed.LastFailedAt < BackoffAfter(failed.Counted))
                            break; // it holds back itself and everything after it
                    }
                }
                result.Add(item);
            }
        }

        // A payload that failed before and was not attempted this pass is still unreadable as far as anyone knows.
        if (_unreadablePayloads.Count == 0)
            return result;
        var stillCandidates = new HashSet<string>(candidates.Select(c => c.EnvelopePath), StringComparer.Ordinal);
        _unreadablePayloads.RemoveWhere(p => !stillCandidates.Contains(p));
        foreach (var path in _unreadablePayloads)
        {
            if (!attempted.Contains(path))
                unreadable++;
        }
        return result;
    }

    // Exponential: RetryBackoff after the first counted failure, doubling up to MaxRetryBackoff. None before any.
    private TimeSpan BackoffAfter(int counted)
    {
        if (counted <= 0 || RetryBackoff <= TimeSpan.Zero)
            return TimeSpan.Zero;
        var ms = RetryBackoff.TotalMilliseconds * Math.Pow(2, Math.Min(counted - 1, 30));
        return TimeSpan.FromMilliseconds(Math.Min(ms, MaxRetryBackoff.TotalMilliseconds));
    }

    /// <summary>Remember why an event could not be consumed (TOBS-133). A failure that is not transient counts towards
    /// <see cref="MaxAttempts"/>. Never throws.</summary>
    public Task RecordFailureAsync(RawBucketItem item, Exception error, bool transient, CancellationToken ct = default)
    {
        if (item.Handle is not FileHandle h)
            return Task.CompletedTask;
        var text = $"{error.GetType().Name}: {error.Message}";
        if (text.Length > MaxErrorLength)
            text = text[..MaxErrorLength];
        lock (_gate)
        {
            if (!_failed.TryGetValue(h.EnvelopePath, out var failed))
                _failed[h.EnvelopePath] = failed = new FailedItem();
            if (!transient)
                failed.Counted++;
            failed.LastError = text;
            failed.LastFailedAt = _time.GetUtcNow();
            if (transient)
                LogTransientFailure(item.Envelope.ReceiptId, text);
            else
                LogCountedFailure(item.Envelope.ReceiptId, failed.Counted, Math.Max(1, MaxAttempts), BackoffAfter(failed.Counted), text);
        }
        return Task.CompletedTask;
    }

    // Lists the spool directory. False when it cannot be listed; the fault is recorded and nothing is read this pass.
    private bool TryList(out IReadOnlyList<FileInfo> files)
    {
        try
        {
            files = _listFiles(_dir);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            files = []; // removed since the check
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            lock (_gate)
                ListingFailed(ex);
            files = [];
            return false;
        }
    }

    // One pass over a listing: orders every ready event from its envelope, hands out up to <paramref name="take"/> of
    // them with their payloads, and records this pass's faults and removes its orphans. Caller holds _passGate.
    private List<RawBucketItem> Pass(IReadOnlyList<FileInfo> files, int take, CancellationToken ct)
    {
        if (files.Count == 0)
        {
            _envelopes.Clear();
            _unreadablePayloads.Clear();
            lock (_gate)
            {
                _failed.Clear();
                EndPass([], default);
            }
            return [];
        }

        var listed = new HashSet<string>(files.Select(f => f.FullName), StringComparer.Ordinal);
        var now = _time.GetUtcNow();
        var orphans = new List<string>();
        var counts = new PassCounts();
        // Payloads an envelope accounts for: by its payload_file, or by sharing its name (an envelope that could not
        // be read or parsed still claims its payload; the exporter names the pair <id>.<signal>.otlp/.json).
        var pairedPayloads = new HashSet<string>(StringComparer.Ordinal);
        // Payloads named by malformed envelopes being removed as orphans; removed too unless another envelope claims them.
        var malformedPayloads = new List<string>();
        var candidates = new List<Candidate>();

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var envPath = file.FullName;
            if (!envPath.EndsWith(EnvelopeSuffix, StringComparison.Ordinal))
                continue;
            var sameNamePayload = envPath[..^EnvelopeSuffix.Length] + PayloadSuffix;
            if (IsHeld(envPath))
            {
                pairedPayloads.Add(sameNamePayload);
                continue; // consumed already; only its delete is outstanding
            }

            if (Know(file, ref counts.Unreadable) is not { } known)
            {
                pairedPayloads.Add(sameNamePayload);
                continue;
            }

            if (known.Kind == EnvelopeKind.Malformed)
            {
                // Malformed: never deliverable. Reported until past the grace period, then removed as an orphan.
                var namedPath = known.PayloadPath;
                if (IsPastGrace(file, now))
                {
                    orphans.Add(envPath);
                    if (namedPath is not null)
                        malformedPayloads.Add(namedPath);
                    // The same-name payload is not claimed: with its envelope gone it is an ordinary unpaired payload.
                }
                else
                {
                    pairedPayloads.Add(sameNamePayload);
                    if (namedPath is not null)
                        pairedPayloads.Add(namedPath);
                    counts.Malformed++;
                    lock (_gate)
                    {
                        _lastError = $"spool envelope {file.Name} is malformed";
                        if (_malformedLog.TryEnter(now, ErrorLogInterval) is { } unlogged)
                            LogMalformed(file.FullName, OrphanGrace, unlogged);
                    }
                }
                continue;
            }

            if (known.Kind == EnvelopeKind.Unsafe)
            {
                // Rejected: its payload is never read or deleted, and the envelope stays for an operator to inspect.
                pairedPayloads.Add(sameNamePayload);
                counts.UnsafePayloadPaths++;
                lock (_gate)
                {
                    _lastError = $"spool envelope {file.Name} names a payload outside the spool directory";
                    if (_unsafeLog.TryEnter(now, ErrorLogInterval) is { } unlogged)
                        LogUnsafePayloadPath(file.FullName, known.UnsafePayloadFile ?? "", unlogged);
                }
                continue;
            }

            var payloadPath = known.PayloadPath!;
            pairedPayloads.Add(sameNamePayload);
            pairedPayloads.Add(payloadPath);
            // The listing answers for nearly every payload; only one it does not show is looked up on disk.
            if (!listed.Contains(payloadPath) && !File.Exists(payloadPath))
            {
                // The payload is always written before its envelope, so it is gone, not late.
                if (IsPastGrace(file, now))
                    orphans.Add(envPath);
                continue;
            }

            candidates.Add(new Candidate(envPath, payloadPath, known.Envelope!));
        }

        // Forget envelopes that left the spool, so the memory follows the spool and not its history.
        if (_envelopes.Count > 0)
        {
            foreach (var path in _envelopes.Keys.Where(p => !listed.Contains(p)).ToList())
                _envelopes.Remove(path);
        }

        var items = TakeInOrder(candidates, take, ref counts.Unreadable, ct);

        // Only a listed payload file (never another envelope, never a file outside the listing) that no other envelope
        // claims goes with its malformed envelope.
        foreach (var path in malformedPayloads)
        {
            if (path.EndsWith(PayloadSuffix, StringComparison.Ordinal) && listed.Contains(path) && !pairedPayloads.Contains(path))
                orphans.Add(path);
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
        {
            // A failed event whose envelope has left the spool (removed by hand) is forgotten.
            foreach (var path in _failed.Keys.Where(p => !listed.Contains(p)).ToList())
                _failed.Remove(path);
            EndPass(orphans.Distinct(StringComparer.Ordinal).ToList(), counts);
        }
        return items;
    }

    // What an envelope file says: remembered from an earlier pass while its length and last write time are unchanged,
    // read and parsed otherwise (TOBS-168). Null when it could not be read this pass (vanished, or counted unreadable);
    // such a file is not remembered, so the next pass reads it again.
    private KnownEnvelope? Know(FileInfo file, ref int unreadable)
    {
        var path = file.FullName;
        var stamp = Stamp(file);
        if (stamp is { } s && _envelopes.TryGetValue(path, out var known)
            && known.Length == s.Length && known.LastWriteUtc == s.LastWriteUtc)
            return known;

        _envelopes.Remove(path);
        if (!TryRead(path, ref unreadable, out var bytes, out _))
            return null;

        if (ParseEnvelope(bytes, out var named) is not { } env)
        {
            var namedPath = named is not null && TryResolvePayload(named, out var p) ? p : null;
            known = new KnownEnvelope(0, default, EnvelopeKind.Malformed, null, namedPath, null);
        }
        else if (!TryResolvePayload(env.PayloadFile, out var payloadPath))
            known = new KnownEnvelope(0, default, EnvelopeKind.Unsafe, null, null, env.PayloadFile);
        else
            known = new KnownEnvelope(0, default, EnvelopeKind.Ready, env, payloadPath, null);

        // Remembered only against a stamp taken before the read: a file rewritten since is read again next pass.
        if (stamp is { } before)
            _envelopes[path] = known with { Length = before.Length, LastWriteUtc = before.LastWriteUtc };
        return known;
    }

    // The listing's length and last write time for a file, or null when they cannot be had (it vanished).
    private static (long Length, DateTime LastWriteUtc)? Stamp(FileInfo file)
    {
        try
        {
            return (file.Length, file.LastWriteTimeUtc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The envelope, or null when it is malformed: not JSON, not an envelope, or naming no payload. For a malformed one,
    // <paramref name="payloadFile"/> is the payload_file it names when that can still be read from it.
    private static RawEnvelope? ParseEnvelope(byte[] bytes, out string? payloadFile)
    {
        payloadFile = null;
        try
        {
            var env = JsonSerializer.Deserialize<RawEnvelope>(bytes);
            if (env is not null && !string.IsNullOrEmpty(env.PayloadFile))
                return env;
        }
        catch (JsonException)
        {
            // Not an envelope; it may still be JSON that names its payload.
        }

        try
        {
            using var doc = JsonDocument.Parse(bytes);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("payload_file", out var named)
                && named.ValueKind == JsonValueKind.String
                && named.GetString() is { Length: > 0 } name)
                payloadFile = name;
        }
        catch (JsonException)
        {
            // Not JSON at all.
        }
        return null;
    }

    // Resolves a payload_file against the spool directory. False when it is rooted or resolves outside the directory,
    // or is not a valid path: such a payload is never read or deleted (TOBS-123).
    private bool TryResolvePayload(string payloadFile, out string path)
    {
        path = "";
        if (string.IsNullOrEmpty(payloadFile) || payloadFile.Contains('\0') || Path.IsPathRooted(payloadFile))
            return false;
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(_dirPrefix, payloadFile));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        if (full.Length <= _dirPrefix.Length || !full.StartsWith(_dirPrefix, PathComparison))
            return false;
        path = full;
        return true;
    }

    public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default)
    {
        if (item.Handle is not FileHandle h)
            return Task.CompletedTask;

        lock (_gate)
            _failed.Remove(h.EnvelopePath);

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
    // read (counted as unreadable and logged, and <paramref name="failed"/> set).
    private bool TryRead(string path, ref int unreadable, out byte[] bytes, out bool failed)
    {
        failed = false;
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
            failed = true;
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

    // Caller holds _gate. Removes this pass's orphans and records what the pass could not read, use or remove.
    private void EndPass(List<string> orphans, PassCounts counts)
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

        if (_spoolUnreadable)
            LogSpoolListable(_dir);
        _spoolUnreadable = false;
        _listLog.ResetCount();
        _unreadable = counts.Unreadable;
        _malformed = counts.Malformed;
        _unsafePayloadPaths = counts.UnsafePayloadPaths;
        _undeletableOrphans = undeletable;
        if (counts.Unreadable > 0 || undeletable > 0 || counts.Malformed > 0 || counts.UnsafePayloadPaths > 0)
            _passFaultSince ??= now;
        else
            _passFaultSince = null;
        ClearErrorIfHealthy();
    }

    // Caller holds _gate. The spool directory could not be listed: nothing in it is known this pass, so the per-file
    // counts are cleared and the spool is reported unreadable until a listing succeeds.
    private void ListingFailed(Exception error)
    {
        var now = _time.GetUtcNow();
        _spoolUnreadable = true;
        _unreadable = 0;
        _malformed = 0;
        _unsafePayloadPaths = 0;
        _undeletableOrphans = 0;
        _passFaultSince ??= now;
        _lastError = error.Message;
        if (_listLog.TryEnter(now, ErrorLogInterval) is { } unlogged)
            LogListFailed(error, _dir, unlogged);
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
        if (_held.Count == 0 && _unreadable == 0 && _undeletableOrphans == 0 && _malformed == 0 && _unsafePayloadPaths == 0
            && !_spoolUnreadable)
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
        + "which is as many as the reader holds; no new event is handed out until deletes succeed. Last error: {LastError}")]
    private partial void LogAdmissionPaused(int held, string lastError);

    [LoggerMessage(Level = LogLevel.Debug, Message = "spool file {Path} vanished before it could be read; skipped")]
    private partial void LogVanished(string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "could not read spool file {Path}; it is skipped and read again on the "
        + "next pass, and the rest of the pass continues. {Unlogged} further read failure(s) since the last report")]
    private partial void LogReadFailed(Exception error, string path, int unlogged);

    [LoggerMessage(Level = LogLevel.Debug, Message = "removed orphaned spool file {Path}")]
    private partial void LogOrphanDeleted(string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "removed {Removed} orphaned spool file(s) older than {Grace} (an envelope "
        + "without its payload, a payload without its envelope, a malformed envelope or its payload, or an abandoned "
        + "temporary file); {Total} removed since start")]
    private partial void LogOrphansRemoved(int removed, TimeSpan grace, long total);

    [LoggerMessage(Level = LogLevel.Error, Message = "could not delete orphaned spool file {Path} (unpaired for longer than "
        + "{Grace}); it is never admitted, and the delete is retried on the next pass. {Unlogged} further orphan delete "
        + "failure(s) since the last report")]
    private partial void LogOrphanDeleteFailed(Exception error, string path, TimeSpan grace, int unlogged);

    [LoggerMessage(Level = LogLevel.Warning, Message = "spool envelope {Path} is malformed (not JSON, not an envelope, or naming "
        + "no payload); it is never admitted, and is removed with its payload once older than {Grace}. {Unlogged} further "
        + "malformed envelope(s) since the last report")]
    private partial void LogMalformed(string path, TimeSpan grace, int unlogged);

    [LoggerMessage(Level = LogLevel.Error, Message = "spool envelope {Path} names payload {PayloadFile}, which is rooted or "
        + "outside the spool directory; it is rejected, its payload is never read or deleted, and the envelope is left for "
        + "an operator to inspect and remove. {Unlogged} further rejected envelope(s) since the last report")]
    private partial void LogUnsafePayloadPath(string path, string payloadFile, int unlogged);

    [LoggerMessage(Level = LogLevel.Error, Message = "could not list the spool directory {Dir}; nothing is read until it can be "
        + "listed, and the listing is retried on every pass. {Unlogged} further listing failure(s) since the last report")]
    private partial void LogListFailed(Exception error, string dir, int unlogged);

    [LoggerMessage(Level = LogLevel.Information, Message = "the spool directory {Dir} can be listed again")]
    private partial void LogSpoolListable(string dir);

    [LoggerMessage(Level = LogLevel.Warning, Message = "spool event {ReceiptId} could not be consumed (failure {Count} of "
        + "{Limit}); it is retried after {Backoff}, and nothing behind it is admitted until then: {Error}")]
    private partial void LogCountedFailure(string receiptId, int count, int limit, TimeSpan backoff, string error);

    // Debug: the drain loop already logs every failed drain as an error.
    [LoggerMessage(Level = LogLevel.Debug, Message = "spool event {ReceiptId} hit a transient failure; it is retried on the "
        + "next drain and not counted towards quarantine: {Error}")]
    private partial void LogTransientFailure(string receiptId, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "spool event {ReceiptId} failed {Count} times without being consumed; "
        + "handing it out for quarantine")]
    private partial void LogGivingUp(string receiptId, int count);
}
