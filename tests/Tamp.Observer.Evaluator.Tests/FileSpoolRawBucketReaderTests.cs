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
/// files themselves, relative to the test clock. TOBS-123: malformed envelopes are reported and then removed as
/// orphans, a spool directory that cannot be listed is reported without failing the read, a full hold still runs
/// the pass, and a payload path outside the spool is never read or deleted. TOBS-168: a read opens only the payloads
/// it hands out, and each envelope once for the whole drain.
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
    private readonly List<string> _reads = [];
    private readonly List<string> _deletes = [];
    private Func<Exception>? _listFailure;

    // A directory beside the spool, for payload paths that point outside it.
    private readonly string _outside = Path.Combine(Path.GetTempPath(), "tobs-spool-outside-" + Guid.NewGuid().ToString("N"));

    public FileSpoolRawBucketReaderTests()
    {
        Directory.CreateDirectory(_dir);
        Directory.CreateDirectory(_outside);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        try { Directory.Delete(_outside, recursive: true); } catch { /* best effort */ }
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
        var other = Write("notes.txt", Grace * 2);
        _denied.Add(envelope); // keep r1 on disk after it is consumed
        _denied.Add(payload);
        var reader = Reader();

        Assert.Equal(["r1"], await DrainPassAsync(reader));
        _time.Advance(Grace * 3); // r1's files are now old, but held as consumed
        Assert.Empty(await DrainPassAsync(reader));

        Assert.True(File.Exists(envelope));
        Assert.True(File.Exists(payload));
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

    // ----- TOBS-123: malformed envelopes -----

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("[1, 2]")]
    [InlineData("{\"receipt_id\":\"m1\",\"signal\":\"traces\"}")] // names no payload
    [InlineData("{\"receipt_id\":\"m1\",\"payload_file\":\"\"}")]
    public async Task A_malformed_envelope_is_reported_until_past_the_grace_period_then_removed_with_its_payload(string content)
    {
        var malformed = Write("m1.traces.json", TimeSpan.Zero, content);
        var payload = Write("m1.traces.otlp", TimeSpan.Zero);
        Land("r1", 1);
        var reader = Reader();

        // Inside the grace period: skipped, reported, logged once, and the rest of the spool drains.
        Assert.Equal(["r1"], await DrainPassAsync(reader));
        for (var pass = 0; pass < 3; pass++)
        {
            _time.Advance(TimeSpan.FromSeconds(2));
            Assert.Empty(await DrainPassAsync(reader));
        }
        Assert.True(File.Exists(malformed));
        Assert.True(File.Exists(payload));
        var fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.True(fault.IsFaulted);
        Assert.Equal((1, 0, 0, 0L), (fault.MalformedItems, fault.UnreadableItems, fault.UndeletableOrphans, fault.OrphansRemoved));
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero), fault.Since);
        Assert.Contains("m1.traces.json", fault.LastError, StringComparison.Ordinal);
        var logged = Assert.Single(_log.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Contains("is malformed", logged.Message, StringComparison.Ordinal);

        // Past the grace period: an orphan, removed with the payload that shares its name, and the fault clears.
        _time.Advance(Grace);
        Assert.Empty(await DrainPassAsync(reader));
        Assert.Empty(Directory.GetFiles(_dir));
        var report = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.False(report.IsFaulted);
        Assert.Equal((0, 2L, ""), (report.MalformedItems, report.OrphansRemoved, report.LastError));
    }

    [Fact]
    public async Task A_malformed_envelope_that_names_its_payload_is_removed_with_that_payload()
    {
        // Valid JSON that is not a valid envelope (received_at is not a time), naming a payload by another name.
        var malformed = Write("m1.traces.json", Grace + TimeSpan.FromSeconds(1),
            """{"receipt_id":"m1","received_at":"not a time","signal":"traces","payload_file":"m1-body.traces.otlp"}""");
        var named = Write("m1-body.traces.otlp", TimeSpan.Zero); // young itself: it goes because its envelope does
        var reader = Reader();

        Assert.Empty(await DrainPassAsync(reader));
        Assert.False(File.Exists(malformed));
        Assert.False(File.Exists(named));
        Assert.Equal(2, reader.CurrentFault?.OrphansRemoved);
    }

    [Fact]
    public async Task A_malformed_envelope_never_takes_a_file_another_envelope_claims_or_one_outside_the_spool()
    {
        var (r1Envelope, r1Payload) = Land("r1", 1);
        var (r2Envelope, _) = Land("r2", 2);
        var outsideFile = Path.Combine(_outside, "kept.otlp");
        File.WriteAllBytes(outsideFile, [9]);
        var old = Grace + TimeSpan.FromSeconds(1);
        var claimsPayload = Write("m1.traces.json", old, Malformed(Path.GetFileName(r1Payload)));
        var claimsEnvelope = Write("m2.traces.json", old, Malformed(Path.GetFileName(r2Envelope)));
        var claimsOutside = Write("m3.traces.json", old, Malformed($"../{Path.GetFileName(_outside)}/kept.otlp"));
        var reader = Reader();

        Assert.Equal(["r1", "r2"], await DrainPassAsync(reader));
        Assert.False(File.Exists(claimsPayload));
        Assert.False(File.Exists(claimsEnvelope));
        Assert.False(File.Exists(claimsOutside));
        Assert.True(File.Exists(outsideFile));
        Assert.DoesNotContain(outsideFile, _deletes);
        Assert.Equal(3, reader.CurrentFault?.OrphansRemoved); // the three envelopes; r1 and r2 went by acknowledgement
        Assert.False(File.Exists(r1Envelope));
    }

    // ----- TOBS-123: a spool directory that cannot be listed -----

    [Theory]
    [InlineData("access")]
    [InlineData("io")]
    public async Task A_spool_directory_that_cannot_be_listed_is_reported_without_failing_and_clears_once_listed(string error)
    {
        Land("r1", 1);
        _listFailure = () => error == "access"
            ? new UnauthorizedAccessException($"Access to the path '{_dir}' is denied.")
            : new IOException("The network path was not found.");
        var reader = Reader();

        for (var pass = 0; pass < 3; pass++)
        {
            Assert.Empty(await DrainPassAsync(reader));
            _time.Advance(TimeSpan.FromSeconds(2));
        }
        var fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.True(fault.IsFaulted);
        Assert.True(fault.BucketUnreadable);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero), fault.Since);
        Assert.False(string.IsNullOrEmpty(fault.LastError));
        var logged = Assert.Single(_log.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("could not list the spool directory", logged.Message, StringComparison.Ordinal);

        _listFailure = null;
        Assert.Equal(["r1"], await DrainPassAsync(reader));
        Assert.Null(reader.CurrentFault);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("can be listed again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Held_deletes_are_retried_while_the_spool_directory_cannot_be_listed()
    {
        var (envelope, payload) = Land("r1", 1);
        Deny(envelope, payload);
        var reader = Reader();
        Assert.Equal(["r1"], await DrainPassAsync(reader));

        _listFailure = () => new UnauthorizedAccessException("denied");
        _denied.Clear();
        _time.Advance(Retry);
        Assert.Empty(await DrainPassAsync(reader));
        Assert.False(File.Exists(envelope));
        Assert.False(File.Exists(payload));
        var fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.Equal((0, true), (fault.HeldItems, fault.BucketUnreadable));
    }

    // ----- TOBS-123: a full hold still runs the pass -----

    [Fact]
    public async Task While_admission_is_paused_orphans_are_removed_and_read_errors_and_malformed_envelopes_tracked()
    {
        var (e1, p1) = Land("r1", 1);
        Deny(e1, p1);
        var reader = Reader(maxHeld: 1);
        Assert.Equal(["r1"], await DrainPassAsync(reader));
        Assert.True(reader.CurrentFault?.AdmissionPaused);

        var orphan = Write("o1.traces.otlp", Grace + TimeSpan.FromSeconds(1));
        _readFailures[Land("r2", 2).Envelope] = path => new IOException("locked");
        var malformed = Write("m1.traces.json", TimeSpan.Zero, "{ not json");
        var (e3, _) = Land("r3", 3);

        Assert.Empty(await DrainPassAsync(reader)); // nothing new is handed out
        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(malformed));
        Assert.True(File.Exists(e3));
        var fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.True(fault.AdmissionPaused);
        Assert.Equal((1, 1, 1, 1L), (fault.HeldItems, fault.UnreadableItems, fault.MalformedItems, fault.OrphansRemoved));
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("admission paused", StringComparison.Ordinal));

        // Once the hold drains, admission resumes, one event at a time as the hold has room for.
        _denied.Clear();
        _readFailures.Clear();
        _time.Advance(Retry);
        Assert.Equal(["r2"], await DrainPassAsync(reader));
        Assert.Equal(["r3"], await DrainPassAsync(reader));
    }

    // ----- TOBS-123: payload paths outside the spool -----

    [Theory]
    [InlineData("parent")]
    [InlineData("nested-parent")]
    [InlineData("absolute")]
    [InlineData("invalid")]
    public async Task A_payload_path_outside_the_spool_is_rejected_never_read_or_deleted_and_reported(string kind)
    {
        var outsideFile = Path.Combine(_outside, "secret.otlp");
        File.WriteAllBytes(outsideFile, [4, 2]);
        var outsideName = Path.GetFileName(_outside);
        var payloadFile = kind switch
        {
            "parent" => $"../{outsideName}/secret.otlp",
            "nested-parent" => $"sub/../../{outsideName}/secret.otlp",
            "absolute" => outsideFile,
            _ => "bad\0name.otlp",
        };
        var envelope = Write("u1.traces.json", Grace * 2, JsonSerializer.Serialize(new RawEnvelope
        {
            ReceiptId = "u1",
            ReceivedAt = _time.GetUtcNow(),
            Signal = "traces",
            PayloadFile = payloadFile,
        }));
        Land("r1", 1);
        var reader = Reader();

        Assert.Equal(["r1"], await DrainPassAsync(reader));
        for (var pass = 0; pass < 3; pass++)
        {
            _time.Advance(TimeSpan.FromSeconds(2));
            Assert.Empty(await DrainPassAsync(reader));
        }

        Assert.True(File.Exists(outsideFile));
        Assert.True(File.Exists(envelope)); // left for an operator, though far past the orphan grace period
        Assert.DoesNotContain(_reads, p => p.StartsWith(_outside, StringComparison.Ordinal) || p.Contains('\0'));
        Assert.DoesNotContain(_deletes, p => p == envelope || p.StartsWith(_outside, StringComparison.Ordinal));
        var fault = Assert.IsType<RawBucketFault>(reader.CurrentFault);
        Assert.True(fault.IsFaulted);
        Assert.Equal((1, 0, 0L), (fault.UnsafePayloadPaths, fault.MalformedItems, fault.OrphansRemoved));
        Assert.Contains("outside the spool directory", fault.LastError, StringComparison.Ordinal);
        var logged = Assert.Single(_log.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("outside the spool directory", logged.Message, StringComparison.Ordinal);

        // Removed by an operator: the fault clears.
        File.Delete(envelope);
        Assert.Empty(await DrainPassAsync(reader));
        Assert.Null(reader.CurrentFault);
    }

    // A malformed envelope (received_at is not a time) that still names a payload.
    private static string Malformed(string payloadFile) =>
        JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["receipt_id"] = "m",
            ["received_at"] = "not a time",
            ["signal"] = "traces",
            ["payload_file"] = payloadFile,
        });

    // One drain pass as the evaluator runs it: read the ready events, then acknowledge each.
    private static async Task<List<string>> DrainPassAsync(IRawBucketReader reader)
    {
        var items = await reader.ReadReadyAsync(500);
        foreach (var item in items)
            await reader.AcknowledgeAsync(item);
        return items.Select(i => i.Envelope.ReceiptId).ToList();
    }

    private FileSpoolRawBucketReader Reader(
        int maxHeld = FileSpoolRawBucketReader.DefaultMaxHeldItems, int maxAttempts = FileSpoolRawBucketReader.DefaultMaxAttempts) =>
        new(_dir, _log, _time,
            path =>
            {
                _deletes.Add(path);
                if (_denied.Contains(path))
                    throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
                File.Delete(path);
            },
            path =>
            {
                _reads.Add(path);
                return _readFailures.TryGetValue(path, out var fail) ? throw fail(path) : File.ReadAllBytes(path);
            },
            path => _listFailure is { } fail ? throw fail() : new DirectoryInfo(path).EnumerateFiles().ToList())
        {
            MaxHeldItems = maxHeld,
            RetryInterval = Retry,
            ErrorLogInterval = TimeSpan.FromMinutes(1),
            OrphanGrace = Grace,
            MaxAttempts = maxAttempts,
            RetryBackoff = TimeSpan.FromSeconds(1),
            MaxRetryBackoff = TimeSpan.FromSeconds(4),
        };

    /// <summary>TOBS-133: an event the evaluator keeps failing on waits out a doubling backoff, holding back the events
    /// behind it (arrival order), and once it has failed the limit it is handed out flagged for quarantine with its last
    /// error, the events behind it with it. Acknowledging it forgets it.</summary>
    [Fact]
    public async Task An_event_that_keeps_failing_is_handed_out_for_quarantine_after_the_attempt_limit()
    {
        Land("r1", 1);
        Land("r2", 2);
        var reader = Reader(maxAttempts: 3);

        var first = await reader.ReadReadyAsync(10);
        Assert.Equal(["r1", "r2"], first.Select(i => i.Envelope.ReceiptId));
        await reader.RecordFailureAsync(first[0], new InvalidOperationException("failure 1"), transient: false);

        // Backoff 1 s after the first counted failure: nothing is handed out, not even r2 behind it.
        Assert.Empty(await reader.ReadReadyAsync(10));
        _time.Advance(TimeSpan.FromSeconds(1));
        var second = await reader.ReadReadyAsync(10);
        Assert.Equal(["r1", "r2"], second.Select(i => i.Envelope.ReceiptId));
        Assert.All(second, i => Assert.Null(i.QuarantineReason));
        await reader.RecordFailureAsync(second[0], new InvalidOperationException("failure 2"), transient: false);

        // Then 2 s.
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(await reader.ReadReadyAsync(10));
        _time.Advance(TimeSpan.FromSeconds(1));
        var third = await reader.ReadReadyAsync(10);
        await reader.RecordFailureAsync(third[0], new InvalidOperationException("failure 3"), transient: false);

        // At the limit it goes out at once, flagged, with the one behind it unflagged.
        var last = await reader.ReadReadyAsync(10);
        Assert.Equal(["r1", "r2"], last.Select(i => i.Envelope.ReceiptId));
        Assert.Contains("failed 3 times without being consumed (limit 3)", last[0].QuarantineReason);
        Assert.Contains("InvalidOperationException: failure 3", last[0].QuarantineReason);
        Assert.Null(last[1].QuarantineReason);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("handing it out for quarantine", StringComparison.Ordinal));

        foreach (var item in last)
            await reader.AcknowledgeAsync(item);
        Assert.Empty(await reader.ReadReadyAsync(10));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    /// <summary>TOBS-133: a transient failure (the store unreachable) is never counted and adds no backoff, so an outage
    /// of any length quarantines nothing and the event goes through once the store is back.</summary>
    [Fact]
    public async Task Transient_failures_are_retried_on_every_read_and_never_counted()
    {
        Land("r1", 1);
        var reader = Reader(maxAttempts: 2);

        for (var attempt = 0; attempt < 25; attempt++)
        {
            var item = Assert.Single(await reader.ReadReadyAsync(10));
            Assert.Null(item.QuarantineReason);
            await reader.RecordFailureAsync(item, new TimeoutException("the store did not answer"), transient: true);
        }

        // One counted failure after all that is still one, not the limit.
        var again = Assert.Single(await reader.ReadReadyAsync(10));
        await reader.RecordFailureAsync(again, new InvalidOperationException("boom"), transient: false);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(Assert.Single(await reader.ReadReadyAsync(10)).QuarantineReason);
    }

    /// <summary>TOBS-133: a failing event an operator removed by hand is forgotten, so its counts do not linger.</summary>
    [Fact]
    public async Task A_failing_event_removed_from_the_spool_is_forgotten()
    {
        var (envelope, payload) = Land("r1", 1);
        var reader = Reader(maxAttempts: 1);
        var item = Assert.Single(await reader.ReadReadyAsync(10));
        await reader.RecordFailureAsync(item, new InvalidOperationException("boom"), transient: false);

        File.Delete(envelope);
        File.Delete(payload);
        Assert.Empty(await reader.ReadReadyAsync(10));

        // Landed again under the same name, it starts afresh.
        Land("r1", 1);
        Assert.Null(Assert.Single(await reader.ReadReadyAsync(10)).QuarantineReason);
    }

    // ----- TOBS-168: a backlog is never loaded whole -----

    /// <summary>TOBS-168: with far more events waiting than one read takes, a read opens only the payloads it hands out,
    /// each envelope is read once for the whole drain (not once per batch), and the events still come out in arrival
    /// order (received-at), which here is the reverse of their file names.</summary>
    [Fact]
    public async Task A_backlog_larger_than_the_batch_reads_only_the_batch_payloads_and_drains_in_arrival_order()
    {
        const int events = 60, batch = 7;
        var expected = new List<string>();
        for (var i = 0; i < events; i++)
        {
            var receipt = $"e{events - 1 - i:D2}"; // landed later sorts earlier by name
            Land(receipt, i);
            expected.Add(receipt);
        }
        var reader = Reader();

        var first = await reader.ReadReadyAsync(batch);
        Assert.Equal(expected.Take(batch), first.Select(i => i.Envelope.ReceiptId));
        Assert.Equal(first.Select(i => Path.Combine(_dir, $"{i.Envelope.ReceiptId}.traces.otlp")), PayloadReads());
        Assert.Equal(events, EnvelopeReads().Count);

        var drained = first.Select(i => i.Envelope.ReceiptId).ToList();
        foreach (var item in first)
            await reader.AcknowledgeAsync(item);
        while (await reader.ReadReadyAsync(batch) is { Count: > 0 } items)
        {
            Assert.True(items.Count <= batch);
            drained.AddRange(items.Select(i => i.Envelope.ReceiptId));
            foreach (var item in items)
                await reader.AcknowledgeAsync(item);
        }

        Assert.Equal(expected, drained);
        Assert.Equal(events, PayloadReads().Distinct().Count());
        Assert.Equal(events, PayloadReads().Count); // each payload once
        Assert.Equal(events, EnvelopeReads().Count); // each envelope once, across every batch
        Assert.Empty(Directory.GetFiles(_dir));
        Assert.Null(reader.CurrentFault);
    }

    /// <summary>TOBS-168: an envelope rewritten in place (a different length) is read again rather than trusted from
    /// memory.</summary>
    [Fact]
    public async Task An_envelope_rewritten_in_place_is_read_again()
    {
        var (envelope, _) = Land("r1", 5);
        Land("r2", 2);
        var reader = Reader();
        var first = await reader.ReadReadyAsync(10);
        Assert.Equal(["r2", "r1"], first.Select(i => i.Envelope.ReceiptId));

        // r1 now arrived first, by an envelope of another length.
        File.WriteAllBytes(envelope, JsonSerializer.SerializeToUtf8Bytes(new RawEnvelope
        {
            ReceiptId = "r1",
            ReceivedAt = _time.GetUtcNow(),
            Signal = "traces",
            Source = "rewritten",
            PayloadFile = "r1.traces.otlp",
            PayloadBytes = 3,
        }));
        File.SetLastWriteTimeUtc(envelope, _time.GetUtcNow().UtcDateTime);
        var second = await reader.ReadReadyAsync(10);
        Assert.Equal(["r1", "r2"], second.Select(i => i.Envelope.ReceiptId));
        Assert.Equal(3, EnvelopeReads().Count);
    }

    /// <summary>TOBS-168: a payload is only read when its event comes up, so one that failed stays reported as
    /// unreadable on a read that did not reach it (here, an earlier event is waiting out its backoff).</summary>
    [Fact]
    public async Task An_unreadable_payload_not_reached_by_a_read_stays_reported()
    {
        Land("r1", 1);
        var (_, p2) = Land("r2", 2);
        _readFailures[p2] = path => new IOException("locked");
        var reader = Reader();

        var first = Assert.Single(await reader.ReadReadyAsync(10));
        Assert.Equal("r1", first.Envelope.ReceiptId);
        Assert.Equal(1, reader.CurrentFault?.UnreadableItems);
        await reader.RecordFailureAsync(first, new InvalidOperationException("boom"), transient: false);

        var readsBefore = PayloadReads().Count;
        Assert.Empty(await reader.ReadReadyAsync(10)); // r1 waits out its backoff, and holds r2 back
        Assert.Equal(readsBefore + 1, PayloadReads().Count); // r1's payload only
        Assert.Equal(1, reader.CurrentFault?.UnreadableItems);

        _readFailures.Clear();
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["r1", "r2"], await DrainPassAsync(reader));
        Assert.Null(reader.CurrentFault);
    }

    private List<string> PayloadReads() => _reads.Where(p => p.EndsWith(".otlp", StringComparison.Ordinal)).ToList();

    private List<string> EnvelopeReads() => _reads.Where(p => p.EndsWith(".json", StringComparison.Ordinal)).ToList();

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
