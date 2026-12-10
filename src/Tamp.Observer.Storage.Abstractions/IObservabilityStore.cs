using System.Text.Json.Serialization;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Abstractions;

/// <summary>
/// A half-open time window in Unix nanoseconds: [StartUnixNano, EndUnixNano). An event belongs to it when its time
/// (a span's start, a log's or a metric point's time) is at or after the start and strictly before the end, on every
/// tier.
/// <para>Reads served from the rollup (the span, operation and issue series and the top operations) can only see whole
/// rollup buckets, so for them an event belongs to the window when its <see cref="RollupGrid">rollup bucket</see>
/// start does (TOBS-143). Every tier answers those reads that way, the ones that scan raw events included, so they agree
/// on any window; on a window whose ends lie on the rollup grid the two rules are the same. The time those reads bucket
/// is the event's chart time (TOBS-156, <see cref="ClockSkewTolerance.ChartTime(long, long)"/>): its own time, or its
/// receipt when its agent's clock is off by more than the tolerance.</para>
/// <para>Every other read (log search and the live tail's window, trace views, raw percentiles and the Overview latency
/// tile they feed, operation issues, environment counts, occurrence anchors, metrics) windows on the event's own time, on
/// every tier, deliberately (TOBS-159). Those reads hand back the events themselves: they display, sort and page on the
/// time each event states ((time, id) log cursors, TOBS-150), and a window on another time would return rows that sort
/// outside it and break the cursor's boundary. Their range predicates are also what each tier's time index serves (the
/// ClickHouse sort key, the Postgres time indexes), where a chart-time predicate would read every row whose receipt
/// could put it in the window. The cost is that an agent whose clock is off by more than the tolerance has its events
/// charted at receipt in the series but found by a log search or a percentile only at the time the agent stated; the
/// chart's count for such a window can therefore exceed what a raw read over the same window returns. The Overview's
/// requests and error-rate tiles total the span series for that reason (TOBS-166), so they equal the charts beside
/// them; only a scoped Overview, which the rollup cannot serve, counts them from the raw read.</para>
/// </summary>
public readonly record struct TimeWindow(long StartUnixNano, long EndUnixNano);

/// <summary>
/// Scope for an analytical span query: a Project, a window, and optional Service, Environment and Version filters
/// (TOBS-141). Every span read honours all three: the reads that scan the stored spans (latency percentiles, the top
/// issue per operation) by the spans' own ids, and the reads served from the materialized rollup (span series, top
/// operations, operation series) by the Environment and Version the rollup is keyed by (TOBS-161,
/// <see cref="RollupDimensions"/>). Rollup rows written before the rollup carried them match no Environment or Version,
/// so a scoped rollup read covers only what was admitted since (docs/deployment.md).
/// </summary>
public sealed record SpanQuery(
    Guid ProjectId, TimeWindow Window, Guid? ServiceId = null, Guid? EnvironmentId = null, Guid? VersionId = null)
{
    /// <summary>True when an Environment or Version narrows the query.</summary>
    public bool IsScoped => EnvironmentId is not null || VersionId is not null;
}

/// <summary>The error occurrences (spans and logs carrying an Issue fingerprint) in a set of Environments, counted per
/// fingerprint (TOBS-141, TOBS-161), in ordinal fingerprint order. The keys are the Issues with an occurrence there;
/// the counts are their events there, which the issue list shows in place of an Issue's all-environment total.</summary>
public sealed class EnvironmentFingerprintCounts() : SortedDictionary<string, long>(StringComparer.Ordinal)
{
    /// <summary>Add <paramref name="count"/> occurrences of <paramref name="fingerprint"/>.</summary>
    public void Tally(string fingerprint, long count) => this[fingerprint] = this.GetValueOrDefault(fingerprint) + count;
}

/// <summary>Latency percentiles over a set of spans (nanoseconds), with the span count and, from the same read, how
/// many of those spans failed (OTLP status code 2). A scoped Overview's requests and error-rate tiles both read Count
/// and ErrorCount, so the two can never disagree about the traffic they describe (TOBS-140); unscoped, both total the
/// span series instead (TOBS-166). The percentiles are nearest-rank (<see cref="NearestRank"/>) on every tier
/// (TOBS-143), and stay the Overview latency tile's: the rollup holds no p50 or p99, and only an estimated p95.</summary>
public sealed record LatencyPercentiles(long Count, double P50, double P95, double P99, long ErrorCount = 0);

