using System.Globalization;

namespace Tamp.Observer.Domain;

/// <summary>
/// How far an event's own timestamp may sit from the time the collector received it before the agent's clock is
/// taken to be wrong (TOBS-156). Agent clocks are untrusted (ADR 0008).
/// <para>
/// Charts are drawn by <see cref="ChartTime(long, long)"/>: the event's own time when it lies within
/// [received - <see cref="Past"/>, received + <see cref="Future"/>], otherwise the received time. An honest clock
/// therefore charts every event exactly when it happened, however late it was delivered within the past bound (an
/// exporter retrying, a browser that was offline), while a clock a year slow or a day fast charts its events when they
/// arrived instead of in buckets that retention deletes at once or that never age out. The rollups are bucketed by
/// it on every tier, and the reads that scan raw events in their place key on the same expression. Reads that return
/// the events themselves (log search, traces, raw percentiles, metrics) stay on each event's own time, the time they
/// display, sort and page on (TOBS-159; see <c>TimeWindow</c> in the storage abstractions).
/// </para>
/// <para>
/// Because the chart time is never earlier than <c>received - Past</c>, a rollup row is kept for at least the rollup
/// retention after the events in it were received when the rollup prune and TTL allow <see cref="Past"/> on top of
/// the window, which they do: rollup retention is then measured in received time, as raw retention is (TOBS-137).
/// </para>
/// </summary>
public sealed record ClockSkewTolerance
{
    /// <summary>Default <see cref="Past"/>: a day, so an exporter that queued through an outage still charts when
    /// its events happened.</summary>
    public static readonly TimeSpan DefaultPast = TimeSpan.FromHours(24);

    /// <summary>Default <see cref="Future"/>: 15 minutes. Nothing honest arrives from the future, so this only has to
    /// absorb ordinary clock drift.</summary>
    public static readonly TimeSpan DefaultFuture = TimeSpan.FromMinutes(15);

    /// <summary>Largest accepted bound, so the arithmetic on Unix nanoseconds cannot overflow.</summary>
    public static readonly TimeSpan MaxBound = TimeSpan.FromDays(3650);

    /// <summary>Environment variable for <see cref="Past"/>, in minutes. Read by the evaluator (rollup buckets and
    /// rollup retention) and the API (reads that scan raw events in place of the rollup); both must agree.</summary>
    public const string PastEnvVar = "OBSERVER_CLOCK_SKEW_PAST_MINUTES";

    /// <summary>Environment variable for <see cref="Future"/>, in minutes. Read by the evaluator and the API.</summary>
    public const string FutureEnvVar = "OBSERVER_CLOCK_SKEW_FUTURE_MINUTES";

    /// <summary>The defaults: <see cref="DefaultPast"/> and <see cref="DefaultFuture"/>.</summary>
    public static ClockSkewTolerance Default { get; } = new(DefaultPast, DefaultFuture);

    public ClockSkewTolerance(TimeSpan past, TimeSpan future)
    {
        if (past < TimeSpan.Zero || past > MaxBound)
            throw new ArgumentOutOfRangeException(nameof(past), past, $"must be between 0 and {MaxBound.TotalDays} days");
        if (future < TimeSpan.Zero || future > MaxBound)
            throw new ArgumentOutOfRangeException(nameof(future), future, $"must be between 0 and {MaxBound.TotalDays} days");
        Past = past;
        Future = future;
    }

    /// <summary>How far before its received time an event may say it happened and still chart at its own time.</summary>
    public TimeSpan Past { get; }

    /// <summary>How far after its received time an event may say it happened and still chart at its own time.</summary>
    public TimeSpan Future { get; }

    /// <summary><see cref="Past"/> in nanoseconds.</summary>
    public long PastNano => Past.Ticks * 100;

    /// <summary><see cref="Future"/> in nanoseconds.</summary>
    public long FutureNano => Future.Ticks * 100;

    /// <summary>The time an event is charted at. <paramref name="receivedNano"/> is the collector's receive time in
    /// Unix nanoseconds at millisecond precision (<see cref="ReceivedNano"/>); a non-positive value means it is
    /// unknown, and the event's own time is used.</summary>
    public long ChartTime(long eventNano, long receivedNano)
    {
        if (receivedNano <= 0)
            return eventNano;
        return eventNano < receivedNano - PastNano || eventNano > receivedNano + FutureNano ? receivedNano : eventNano;
    }

    /// <summary>The time an event is charted at, from its stored receive time.</summary>
    public long ChartTime(long eventNano, DateTimeOffset receivedAt) => ChartTime(eventNano, ReceivedNano(receivedAt));

    /// <summary>A receive time as Unix nanoseconds at millisecond precision (truncated), the precision every tier
    /// can reproduce from what it stores. Zero for a time before the Unix epoch (an unset value).</summary>
    public static long ReceivedNano(DateTimeOffset receivedAt) =>
        receivedAt.UtcTicks < DateTimeOffset.UnixEpoch.UtcTicks ? 0 : receivedAt.ToUnixTimeMilliseconds() * 1_000_000L;

    /// <summary>Read the bounds from the environment (<see cref="PastEnvVar"/>, <see cref="FutureEnvVar"/>, whole
    /// minutes, zero allowed). A missing value takes its default; an unreadable or out-of-range one throws, so a
    /// typo cannot silently chart differently from what was configured.</summary>
    public static ClockSkewTolerance FromEnvironment(Func<string, string?> get)
    {
        ArgumentNullException.ThrowIfNull(get);
        return new ClockSkewTolerance(Minutes(get, PastEnvVar, DefaultPast), Minutes(get, FutureEnvVar, DefaultFuture));
    }

    private static TimeSpan Minutes(Func<string, string?> get, string name, TimeSpan fallback)
    {
        var raw = get(name);
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;
        if (!int.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            || TimeSpan.FromMinutes(minutes) > MaxBound)
            throw new InvalidOperationException(
                $"{name} must be a whole number of minutes between 0 and {(int)MaxBound.TotalMinutes}, not '{raw}'.");
        return TimeSpan.FromMinutes(minutes);
    }
}
