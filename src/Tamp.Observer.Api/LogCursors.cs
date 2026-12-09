using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>
/// The logs explorer's cursors (TOBS-150). Both are opaque to the client: it sends back exactly what the API handed
/// out. A page cursor is the (time, id) of the last row served, so "load older" resumes strictly after it even when
/// rows share its nanosecond. A tail cursor is a position in received order (<see cref="LogReceipt"/>).
/// <para>Each is a versioned text form, base64url-encoded so the client has nothing to parse or reshape. A page
/// cursor may still arrive in the old time-only form (a bare decimal Unix-nanosecond time, the `before` value of
/// earlier clients): it reads as "strictly before that time", which is what it always meant. A tail cursor has no
/// old form the server can honour (the old one was an event time), so anything else is refused.</para>
/// </summary>
public static class LogCursors
{
    /// <summary>The most logs one page or poll serves; a larger limit is served at this.</summary>
    public const int MaxPage = 1000;

    private const string PagePrefix = "p1";
    private const string TailPrefix = "t1";

    public static string Page(LogKey key) => Encode(PagePrefix, key.TimeUnixNano, key.Id);

    public static string Tail(LogReceipt at) => Encode(TailPrefix, at.ReceivedUnixMicros, at.Id);

    /// <summary>A page cursor this API handed out, or an old time-only one.</summary>
    public static bool TryParsePage(string raw, out LogKey key)
    {
        key = default;
        if (raw.Length > 0 && raw.All(c => char.IsAsciiDigit(c) || c == '-')
            && long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var time))
        {
            // Old time-only cursor: nothing sorts before the empty id, so (time, empty) excludes the whole nanosecond.
            key = new LogKey(time, Guid.Empty);
            return true;
        }
        if (!TryDecode(raw, PagePrefix, out var t, out var id))
            return false;
        key = new LogKey(t, id);
        return true;
    }

    public static bool TryParseTail(string raw, out LogReceipt at)
    {
        at = default;
        if (!TryDecode(raw, TailPrefix, out var micros, out var id))
            return false;
        at = new LogReceipt(micros, id);
        return true;
    }

    private static string Encode(string prefix, long value, Guid id) =>
        Base64Url.EncodeToString(Encoding.ASCII.GetBytes(
            $"{prefix}:{value.ToString(CultureInfo.InvariantCulture)}:{id:N}"));

    private static bool TryDecode(string raw, string prefix, out long value, out Guid id)
    {
        value = 0;
        id = Guid.Empty;
        if (raw.Length is 0 or > 128 || !Base64Url.IsValid(raw))
            return false;
        var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(raw)).Split(':');
        return parts.Length == 3 && parts[0] == prefix
            && long.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
            && Guid.TryParseExact(parts[2], "N", out id);
    }
}

/// <summary>
/// Live tail's resume rule (TOBS-150). A poll returns the logs received after its cursor, in received order, and the
/// cursor for the next poll.
/// <para>Rows become readable a moment after they are received: the evaluator promotes them from the raw bucket, and
/// two batches can land out of order. So the cursor never moves past <see cref="Settle"/> ago: rows received in that
/// last stretch are served again on the next poll, and the client drops the ones it holds by id. A row is missed only
/// if it became readable more than <see cref="Settle"/> after it was received and after a row received later than it
/// was already served.</para>
/// <para>A tail is live, so a poll never reaches further back than <see cref="MaxBehind"/> (TOBS-174). A cursor older
/// than that (a tab that slept for hours, or one made by hand) resumes at <see cref="MaxBehind"/> ago: the rows
/// received before then are skipped by the tail, and the explorer's window read is where they are found. Without the
/// bound, such a cursor had the store walk everything received since it on every poll, to serve one page.</para>
/// </summary>
public static class LogTail
{
    /// <summary>How far behind "now" the cursor is held, so a row that becomes readable late is still served.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(10);

    /// <summary>The furthest back a poll resumes (TOBS-174): an older cursor resumes here instead.</summary>
    public static readonly TimeSpan MaxBehind = TimeSpan.FromMinutes(15);

    /// <summary>Where a tail with no cursor starts: everything received in the settle window.</summary>
    public static LogReceipt Start(DateTimeOffset now) => LogReceipt.StartingAt(now - Settle);

    /// <summary>Where a poll reads from: the start of a new tail when there is no cursor, the cursor when it is within
    /// <see cref="MaxBehind"/> of now, and otherwise everything received from <see cref="MaxBehind"/> ago on.</summary>
    public static LogReceipt Resume(LogReceipt? after, DateTimeOffset now)
    {
        if (after is not { } cursor)
            return Start(now);
        var oldest = LogReceipt.StartingAt(now - MaxBehind);
        return cursor.CompareTo(oldest) < 0 ? oldest : cursor;
    }

    /// <summary>The cursor for the next poll. A full page resumes after its last row (or the settle horizon, if that is
    /// earlier); a short page has served everything readable, so it resumes at the horizon. Never moves backwards.</summary>
    public static LogReceipt Next(LogReceipt after, LogTailPage page, int limit, DateTimeOffset now)
    {
        var horizon = Start(now);
        var next = page.Last is { } last && page.Logs.Count >= limit ? Min(last, horizon) : horizon;
        return next.CompareTo(after) > 0 ? next : after;
    }

    private static LogReceipt Min(LogReceipt a, LogReceipt b) => a.CompareTo(b) <= 0 ? a : b;
}