/// <summary>
/// The one percentile definition every tier uses for a percentile over raw spans (TOBS-143): nearest-rank. The p-th
/// percentile of n values sorted ascending is the value at 1-based rank <c>ceil(p * n / 100)</c>, clamped to
/// <c>[1, n]</c>, so it is always a duration that was actually observed.
/// <para>Chosen over interpolating definitions (Postgres <c>percentile_cont</c>, DuckDB <c>quantile_cont</c>) and
/// over engine-specific exact ones (ClickHouse <c>quantileExact</c>, which differs for even counts) because it is
/// the only one every engine can compute identically: the rank is integer arithmetic,
/// <c>(p * n + 99) / 100</c> with integer division, which each dialect writes the same way, and the answer is an
/// element lookup in the sorted values, with no floating-point step that could round differently per engine. The
/// tiers then agree to the nanosecond on the same data, which is what lets a parity test compare them exactly.</para>
/// <para>Series p95 values (span and operation series, and an operation's overall p95) are a different, approximate
/// statistic, the same on every tier: the estimate <see cref="LatencyHistogram.Percentile(IReadOnlyList{long}, double, long)"/>
/// reads from the summed per-minute latency histograms and their maximum. The Postgres and ClickHouse tiers read those
/// from the rollup, and so does DuckDB for the operation series (the Postgres rollup over its attach, TOBS-172); DuckDB
/// builds the span series' from the raw spans on the same minute grid (TOBS-159). A series p95 therefore agrees to the
/// nanosecond across tiers, while it can differ from this nearest-rank value over the same spans.</para>
/// </summary>
public static class NearestRank
{
    /// <summary>The 1-based rank of the <paramref name="percent"/>-th percentile among <paramref name="count"/>
    /// values: <c>ceil(percent * count / 100)</c> clamped to <c>[1, count]</c>, in exact integer arithmetic. Zero
    /// when there are no values.</summary>
    public static long Rank(long count, int percent) =>
        count <= 0 ? 0 : Math.Clamp((percent * count + 99) / 100, 1, count);

    /// <summary>The nearest-rank <paramref name="percent"/>-th percentile of values already sorted ascending, or 0 for
    /// none.</summary>
    public static long Of(IReadOnlyList<long> sortedAscending, int percent) =>
        sortedAscending.Count == 0 ? 0 : sortedAscending[(int)Rank(sortedAscending.Count, percent) - 1];
}

/// <summary>Per-operation frequency and error count.</summary>
public sealed record OperationStat(string Operation, long Count, long ErrorCount)
{
    /// <summary>The number of operations a top-operations read returns when it is not given a positive limit.</summary>
    public const int DefaultLimit = 10;

    /// <summary>The most operations a top-operations read returns, whatever limit it is given.</summary>
    public const int MaxLimit = 10_000;

    /// <summary>The limit every tier applies to the top operations and the operation series (TOBS-172): a non-positive
    /// limit is the default, and any limit is capped at <see cref="MaxLimit"/>.</summary>
    public static int Limit(int limit) => limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);

    /// <summary>The order every tier ranks operations in (TOBS-172): most calls first, a tie broken on the name compared
    /// ordinally, never in a database's collation. Shared by the top operations and the operation series, so the two
    /// reads the Overview joins pick the same operations at the limit's edge.</summary>
    public static IOrderedEnumerable<T> Rank<T>(IEnumerable<T> items, Func<T, string> operation, Func<T, long> count) =>
        items.OrderByDescending(count).ThenBy(operation, StringComparer.Ordinal);

    /// <summary>Sum (operation, calls, errors) rows per operation and keep the top <paramref name="limit"/> in
    /// <see cref="Rank{T}">rank</see> order (TOBS-172). Every tier reads these rows from its operation rollup and
    /// its backfill twin, so they may name an operation more than once.</summary>
    public static IReadOnlyList<OperationStat> Top(IEnumerable<(string Operation, long Count, long ErrorCount)> rows, int limit)
    {
        var totals = new Dictionary<string, (long Count, long Errors)>(StringComparer.Ordinal);
        foreach (var (op, count, errors) in rows)
        {
            var t = totals.GetValueOrDefault(op);
            totals[op] = (t.Count + count, t.Errors + errors);
        }
        return Rank(totals, kv => kv.Key, kv => kv.Value.Count)
            .Take(Limit(limit))
            .Select(kv => new OperationStat(kv.Key, kv.Value.Count, kv.Value.Errors))
            .ToList();
    }
}

