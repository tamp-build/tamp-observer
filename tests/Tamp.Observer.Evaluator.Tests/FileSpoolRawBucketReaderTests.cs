using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.RawBucket.FileSpool;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-116: a consumed spool event whose files cannot be deleted is held as consumed, never handed out again, logged
/// once and retried for delete. TOBS-118: a file that cannot be read is skipped without failing the pass, and orphans
/// (half a pair, or an abandoned temporary file) are removed once past the grace period and reported. Deletes and
/// reads that fail are simulated through the reader's seams, so each failure is the same on Windows and Linux (a
/// read-only attribute, a lock or an unwritable directory behave differently on each). File ages are set on the
/// files themselves, relative to the test clock.
/// </summary>
public sealed class FileSpoolRawBucketReaderTests : IDisposable
{
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tobs-spool-unit-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
    private readonly ListLogger _log = new();
    private readonly HashSet<string> _denied = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<string, Exception>> _readFailures = new(StringComparer.Ordinal);

    public FileSpoolRawBucketReaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public async Task An_undeletable_event_is_handed_out_once_across_drain_passes_and_logged_once()
    {
        var (envelope, payload) = Land("r1", 1);
        Deny(envelope, payload);
        var reader = Reader();

        var handedOut = new List<string>();
        for (var pass = 0; pass < 5; pass++)
        {
            handedOut.AddRange(await DrainPassAsync(reader));
            _time.Advance(TimeSpan.FromSeconds(2));
        }

        Assert.Equal(["r1"], handedOut);
        Assert.True(File.Exists(envelope));
        Assert.True(File.Exists(payload));
        var error = Assert.Single(_log.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("r1", error.Message, StringComparison.Ordinal);
        var fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.Equal(1, fault.HeldItems);
        Assert.False(fault.AdmissionPaused);
        Assert.Contains("denied", fault.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_delete_is_retried_on_the_retry_interval_and_succeeds_once_permitted()
    {
        var (envelope, payload) = Land("r1", 1);
        Deny(envelope, payload);
        var reader = Reader();
        Assert.Equal(["r1"], await DrainPassAsync(reader));

        _denied.Clear();
        _time.Advance(Retry - TimeSpan.FromSeconds(1));
        Assert.Empty(await DrainPassAsync(reader));
        Assert.True(File.Exists(envelope)); // not retried before the interval

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(await DrainPassAsync(reader));
        Assert.False(File.Exists(envelope));
        Assert.False(File.Exists(payload));
        Assert.Null(reader.CurrentFault);
        Assert.Single(_log.Entries, e => e.Level == LogLevel.Error); // the retries never logged an error
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("deleted 1 held", StringComparison.Ordinal));
    }

    [Fact]
    public async Task New_events_keep_flowing_while_another_is_held()
    {
        var (envelope, payload) = Land("r1", 1);
        Deny(envelope, payload);
        var reader = Reader();
        Assert.Equal(["r1"], await DrainPassAsync(reader));

        Land("r2", 2);
        Assert.Equal(["r2"], await DrainPassAsync(reader));
        Assert.Empty(await DrainPassAsync(reader));
        Assert.Equal(1, reader.CurrentFault?.HeldItems);
    }

    [Fact]
    public async Task Failures_inside_the_log_interval_are_counted_into_the_next_error_line()
    {
        var reader = Reader();
        foreach (var (receipt, order) in new[] { ("r1", 1), ("r2", 2) })
        {
            var (e, p) = Land(receipt, order);
            Deny(e, p);
        }
        Assert.Equal(["r1", "r2"], await DrainPassAsync(reader));
        Assert.Single(_log.Entries, e => e.Level == LogLevel.Error); // r2 inside the interval: counted, not logged

        _time.Advance(TimeSpan.FromMinutes(1));
        var (e3, p3) = Land("r3", 3);
        Deny(e3, p3);
        Assert.Equal(["r3"], await DrainPassAsync(reader));

        var errors = _log.Entries.Where(e => e.Level == LogLevel.Error).ToList();
        Assert.Equal(2, errors.Count);
        Assert.Contains("3 event(s) held; 1 further delete failure(s)", errors[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_full_hold_pauses_admission_rather_than_forget_an_event()
    {
        var reader = Reader(maxHeld: 2);
        foreach (var (receipt, order) in new[] { ("r1", 1), ("r2", 2), ("r3", 3) })
        {
            var (e, p) = Land(receipt, order);
            Deny(e, p);
        }

        // Only as many events as the hold has room for are handed out.
        Assert.Equal(["r1", "r2"], await DrainPassAsync(reader));
        Assert.Empty(await DrainPassAsync(reader));
        Assert.True(reader.CurrentFault?.AdmissionPaused);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("admission paused", StringComparison.Ordinal));

        _denied.Clear();
        _time.Advance(Retry);
        Assert.Equal(["r3"], await DrainPassAsync(reader));
        Assert.Null(reader.CurrentFault);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task An_event_with_one_file_deleted_is_never_handed_out_again_even_by_a_new_reader()
    {
        var (envelope, payload) = Land("r1", 1);
        Deny(envelope); // the payload goes, the envelope stays
        Assert.Equal(["r1"], await DrainPassAsync(Reader()));
        Assert.True(File.Exists(envelope));
        Assert.False(File.Exists(payload));

        // A restarted evaluator has no hold, but an envelope without its payload is never ready.
        Assert.Empty(await DrainPassAsync(Reader()));
    }

    [Fact]
    public async Task A_restarted_reader_hands_out_an_event_whose_files_both_survived_once_more_and_holds_it_again()
    {
        // The documented restart behavior: the hold is in memory, so a new process admits such an event once more.
        var (envelope, payload) = Land("r1", 1);
        Deny(envelope, payload);
        Assert.Equal(["r1"], await DrainPassAsync(Reader()));

        var restarted = Reader();
        Assert.Equal(["r1"], await DrainPassAsync(restarted));
        Assert.Empty(await DrainPassAsync(restarted));
        Assert.Equal(1, restarted.CurrentFault?.HeldItems);
    }

    [Fact]
    public async Task Deletes_that_succeed_leave_no_fault_and_log_nothing()
    {
        Land("r1", 1);
        var reader = Reader();
        Assert.Equal(["r1"], await DrainPassAsync(reader));
        Assert.Empty(Directory.GetFiles(_dir));
        Assert.Null(reader.CurrentFault);
        Assert.Empty(_log.Entries);
    }

    // ----- TOBS-118: per-file read errors -----

    [Fact]
    public async Task A_file_that_vanishes_before_it_is_read_is_skipped_quietly_and_the_pass_continues()
    {
        var (gone, _) = Land("r1", 1);
        Land("r2", 2);
        _readFailures[gone] = path => new FileNotFoundException("gone", path);
        var reader = Reader();

        Assert.Equal(["r2"], await DrainPassAsync(reader));
        Assert.Null(reader.CurrentFault);
        Assert.DoesNotContain(_log.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Theory]
    [InlineData("envelope", "io")]
    [InlineData("envelope", "access")]
    [InlineData("payload", "io")]
    [InlineData("payload", "access")]
    public async Task An_unreadable_file_is_skipped_logged_once_and_reported_until_it_can_be_read(string which, string error)
    {
        var (envelope, payload) = Land("r1", 1);
        Land("r2", 2);
        _readFailures[which == "envelope" ? envelope : payload] = path => error == "io"
            ? new IOException($"The process cannot access the file '{path}' because it is being used by another process.")
            : new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
        var reader = Reader();

        // The other event drains; the unreadable one is skipped on every pass, never deleted, logged once.
        Assert.Equal(["r2"], await DrainPassAsync(reader));
        for (var pass = 0; pass < 3; pass++)
        {
            _time.Advance(TimeSpan.FromSeconds(2));
            Assert.Empty(await DrainPassAsync(reader));
        }
        Assert.True(File.Exists(envelope));
        Assert.True(File.Exists(payload));
        var logged = Assert.Single(_log.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("could not read spool file", logged.Message, StringComparison.Ordinal);
        var fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.True(fault.IsFaulted);
        Assert.Equal((1, 0, 0), (fault.UnreadableItems, fault.HeldItems, fault.UndeletableOrphans));
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero), fault.Since);
        Assert.False(string.IsNullOrEmpty(fault.LastError));

        // Readable again: handed out, and the fault clears.
        _readFailures.Clear();
        Assert.Equal(["r1"], await DrainPassAsync(reader));
        Assert.Null(reader.CurrentFault);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Read_failures_inside_the_log_interval_are_counted_into_the_next_error_line()
    {
        foreach (var (receipt, order) in new[] { ("r1", 1), ("r2", 2) })
            _readFailures[Land(receipt, order).Envelope] = path => new IOException("locked");
        var reader = Reader();

        Assert.Empty(await DrainPassAsync(reader));
        Assert.Single(_log.Entries, e => e.Level == LogLevel.Error);
        Assert.Equal(2, reader.CurrentFault?.UnreadableItems);

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Empty(await DrainPassAsync(reader));
        var errors = _log.Entries.Where(e => e.Level == LogLevel.Error).ToList();
        Assert.Equal(2, errors.Count);
        Assert.Contains("1 further read failure(s)", errors[1].Message, StringComparison.Ordinal);
    }

    // ----- TOBS-118: orphans -----

    [Fact]
    public async Task An_envelope_whose_payload_is_gone_is_removed_once_past_the_grace_period_and_counted()
    {
        var (envelope, payload) = Land("r1", 1);
        File.Delete(payload);
        var reader = Reader();

        Assert.Empty(await DrainPassAsync(reader));
        Assert.True(File.Exists(envelope)); // inside the grace period
        Assert.Null(reader.CurrentFault);

        _time.Advance(Grace + TimeSpan.FromSeconds(1));
        Assert.Empty(await DrainPassAsync(reader));
        Assert.False(File.Exists(envelope));
        var report = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.False(report.IsFaulted);
        Assert.Equal(1, report.OrphansRemoved);
        Assert.Equal(_time.GetUtcNow(), report.LastOrphanRemovedAt);
        Assert.Null(report.Since);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("removed 1 orphaned", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_payload_with_no_envelope_is_left_while_it_may_be_in_flight_and_removed_once_past_the_grace_period()
    {
        var (envelope, payload) = Land("r1", 1);
        File.Delete(envelope);
        var reader = Reader();

        _time.Advance(Grace); // exactly the grace period: not past it
        Assert.Empty(await DrainPassAsync(reader));
        Assert.True(File.Exists(payload));

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(await DrainPassAsync(reader));
        Assert.False(File.Exists(payload));
        Assert.Equal(1, reader.CurrentFault?.OrphansRemoved);
    }

    [Fact]
    public async Task A_pair_still_being_written_is_never_taken_for_an_orphan()
    {
        // The collector's order: payload .tmp, renamed to .otlp, then envelope .tmp, renamed to .json.
        var payloadTemp = Write("w1.traces.otlp.tmp", Grace - TimeSpan.FromSeconds(1));
        var payloadOnly = Write("w2.traces.otlp", Grace - TimeSpan.FromSeconds(1));
        var envelopeTemp = Write("w2.traces.json.tmp", TimeSpan.Zero);
        var reader = Reader();

        Assert.Empty(await DrainPassAsync(reader));
        Assert.True(File.Exists(payloadTemp));
        Assert.True(File.Exists(payloadOnly));
        Assert.True(File.Exists(envelopeTemp));
        Assert.Null(reader.CurrentFault);
    }

    [Fact]
    public async Task Abandoned_temporary_files_are_removed_once_past_the_grace_period()
    {
        var payloadTemp = Write("a1.traces.otlp.tmp", Grace + TimeSpan.FromSeconds(1));
        var envelopeTemp = Write("a2.traces.json.tmp", Grace + TimeSpan.FromSeconds(1));
        var payload = Write("a2.traces.otlp", Grace + TimeSpan.FromSeconds(1)); // its envelope never landed
        var reader = Reader();

        Assert.Empty(await DrainPassAsync(reader));
        Assert.False(File.Exists(payloadTemp));
        Assert.False(File.Exists(envelopeTemp));
        Assert.False(File.Exists(payload));
        Assert.Equal(3, reader.CurrentFault?.OrphansRemoved);
    }

    [Fact]
    public async Task Paired_files_and_files_that_are_not_spool_files_are_never_removed_however_old()
    {
        var (envelope, payload) = Land("r1", 1);
        var malformed = Write("m1.traces.json", Grace * 2, "{ not json");
        var malformedPayload = Write("m1.traces.otlp", Grace * 2); // claimed by its malformed envelope's name
        var other = Write("notes.txt", Grace * 2);
        _denied.Add(envelope); // keep r1 on disk after it is consumed
        _denied.Add(payload);
        var reader = Reader();

        Assert.Equal(["r1"], await DrainPassAsync(reader));
        _time.Advance(Grace * 3); // r1's files are now old, but held as consumed
        Assert.Empty(await DrainPassAsync(reader));

        Assert.True(File.Exists(envelope));
        Assert.True(File.Exists(payload));
        Assert.True(File.Exists(malformed));
        Assert.True(File.Exists(malformedPayload));
        Assert.True(File.Exists(other));
        var fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.Equal((1, 0, 0L), (fault.HeldItems, fault.UndeletableOrphans, fault.OrphansRemoved));
    }

    [Fact]
    public async Task An_orphan_that_cannot_be_removed_is_a_fault_logged_once_and_retried_until_removed()
    {
        var (envelope, payload) = Land("r1", 1);
        File.Delete(payload);
        File.SetLastWriteTimeUtc(envelope, (_time.GetUtcNow() - Grace - TimeSpan.FromMinutes(1)).UtcDateTime);
        Land("r2", 2);
        _denied.Add(envelope);
        var reader = Reader();

        // The orphan does not stop the rest of the spool draining.
        Assert.Equal(["r2"], await DrainPassAsync(reader));
        for (var pass = 0; pass < 3; pass++)
        {
            _time.Advance(TimeSpan.FromSeconds(2));
            Assert.Empty(await DrainPassAsync(reader));
        }
        Assert.True(File.Exists(envelope));
        var logged = Assert.Single(_log.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("could not delete orphaned spool file", logged.Message, StringComparison.Ordinal);
        var fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.True(fault.IsFaulted);
        Assert.Equal((1, 0L, 0), (fault.UndeletableOrphans, fault.OrphansRemoved, fault.HeldItems));
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero), fault.Since);
        Assert.Contains("denied", fault.LastError, StringComparison.Ordinal);

        _denied.Clear();
        Assert.Empty(await DrainPassAsync(reader));
        Assert.False(File.Exists(envelope));
        fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.False(fault.IsFaulted);
        Assert.Equal((0, 1L, ""), (fault.UndeletableOrphans, fault.OrphansRemoved, fault.LastError));
    }

    [Fact]
    public async Task A_restarted_reader_removes_the_envelope_left_by_a_partial_delete_once_past_the_grace_period()
    {
        var (envelope, payload) = Land("r1", 1);
        Deny(envelope); // the payload goes, the envelope stays
        var first = Reader();
        Assert.Equal(["r1"], await DrainPassAsync(first));

        _time.Advance(Grace * 2);
        Assert.Empty(await DrainPassAsync(first));
        Assert.Equal(1, first.CurrentFault?.HeldItems); // owned by the hold, never counted as an orphan
        Assert.Equal(0, first.CurrentFault?.UndeletableOrphans);

        _denied.Clear();
        var restarted = Reader(); // has no hold: the leftover envelope is an orphan now
        Assert.Empty(await DrainPassAsync(restarted));
        Assert.False(File.Exists(envelope));
        Assert.False(File.Exists(payload));
        Assert.Equal(1, restarted.CurrentFault?.OrphansRemoved);
    }

    // One drain pass as the evaluator runs it: read the ready events, then acknowledge each.
    private static async Task<List<string>> DrainPassAsync(IRawBucketReader reader)
    {
        var items = await reader.ReadReadyAsync(500);
        foreach (var item in items)
            await reader.AcknowledgeAsync(item);
        return items.Select(i => i.Envelope.ReceiptId).ToList();
    }

    private FileSpoolRawBucketReader Reader(int maxHeld = FileSpoolRawBucketReader.DefaultMaxHeldItems) =>
        new(_dir, _log, _time,
            path =>
            {
                if (_denied.Contains(path))
                    throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
                File.Delete(path);
            },
            path => _readFailures.TryGetValue(path, out var fail) ? throw fail(path) : File.ReadAllBytes(path))
        {
            MaxHeldItems = maxHeld,
            RetryInterval = Retry,
            ErrorLogInterval = TimeSpan.FromMinutes(1),
            OrphanGrace = Grace,
        };

    private void Deny(params string[] paths)
    {
        foreach (var p in paths)
            _denied.Add(p);
    }

    private (string Envelope, string Payload) Land(string receipt, int secondsAfterStart)
    {
        var payloadName = $"{receipt}.traces.otlp";
        var payload = Path.Combine(_dir, payloadName);
        File.WriteAllBytes(payload, [1, 2, 3]);
        var env = new RawEnvelope
        {
            ReceiptId = receipt,
            ReceivedAt = _time.GetUtcNow().AddSeconds(secondsAfterStart),
            Signal = "traces",
            PayloadFile = payloadName,
            PayloadBytes = 3,
        };
        var envelope = Path.Combine(_dir, $"{receipt}.traces.json");
        File.WriteAllBytes(envelope, JsonSerializer.SerializeToUtf8Bytes(env));
        // Written now by the test clock, so ages never depend on the machine's clock.
        File.SetLastWriteTimeUtc(payload, _time.GetUtcNow().UtcDateTime);
        File.SetLastWriteTimeUtc(envelope, _time.GetUtcNow().UtcDateTime);
        return (envelope, payload);
    }

    // A file last written <paramref name="age"/> before the test clock's now.
    private string Write(string name, TimeSpan age, string content = "x")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, (_time.GetUtcNow() - age).UtcDateTime);
        return path;
    }

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class ListLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
