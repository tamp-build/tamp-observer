using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// TOBS-205: a log table where one project holds a large share of the rows (2000 of 5000) and has stopped sending while
/// the others keep writing. Its rows lie behind every row received since, in the order of the ReceivedAt index every
/// project shares, which is also the order the rows sit on disk; so the planner scored that index cheap for the
/// project's poll, and the walk from its cursor passed every row received after the project's last before it knew the
/// page was short. Linked into both storage test projects, so the floor's tail and the DuckDB pushdown are held to the
/// same rows and the same plan bounds.
/// <para>The large project's rows land in bursts of four sharing one received instant, so a cursor can sit inside a
/// burst and the id breaks the tie across the page boundary.</para>
/// </summary>
public static class LogTailSkew
{
    public const int LargeRows = 2000;
    public const int OtherProjects = 30;

    /// <summary>The other projects' rows written while the large project was still sending, one after each burst.</summary>
    public const int InterleavedRows = LargeRows / 4;

    /// <summary>The other projects' rows written after the large project stopped.</summary>
    public const int LaterRows = 2500;

    /// <summary>When the first rows were received.</summary>
    public static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The generated rows, the large project, and its rows in received order (received, then id as text).</summary>
    public sealed record Dataset(Guid Large, List<IngestedLog> Rows, IReadOnlyList<IngestedLog> LargeInOrder)
    {
        /// <summary>The cursor at the large project's row <paramref name="i"/> in received order: a poll from it reads
        /// the rows after that one.</summary>
        public LogReceipt After(int i) => new(LogCursorCases.Micros(LargeInOrder[i].ReceivedAt), LargeInOrder[i].Id);

        /// <summary>The large project's rows a poll must serve: after the cursor, matching the search, in received order,
        /// at most a page.</summary>
        public IEnumerable<Guid> Expected(LogTailQuery q) =>
            LargeInOrder.Where(l => new LogReceipt(LogCursorCases.Micros(l.ReceivedAt), l.Id).CompareTo(q.After) > 0
                    && (q.Search is null || l.Body!.Contains(q.Search, StringComparison.OrdinalIgnoreCase)))
                .Take(q.Limit).Select(l => l.Id);

        /// <summary>Where the next poll resumes after the page <see cref="Expected"/> serves: its last row's received
        /// time and id, or null for an empty page.</summary>
        public LogReceipt? ExpectedLast(LogTailQuery q) =>
            Expected(q).Select(id => (Guid?)id).LastOrDefault() is Guid last
                ? After(LargeInOrder.ToList().FindIndex(l => l.Id == last))
                : null;
    }

    /// <summary>The large project's id, sorting before every other project's.</summary>
    public static readonly Guid Lowest = new("00000000-0000-0000-0000-000000000001");

    /// <summary>The large project's id, sorting after every other project's. A plan that estimated the poll by "a project
    /// greater than this one" (a row comparison led by the project) read the whole project for this one.</summary>
    public static readonly Guid Highest = new("ffffffff-ffff-ffff-ffff-fffffffffffe");

    /// <summary>
    /// <see cref="LargeRows"/> rows of the large project (<paramref name="large"/>) in bursts of four a millisecond apart,
    /// each burst followed half a millisecond later by one row of another project; then <see cref="LaterRows"/> rows of
    /// the other projects, a millisecond apart. Every received instant is a whole microsecond, so every tier holds it
    /// exactly.
    /// </summary>
    public static Dataset Generate(Guid large)
    {
        var others = Enumerable.Range(0, OtherProjects).Select(_ => Guid.NewGuid()).ToArray();
        var (service, version) = (Guid.NewGuid(), Guid.NewGuid());
        var rows = new List<IngestedLog>();
        var other = 0;
        IngestedLog Log(Guid project, DateTimeOffset received, string body) => new()
        {
            Id = Guid.NewGuid(), ProjectId = project, ServiceId = service, VersionId = version,
            TimeUnixNano = received.ToUnixTimeMilliseconds() * 1_000_000, SeverityNumber = 9, SeverityText = "INFO",
            Body = body, Attributes = [], InstanceId = "host-1", ReceiptId = "r-skew", ReceivedAt = received,
        };
        for (var b = 0; b < InterleavedRows; b++)
        {
            var at = Start.AddMilliseconds(b);
            for (var k = 0; k < 4; k++)
                rows.Add(Log(large, at, $"large {4 * b + k}"));
            rows.Add(Log(others[other++ % OtherProjects], at.AddTicks(5_000), "other"));
        }
        for (var j = 0; j < LaterRows; j++)
            rows.Add(Log(others[other++ % OtherProjects], Start.AddMilliseconds(InterleavedRows + j), "other"));
        var inOrder = rows.Where(l => l.ProjectId == large)
            .OrderBy(l => LogCursorCases.Micros(l.ReceivedAt)).ThenBy(l => l.Id.ToString(), StringComparer.Ordinal).ToList();
        return new Dataset(large, rows, inOrder);
    }

    /// <summary>
    /// The large project's polls, with the most log rows each plan may visit. A walk along the shared ReceivedAt index
    /// visits every other project's row received after the cursor (about <see cref="LaterRows"/>); a walk along the
    /// project's own rows visits its page, plus the rest of the burst the cursor sits in and of the one the page ends in
    /// (the id is not in the index, so a burst is read whole and sorted); a read of them sorted afterwards visits every
    /// one of its rows after the cursor. The cursors sit inside a burst, so the id breaks the tie at the page boundary.
    /// Measured before TOBS-205: 2515 rows visited for the ten rows from the end, 2505 for a poll that was caught up.
    /// </summary>
    public static IEnumerable<(string Read, LogTailQuery Query, long MaxRows)> Cases(Dataset data)
    {
        var tenFromEnd = data.After(LargeRows - 11);
        yield return ("ten rows from the end", new LogTailQuery(data.Large, tenFromEnd, Limit: 50), 20);
        yield return ("ten rows from the end, a page of three", new LogTailQuery(data.Large, tenFromEnd, Limit: 3), 12);
        yield return ("ten rows from the end, searched", new LogTailQuery(data.Large, tenFromEnd, Limit: 50, Search: "LARGE"), 20);
        yield return ("caught up", new LogTailQuery(data.Large, data.After(LargeRows - 1), Limit: 50), 5);
        yield return ("a backlog of five pages", new LogTailQuery(data.Large, data.After(LargeRows - 102), Limit: 20), 40);
        yield return ("from before its first row", new LogTailQuery(data.Large, BeforeAll, Limit: 20), 40);
    }

    /// <summary>A cursor before every row of the dataset.</summary>
    public static LogReceipt BeforeAll => LogReceipt.StartingAt(Start.AddMinutes(-1));
}