/// <summary>One bucket of a time series: the bucket's start (Unix nanos), the volume + errors in it, and (when
/// served from the rollup, TOBS-25) the p95 latency in nanos and the bytes ingested in the bucket. P95Nano/Bytes
/// default to 0 for providers/signals that do not carry them.</summary>
public sealed record SeriesBucket(long StartUnixNano, long Count, long ErrorCount, long P95Nano = 0, long Bytes = 0);

/// <summary>An Issue's occurrence series over a window: dense per-bucket counts and distinct session count (TOBS-25).</summary>
public sealed record IssueSeries(string Fingerprint, IReadOnlyList<long> Buckets, int Sessions);

/// <summary>A top operation with its calls/errors, p95 latency (nanos), and a dense call-volume series over the
/// window (TOBS-25). Drives the Overview operations table's per-op p95 and calls sparkline.</summary>
public sealed record OperationSeries(string Operation, long Count, long ErrorCount, long P95Nano, IReadOnlyList<SeriesBucket> Buckets);

/// <summary>The issue hit most often on an operation over the window (TOBS-32): the fingerprint stamped on the
/// operation's error spans with the highest occurrence count, and that count. Drives the Overview operations
/// table's top-issue column.</summary>
public sealed record OperationIssue(string Operation, string Fingerprint, long Count)
{
    /// <summary>Fold (operation, fingerprint, count) rows into the single most frequent fingerprint per operation;
    /// ties break on the fingerprint so the answer is stable. Shared by the providers that group in memory.</summary>
    public static IReadOnlyList<OperationIssue> TopPerOperation(IEnumerable<(string Operation, string Fingerprint, long Count)> rows)
    {
        var totals = new Dictionary<(string Operation, string Fingerprint), long>();
        foreach (var (op, fp, n) in rows)
            totals[(op, fp)] = totals.GetValueOrDefault((op, fp)) + n;
        return totals
            .GroupBy(kv => kv.Key.Operation, StringComparer.Ordinal)
            .Select(g => g
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key.Fingerprint, StringComparer.Ordinal)
                .Select(kv => new OperationIssue(g.Key, kv.Key.Fingerprint, kv.Value))
                .First())
            .OrderBy(o => o.Operation, StringComparer.Ordinal)
            .ToList();
    }
}

/// <summary>
/// The latest reading of a gauge/sum metric for a (name, service) over the window (TOBS-43). Drives the current gauge
/// value and per-service up/down tiles. It is taken at the newest timestamp the service reported the metric at in the
/// window (<paramref name="TimeUnixNano"/>), and combines the latest point of every series of it live then (each
/// instance and attribute set that reported within <see cref="MetricReadings.Staleness"/> of it) by
/// <see cref="MetricReadings"/> (TOBS-155, TOBS-158): a sum adds them, a gauge averages them. <paramref name="Kind"/>
/// says which rule applied (<c>"sum"</c> or <c>"gauge"</c>) and <paramref name="Points"/> how many series it
/// combined, so the panel can say "sum of 3" rather than present one attribute set's value as the metric's.
/// <paramref name="Value"/> can be NaN or +/-Infinity (TOBS-149) when every one of those points was non-finite: on
/// the wire those are the JSON strings <c>"NaN"</c>, <c>"Infinity"</c> and <c>"-Infinity"</c>, the same
/// representation the stored point uses, and a finite value stays a JSON number.
/// </summary>
public sealed record MetricLatest(
    string Name,
    Guid ServiceId,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals)]
    double Value,
    long TimeUnixNano,
    string Kind,
    int Points);

/// <summary>
/// One bucket of a metric series: the bucket start (Unix nanos) and the metric's reading at the newest instant in the
/// bucket (TOBS-43), combining the latest point of every series live at that instant, across services when the read
/// names none, exactly as <see cref="MetricLatest"/> is (TOBS-155, TOBS-158). Non-finite points (NaN, +/-Infinity) are skipped rather than allowed to become the bucket's value
/// (TOBS-149), so a value is always finite. <paramref name="Value"/> is null when the bucket holds no finite point
/// (TOBS-155): no data is a gap, never a 0 that reads like a real one.
/// </summary>
public sealed record MetricBucket(long StartUnixNano, double? Value);

