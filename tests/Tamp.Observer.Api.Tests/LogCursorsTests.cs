using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-150: the logs explorer's opaque cursors round-trip exactly, an old time-only page cursor still reads, anything
/// else is refused, and live tail's resume rule holds the cursor behind the settle horizon without ever moving it back.
/// </summary>
public sealed class LogCursorsTests
{
    // Above 2^53, where a JSON number would lose the low bits.
    private const long Nanos = 1796822528155327100;

    [Fact]
    public void A_page_cursor_round_trips_time_and_id_exactly()
    {
        var key = new LogKey(Nanos, Guid.NewGuid());
        Assert.True(LogCursors.TryParsePage(LogCursors.Page(key), out var parsed));
        Assert.Equal(key, parsed);

        var negative = new LogKey(-5, Guid.Empty);
        Assert.True(LogCursors.TryParsePage(LogCursors.Page(negative), out parsed));
        Assert.Equal(negative, parsed);
    }

    [Fact]
    public void A_tail_cursor_round_trips_exactly()
    {
        var at = new LogReceipt(1_796_822_528_155_327, Guid.NewGuid());
        Assert.True(LogCursors.TryParseTail(LogCursors.Tail(at), out var parsed));
        Assert.Equal(at, parsed);
    }

    [Fact]
    public void An_old_time_only_page_cursor_reads_as_strictly_before_that_nanosecond()
    {
        Assert.True(LogCursors.TryParsePage(Nanos.ToString(System.Globalization.CultureInfo.InvariantCulture), out var key));
        Assert.Equal(new LogKey(Nanos, Guid.Empty), key);
    }

    [Theory]
    [InlineData("not-a-cursor")]
    [InlineData("1-2")]
    [InlineData("99999999999999999999999")]
    [InlineData("cDE6MTox")] // "p1:1:1": not an id
    [InlineData("eDE6MTowMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMA")] // "x1:1:<id>": unknown version
    public void A_page_cursor_the_api_did_not_hand_out_is_refused(string raw) =>
        Assert.False(LogCursors.TryParsePage(raw, out _));

    [Fact]
    public void Cursors_of_one_kind_are_refused_as_the_other()
    {
        Assert.False(LogCursors.TryParsePage(LogCursors.Tail(new LogReceipt(1, Guid.NewGuid())), out _));
        Assert.False(LogCursors.TryParseTail(LogCursors.Page(new LogKey(1, Guid.NewGuid())), out _));
        // The old tail cursor was an event time: received order cannot honour it.
        Assert.False(LogCursors.TryParseTail("1796822528155327100", out _));
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static IngestedLog Row() => new() { Id = Guid.NewGuid(), ReceiptId = "r" };

    private static LogReceipt At(DateTimeOffset when, Guid id) =>
        new((when.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10, id);

    [Fact]
    public void A_tail_starts_at_the_settle_horizon()
    {
        var start = LogTail.Start(Now);
        // Everything received from (now - settle) on is after it; nothing received a microsecond earlier is.
        Assert.True(At(Now - LogTail.Settle, Guid.Empty).CompareTo(start) > 0);
        Assert.True(At(Now - LogTail.Settle - TimeSpan.FromTicks(10), new Guid(Enumerable.Repeat((byte)0xfe, 16).ToArray())).CompareTo(start) < 0);
    }

    [Fact]
    public void A_full_page_resumes_after_its_last_row_when_that_is_settled()
    {
        var after = At(Now.AddMinutes(-5), Guid.Empty);
        var last = At(Now.AddMinutes(-1), Guid.NewGuid());
        var page = new LogTailPage([Row(), Row()], last);

        Assert.Equal(last, LogTail.Next(after, page, limit: 2, Now));
    }

    [Fact]
    public void A_full_page_past_the_horizon_resumes_at_the_horizon_so_late_readable_rows_are_still_served()
    {
        var after = At(Now.AddMinutes(-5), Guid.Empty);
        var page = new LogTailPage([Row(), Row()], At(Now.AddSeconds(-1), Guid.NewGuid()));

        Assert.Equal(LogTail.Start(Now), LogTail.Next(after, page, limit: 2, Now));
    }

    [Fact]
    public void A_short_or_empty_page_resumes_at_the_horizon()
    {
        var after = At(Now.AddMinutes(-5), Guid.Empty);
        Assert.Equal(LogTail.Start(Now), LogTail.Next(after, new LogTailPage([Row()], At(Now.AddMinutes(-4), Guid.NewGuid())), 2, Now));
        Assert.Equal(LogTail.Start(Now), LogTail.Next(after, new LogTailPage([], null), 2, Now));
    }

    [Fact]
    public void A_poll_without_a_cursor_starts_at_the_settle_horizon()
    {
        Assert.Equal(LogTail.Start(Now), LogTail.Resume(null, Now));
    }

    [Fact]
    public void A_cursor_within_the_bound_resumes_where_it_is()
    {
        var recent = At(Now - LogTail.MaxBehind + TimeSpan.FromSeconds(1), Guid.NewGuid());
        Assert.Equal(recent, LogTail.Resume(recent, Now));
        // One ahead of now (a server whose clock ran ahead) is left alone too.
        var ahead = At(Now.AddMinutes(1), Guid.NewGuid());
        Assert.Equal(ahead, LogTail.Resume(ahead, Now));
    }

    [Fact]
    public void A_cursor_older_than_the_bound_resumes_at_the_bound()
    {
        // TOBS-174: a tab that slept for hours, or a cursor made by hand, reads from MaxBehind ago, not from the cursor.
        var bound = LogReceipt.StartingAt(Now - LogTail.MaxBehind);
        Assert.Equal(bound, LogTail.Resume(At(Now.AddHours(-8), Guid.NewGuid()), Now));
        Assert.Equal(bound, LogTail.Resume(new LogReceipt(0, Guid.Empty), Now));
        Assert.Equal(bound, LogTail.Resume(new LogReceipt(long.MinValue, Guid.Empty), Now));
        // Everything received from the bound on is still served; nothing received a microsecond before it is.
        Assert.True(At(Now - LogTail.MaxBehind, Guid.Empty).CompareTo(bound) > 0);
        Assert.True(At(Now - LogTail.MaxBehind - TimeSpan.FromTicks(10), Guid.NewGuid()).CompareTo(bound) < 0);
    }

    [Fact]
    public void The_cursor_never_moves_backwards()
    {
        // A cursor already past the horizon (handed out by a server whose clock ran ahead) stays where it is.
        var after = At(Now.AddMinutes(1), Guid.NewGuid());
        Assert.Equal(after, LogTail.Next(after, new LogTailPage([], null), 2, Now));
    }

    [Fact]
    public void Received_order_breaks_a_tie_on_the_id_as_lowercase_text()
    {
        var low = new LogReceipt(7, Guid.Parse("0fffffff-ffff-ffff-ffff-ffffffffffff"));
        var high = new LogReceipt(7, Guid.Parse("a0000000-0000-0000-0000-000000000000"));
        Assert.True(low.CompareTo(high) < 0);
        Assert.True(new LogReceipt(8, Guid.Empty).CompareTo(high) > 0);
    }
}
