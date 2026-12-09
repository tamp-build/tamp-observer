using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.RawBucket.FileSpool;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-116: a consumed spool event whose files cannot be deleted is held as consumed, never handed out again, logged
/// once and retried for delete. The delete is simulated through the reader's delete seam, so the failure is the same
/// on Windows and Linux (a read-only attribute or an unwritable directory behave differently on each).
/// </summary>
public sealed class FileSpoolRawBucketReaderTests : IDisposable
{
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tobs-spool-unit-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
    private readonly ListLogger _log = new();
    private readonly HashSet<string> _denied = new(StringComparer.Ordinal);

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

    // One drain pass as the evaluator runs it: read the ready events, then acknowledge each.
    private static async Task<List<string>> DrainPassAsync(IRawBucketReader reader)
    {
        var items = await reader.ReadReadyAsync(500);
        foreach (var item in items)
            await reader.AcknowledgeAsync(item);
        return items.Select(i => i.Envelope.ReceiptId).ToList();
    }

    private FileSpoolRawBucketReader Reader(int maxHeld = FileSpoolRawBucketReader.DefaultMaxHeldItems) =>
        new(_dir, _log, _time, path =>
        {
            if (_denied.Contains(path))
                throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
            File.Delete(path);
        })
        {
            MaxHeldItems = maxHeld,
            RetryInterval = Retry,
            ErrorLogInterval = TimeSpan.FromMinutes(1),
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
        return (envelope, payload);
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