/// <summary>The exception detail of an Issue's latest occurrence: the OTLP exception.* attributes, when present
/// (TOBS-27). Stacktrace is the raw string; the API parses it into frames. ServiceId/VersionId identify the
/// release the occurrence came from, which picks the matching symbol artifacts (ADR 0017); null when the
/// provider does not report them, in which case the API falls back to the Issue's last-seen version.</summary>
/// <remarks>
/// <see cref="Type"/> is the display name, not the stored attribute (TOBS-120): the raw <c>exception.type</c> passed
/// in is reduced with <see cref="ExceptionTypeName.Canonical"/> against <see cref="Stacktrace"/>, the same spelling
/// the Issue was grouped by (TOBS-114). So a log from the OTel log exporter, which stores the short
/// <c>BoomException</c>, reads as <c>App.Errors.BoomException</c>, and a closed generic reads as its open form.
/// An anonymous or local Java class has no <c>exception.type</c> at all (TOBS-245), so when none was recorded and the
/// stack trace is a Java one, the type is the class its first line names, as written there: the binary name
/// <c>com.example.Outer$1</c>, which is what grouping read the Issue's type from (TOBS-246).
/// Applied here, at construction, so every storage tier returns the same name; stored data is unchanged.
/// A Go program's crash collected from its stderr is a log with no <c>exception.*</c> attribute at all, only the
/// runtime's dump as its body, which grouping reads for the Issue's type, message and stack (TOBS-247, TOBS-248); every
/// tier builds the detail with <see cref="Of"/>, which reads them from that body the same way (TOBS-248).
/// </remarks>
public sealed record ExceptionDetail(
    string? Type, string? Message, string? Stacktrace, Guid? ServiceId = null, Guid? VersionId = null)
{
    /// <summary>The exception's full type name as grouping spells it (<see cref="ExceptionTypeName.Canonical"/>), or
    /// the stored value unchanged when the stack trace does not name it. With no stored value, the class a Java stack
    /// trace's first line names, else null.</summary>
    public string? Type { get; init; } = ExceptionTypeName.Canonical(Type, Stacktrace) ?? JavaStackType(Stacktrace);

    /// <summary>
    /// The detail of an occurrence from its stored <c>exception.type</c>, <c>exception.message</c> and
    /// <c>exception.stacktrace</c> attributes and, for a log, its body (null for a span). When none of the three
    /// attributes was recorded and the body is a Go runtime crash dump (<see cref="GoCrash"/>), the type, message and
    /// stack are the dump's, as grouping read them: the stack is the crashing goroutine's block. Otherwise the
    /// attributes as stored.
    /// </summary>
    public static ExceptionDetail Of(
        string? type, string? message, string? stacktrace, string? logBody, Guid? serviceId = null, Guid? versionId = null) =>
        type is null && message is null && stacktrace is null && GoCrash.Parse(logBody) is { } crash
            ? new ExceptionDetail(crash.Type, crash.Message, crash.Stacktrace, serviceId, versionId)
            : new ExceptionDetail(type, message, stacktrace, serviceId, versionId);

    // Only a Java stack is read for a missing type: a typeless .NET, browser, Python, Node.js or Go exception has none.
    private static string? JavaStackType(string? stacktrace) =>
        !string.IsNullOrEmpty(stacktrace) && ExceptionStack.Parse(stacktrace).Format == StackFormat.Java
            ? ExceptionTypeName.FromJavaStackTrace(stacktrace)
            : null;
}

/// <summary>How many occurrences of an Issue landed in one Environment over a window (TOBS-26 environment breakdown).
/// EnvironmentId is null for occurrences that arrived with no <c>deployment.environment</c>.</summary>
public sealed record EnvironmentCount(Guid? EnvironmentId, long Count);

/// <summary>The spans and logs sharing a trace id (the correlation walk, ADR 0010).</summary>
public sealed record TraceView(IReadOnlyList<IngestedSpan> Spans, IReadOnlyList<IngestedLog> Logs);

/// <summary>
/// A log's place in the explorer's order (TOBS-150): its time, then its document id. Every tier sorts logs by time and
/// breaks a tie on the id compared as its lowercase text form (TOBS-143), so a page boundary that falls between two
/// rows of the same nanosecond is still a single point, and "load older" resumes exactly after the last row it served.
/// </summary>
public readonly record struct LogKey(long TimeUnixNano, Guid Id)
{
    /// <summary>The key of a log as served.</summary>
    public static LogKey Of(IngestedLog log) => new(log.TimeUnixNano, log.Id);
}

/// <summary>
/// A log's place in received order (TOBS-150), which live tail follows: the time the ingest front door accepted the
/// record, in whole Unix microseconds as the tier stores it, then the document id as its lowercase text form. Received
/// order rather than event time, so a row that arrives late, carrying an event time older than the rows already
/// tailed, still appears. The microseconds are the tier's own value (Postgres keeps received time to the microsecond),
/// so a key handed back by a tier always names exactly one point in that tier's order.
/// </summary>
public readonly record struct LogReceipt(long ReceivedUnixMicros, Guid Id) : IComparable<LogReceipt>
{
    /// <summary>Received order: the microseconds, then the id as lowercase text, as every tier sorts.</summary>
    public int CompareTo(LogReceipt other) =>
        ReceivedUnixMicros != other.ReceivedUnixMicros
            ? ReceivedUnixMicros.CompareTo(other.ReceivedUnixMicros)
            : string.CompareOrdinal(Id.ToString(), other.Id.ToString());

    /// <summary>The position a tail reads everything received from <paramref name="at"/> (to the microsecond) on
    /// after: the last place in the microsecond before it.</summary>
    public static LogReceipt StartingAt(DateTimeOffset at) =>
        new((at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10 - 1, MaxId);

    /// <summary>The received time as a <see cref="DateTimeOffset"/>.</summary>
    public DateTimeOffset ReceivedAt => DateTimeOffset.UnixEpoch.AddTicks(ReceivedUnixMicros * 10);

    // ffffffff-ffff-ffff-ffff-ffffffffffff: the last id in text order, so "after (t, MaxId)" is "received after t".
    private static readonly Guid MaxId = new(Enumerable.Repeat((byte)0xff, 16).ToArray());
}

/// <summary>
/// Scope for a log query (TOBS-38 logs explorer). A Project + window, plus optional narrowing filters:
/// Service / Environment / Version entity refs, minimum OTLP severity, exact logger Category
/// (<c>attributes["log.category"]</c>), case-insensitive free-text <see cref="Search"/> over the body, and the
/// correlation keys TraceId / SessionId. <see cref="Before"/> pages OLDER records (keyset pagination over
/// <see cref="LogKey"/>, TOBS-150: return rows strictly before that (time, id), newest first) so the explorer can "load
/// older" without OFFSET scans and without skipping or repeating rows that share the boundary's nanosecond.
/// All filters are optional; the baseline query (project + window, newest-first, bounded by Limit) is unchanged.
/// </summary>
public sealed record LogQuery(
    Guid ProjectId,
    TimeWindow Window,
    Guid? ServiceId = null,
    int? MinSeverityNumber = null,
    int Limit = 200,
    string? Category = null,
    string? Search = null,
    Guid? EnvironmentId = null,
    Guid? VersionId = null,
    string? TraceId = null,
    string? SessionId = null,
    LogKey? Before = null,
    bool Ascending = false);

/// <summary>
/// Scope for a live-tail poll (TOBS-150): the logs of a Project received strictly after <see cref="After"/>, oldest
/// received first, narrowed by the same filters the explorer offers a tail, the filter bar's Environment and Version
/// included (TOBS-141). There is no event-time window: a row is in the tail because it arrived, whatever time it
/// carries.
/// </summary>
public sealed record LogTailQuery(
    Guid ProjectId,
    LogReceipt After,
    Guid? ServiceId = null,
    int? MinSeverityNumber = null,
    int Limit = 200,
    string? Category = null,
    string? Search = null,
    Guid? EnvironmentId = null,
    Guid? VersionId = null)
{
    /// <summary>The narrowing filters as a <see cref="LogQuery"/> (window and cursor unset), so a tier applies them
    /// exactly as it does for the explorer, the Environment and Version included (TOBS-141).</summary>
    public LogQuery Filters => new(ProjectId, new TimeWindow(long.MinValue, long.MaxValue), ServiceId, MinSeverityNumber,
        Limit, Category, Search, EnvironmentId, VersionId);
}

/// <summary>A live-tail page: the logs in received order and the position of the last of them, as the tier holds it,
/// which is where the next poll resumes. <see cref="Last"/> is null when the page is empty.</summary>
public sealed record LogTailPage(IReadOnlyList<IngestedLog> Logs, LogReceipt? Last);

/// <summary>The latest occurrence of an Issue: the span or log that most recently matched it, with the
/// correlation keys needed for the walk (ADR 0014). Fingerprint links it back to its Issue (needed when the
/// walk is anchored on a trace or session rather than an issue). TraceId/SessionId are null when not captured.</summary>
public sealed record IssueOccurrence(
    string Source, long AtUnixNano, string? TraceId, string? SpanId, string? SessionId, Guid ServiceId, string? Fingerprint);

/// <summary>
/// The capability-based read interface over the tiered store (ADR 0006). Operations are expressed as
/// INTENT, not SQL: each provider (Postgres/Marten, DuckDB, ClickHouse) translates intent to its native
/// dialect. The baseline surface is sized to the weakest intended provider; providers may add
/// provider-specific extensions above it.
/// <para>No member has a default body (TOBS-135): a provider that lacked a read used to inherit an empty answer,
/// which the UI showed as "no data" rather than "unsupported". Every provider now answers every read, reading
/// from whichever tier actually holds the data, and one that forgets a member fails to compile. The nullable
/// results keep their meaning: null is "cannot be known yet", never a stand-in for a missing implementation.</para>
/// </summary>
public interface IObservabilityStore
{
    /// <summary>Latency percentiles (p50/p95/p99) of span duration over the query window, narrowed by the query's
    /// Service, Environment and Version.</summary>
    Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default);

    /// <summary>Top operations (span names) by frequency over the window, with their error counts. Served from the
    /// operation rollup on every tier (TOBS-172), the same source as <see cref="GetOperationSeriesAsync"/>, so it sees
    /// as far back as the rollup is kept rather than only as far as raw spans are, ranked by
    /// <see cref="OperationStat.Rank{T}"/> and limited by <see cref="OperationStat.Limit"/>. Narrowed by the query's
    /// Service, Environment and Version (TOBS-161).</summary>
    Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default);

    /// <summary>All spans and logs for a trace within a Project (the error-to-trace-to-log walk).</summary>
    Task<TraceView> GetTraceAsync(Guid projectId, string traceId, CancellationToken ct = default);

    /// <summary>Recent logs for a Project over the window, newest first (the log explorer, ADR 0006).</summary>
    Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default);

    /// <summary>The logs received after the query's position, oldest received first (live tail, TOBS-150), with the
    /// position of the last one served.</summary>
    Task<LogTailPage> TailLogsAsync(LogTailQuery query, CancellationToken ct = default);

    /// <summary>The latest error occurrence (span or log) stamped with the given Issue fingerprint, or null if
    /// none is stored. Drives the correlation walk: from an Issue to its most recent trace and session.</summary>
    Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default);

    /// <summary>A dense time series of span volume + error count over the window, split into <paramref name="buckets"/>
    /// equal buckets (TOBS-25). Drives the overview error-rate chart and request/error sparklines. Narrowed by the
    /// query's Service, Environment and Version (TOBS-161).</summary>
    Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default);

    /// <summary>Per-Issue occurrence series over the window: for each fingerprint, a dense bucket count plus the
    /// number of distinct sessions that hit it (TOBS-25). Drives the per-issue sparkline and session counts. Optionally
    /// only over the occurrences stamped with one Environment and/or Version (TOBS-161): the counts and the sessions
    /// are then those of the occurrences there.</summary>
    Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(
        Guid projectId, TimeWindow window, int buckets, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default);

    /// <summary>The number of distinct sessions that hit any Issue over the window (TOBS-140). The same membership as
    /// <see cref="IssueSeries.Sessions"/> (a session counts for an Issue when its latest hit of it, per service, falls
    /// in the window), but a session that hit several Issues counts once, so it is not the sum of the per-Issue
    /// counts. Drives the Overview's "sessions hit an error". Null when the provider cannot answer. Optionally only over
    /// the occurrences stamped with one Environment and/or Version (TOBS-161).</summary>
    Task<long?> GetIssueSessionCountAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default);

    /// <summary>Top operations over the window with calls/errors, p95 latency, and a dense call-volume series each
    /// (TOBS-25). Every tier backs this from its operation rollup (TOBS-172), ranked, limited and narrowed as
    /// <see cref="GetTopOperationsAsync"/> is.</summary>
    Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default);

    /// <summary>For each operation (span name) with error occurrences in the window, the Issue fingerprint it hit
    /// most often (TOBS-32). Narrowed by the query's Environment and Version (TOBS-141).</summary>
    Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default);

    /// <summary>The Issue fingerprints with at least one error occurrence (span or log) in any of the given
    /// Environments, over everything stored, each with how many occurrences it has there (TOBS-141, TOBS-161). Scopes
    /// the issue list and its counts to an Environment: an Issue has no environment of its own, its occurrences do. A
    /// fingerprint is unique within the project (it hashes the Service in), so the keys identify Issues, and the counts
    /// are the Events the scoped list shows. Empty when <paramref name="environmentIds"/> is empty.</summary>
    Task<IReadOnlyDictionary<string, long>> GetEnvironmentFingerprintCountsAsync(
        Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default);

    /// <summary>Latest reading per (metric name, service) over the window (TOBS-43), combined as
    /// <see cref="MetricReadings.Latest"/> combines it (TOBS-155), optionally only over the points stamped with one
    /// Environment and/or Version (TOBS-141).</summary>
    Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default);

    /// <summary>Dense per-bucket reading of a named metric over the window (TOBS-43), optionally for one service, combined
    /// as <see cref="MetricReadings.Series"/> combines it (TOBS-155); a bucket with no finite point is null. Providers
    /// pass the reducer the <see cref="MetricReadings.Staleness"/> before the window too, so the first buckets count
    /// every instance still live there (TOBS-158). Both metric reads select only each series' newest points in the
    /// database (per bucket here), so they cost series times buckets, not points (TOBS-163). Optionally only over the
    /// points stamped with one Environment and/or Version (TOBS-141).</summary>
    Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default);

    /// <summary>Instance-wide ingest-health history over the window (TOBS-33): per-signal event counts, errors,
    /// bytes and the raw-bucket wait (received to admitted), folded into <paramref name="buckets"/> dense buckets
    /// with <see cref="IngestHealthFolder"/>. Drives the Storage and health throughput, freshness and lag charts.
    /// Null means there is no rollup to serve it from yet (a fresh install before the evaluator's schema ensure, or a
    /// rollup older than the raw-bucket wait columns), which callers must tolerate: it is "not collected", not "no
    /// traffic".</summary>
    Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default);

    /// <summary>The exception detail (type/message/stacktrace attributes) of the most recent occurrence carrying
    /// one for the fingerprint, or null (TOBS-27). Drives the stack-trace panel.</summary>
    Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default);

    /// <summary>Occurrences (error spans + error logs) stamped with the Issue fingerprint over the window, counted per
    /// Environment, largest first, unattributed last on a tie (TOBS-26). Drives the issue detail's environment
    /// breakdown.</summary>
    Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(
        Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default);

    /// <summary>
    /// The distinct exception stack traces captured on error occurrences (spans and logs) of one release, most
    /// recently seen first, at most <paramref name="limit"/> (TOBS-70). The Symbols settings page derives the
    /// scripts that have no source map from these. Null when the provider cannot answer (its tier does not keep
    /// the exception attributes), which the page reports as such rather than as "nothing missing".
    /// </summary>
    Task<IReadOnlyList<string>?> GetExceptionStacktracesAsync(Guid projectId, Guid versionId, int limit = 200, CancellationToken ct = default);

    /// <summary>The latest error occurrence tied to a session id, or null. Anchors the correlation walk on a
    /// session (the replay page) and resolves back to its Issue via the occurrence fingerprint.</summary>
    Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default);

    /// <summary>Every error occurrence (span or log carrying an Issue fingerprint) tied to a session id, oldest
    /// first, bounded by <paramref name="limit"/> (TOBS-30). Drives the replay timeline's correlated server-error
    /// marks and the "server error in N s" overlay.</summary>
    Task<IReadOnlyList<IssueOccurrence>> GetOccurrencesBySessionAsync(Guid projectId, string sessionId, int limit = 100, CancellationToken ct = default);

    /// <summary>For each of the given sessions, the number of distinct Issues it hit (TOBS-30). Drives the error
    /// column of the session list ("which session is worth replaying?"). Sessions with no error are absent from
    /// the map. Returns null when the provider cannot answer, so the UI can say "unknown" rather than "0".</summary>
    Task<IReadOnlyDictionary<string, int>?> GetSessionIssueCountsAsync(Guid projectId, IReadOnlyCollection<string> sessionIds, CancellationToken ct = default);

    /// <summary>The latest error occurrence within a trace, or null. Anchors the correlation walk on a trace
    /// (the trace page) and resolves back to its Issue via the occurrence fingerprint.</summary>
    Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default);
}
