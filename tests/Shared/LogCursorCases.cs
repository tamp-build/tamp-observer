using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// The log cursor cases (TOBS-150), linked into every storage test project so each tier is walked the same way:
/// "load older" across a page boundary that cuts through rows sharing one nanosecond, and live tail across rows that
/// share one received microsecond and rows that arrive late carrying an old event time. A walk must return every row
/// exactly once, in the order the tier documents, at every page size.
/// </summary>
internal static class LogCursorCases
{
    /// <summary>When the seeded rows were received. Whole microseconds, so every tier holds exactly this value, and a
    /// non-zero offset, so a tier that compares the stored text instead of the instant shows.</summary>
    public static readonly DateTimeOffset Received = new(2026, 12, 9, 12, 0, 0, 123, 456, TimeSpan.FromHours(2));

    /// <summary>The page sizes each walk is run at: one row at a time, sizes that cut through the ties, and all.</summary>
    public static readonly int[] PageSizes = [1, 2, 3, 5, 200];

    /// <summary>
    /// Eleven logs of one project, with explicit random ids (so id order is not write order): seven at one nanosecond
    /// (500), two at 400 and two at 600. Received in three bursts, several to a microsecond, the way one OTLP batch
    /// lands; one row received a microsecond before <see cref="Received"/> sits outside the tail's start.
    /// </summary>
    public static List<IngestedLog> Seed(Guid project, Guid service, Guid version)
    {
        IngestedLog L(long time, int receivedMicros, string body) => new()
        {
            Id = Guid.NewGuid(), ProjectId = project, ServiceId = service, VersionId = version, TimeUnixNano = time,
            SeverityNumber = 9, SeverityText = "INFO", Body = body, InstanceId = "host-1", Attributes = [],
            ReceiptId = "r-cursor", ReceivedAt = Received.AddTicks(receivedMicros * 10L),
        };
        return
        [
            L(600, 0, "a"), L(500, 0, "b"), L(500, 0, "c"), L(400, 0, "d"),
            L(500, 1, "e"), L(500, 1, "f"), L(600, 1, "g"),
            L(500, 2, "h"), L(400, 2, "i"), L(500, 2, "j"),
            L(500, -1, "before the tail start"),
        ];
    }

    /// <summary>The explorer's order: newest first, a time tie broken on the id as lowercase text, descending.</summary>
    public static Guid[] ExplorerOrder(IEnumerable<IngestedLog> logs) =>
        logs.OrderByDescending(l => l.TimeUnixNano).ThenByDescending(l => l.Id.ToString(), StringComparer.Ordinal)
            .Select(l => l.Id).ToArray();

    /// <summary>Received order: oldest received first (to the microsecond), a tie broken on the id as text.</summary>
    public static Guid[] ReceivedOrder(IEnumerable<IngestedLog> logs) =>
        logs.OrderBy(l => Micros(l.ReceivedAt)).ThenBy(l => l.Id.ToString(), StringComparer.Ordinal)
            .Select(l => l.Id).ToArray();

    public static long Micros(DateTimeOffset at) => (at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10;

    /// <summary>Every row of the window, by "load older" from the first page: each page resumes strictly after the
    /// (time, id) of the last row of the one before, until a short page.</summary>
    public static async Task<List<IngestedLog>> PageAll(IObservabilityStore store, Guid project, TimeWindow window, int limit)
    {
        var all = new List<IngestedLog>();
        LogKey? before = null;
        for (var guard = 0; guard < 1000; guard++)
        {
            var page = await store.GetLogsAsync(new LogQuery(project, window, Limit: limit, Before: before));
            all.AddRange(page);
            if (page.Count < limit)
                return all;
            before = LogKey.Of(page[^1]);
        }
        throw new InvalidOperationException("load older never reached a short page");
    }

    /// <summary>Every row received after <paramref name="from"/>, by tail polls each resuming at the last position the
    /// one before served, until an empty poll. Returns the rows and where the walk ended.</summary>
    public static async Task<(List<IngestedLog> Logs, LogReceipt End)> TailAll(
        IObservabilityStore store, Guid project, LogReceipt from, int limit)
    {
        var all = new List<IngestedLog>();
        var at = from;
        for (var guard = 0; guard < 1000; guard++)
        {
            var page = await store.TailLogsAsync(new LogTailQuery(project, at, Limit: limit));
            if (page.Logs.Count == 0)
            {
                Assert.Null(page.Last);
                return (all, at);
            }
            all.AddRange(page.Logs);
            Assert.Equal(page.Logs[^1].Id, page.Last!.Value.Id);
            Assert.True(page.Last.Value.CompareTo(at) > 0, "a tail poll must move forward");
            at = page.Last.Value;
        }
        throw new InvalidOperationException("the tail never caught up");
    }

    /// <summary>
    /// Runs every case against <paramref name="store"/>; <paramref name="write"/> stores a batch on the tier. Covers:
    /// "load older" at each page size returns every row once in explorer order; the tail from <see cref="Received"/>
    /// returns every row received from then on once in received order; a row that arrives after the tail caught
    /// up, carrying an event time older than every row already served, is the next poll's answer; and the tail's
    /// filters, Environment and Version included, narrow it.
    /// </summary>
    public static async Task AssertAllAsync(IObservabilityStore store, Func<IReadOnlyList<IngestedLog>, Task> write)
    {
        var project = Guid.NewGuid();
        var (service, version) = (Guid.NewGuid(), Guid.NewGuid());
        var seeded = Seed(project, service, version);
        await write(seeded);
        var window = new TimeWindow(0, 1000);

        foreach (var limit in PageSizes)
        {
            var paged = await PageAll(store, project, window, limit);
            Assert.True(ExplorerOrder(seeded).SequenceEqual(paged.Select(l => l.Id)), $"load older at page size {limit}");
        }

        var tailed = seeded.Where(l => l.ReceivedAt >= Received).ToList();
        var end = default(LogReceipt);
        foreach (var limit in PageSizes)
        {
            var (logs, at) = await TailAll(store, project, LogReceipt.StartingAt(Received), limit);
            Assert.True(ReceivedOrder(tailed).SequenceEqual(logs.Select(l => l.Id)), $"tail at page size {limit}");
            end = at;
        }
        Assert.Equal(Micros(Received) + 2, end.ReceivedUnixMicros);

        // A late arrival: event time 1, older than every row served, received after the tail caught up.
        var late = Seed(project, service, version)[0];
        late.Body = "late";
        late.TimeUnixNano = 1;
        late.ReceivedAt = Received.AddSeconds(5);
        await write([late]);
        var next = await store.TailLogsAsync(new LogTailQuery(project, end));
        Assert.Equal(late.Id, Assert.Single(next.Logs).Id);
        Assert.Equal(new LogReceipt(Micros(late.ReceivedAt), late.Id), next.Last);
        Assert.Empty((await store.TailLogsAsync(new LogTailQuery(project, next.Last!.Value))).Logs);

        // The tail's filters narrow it as they narrow the explorer.
        Assert.Empty((await store.TailLogsAsync(new LogTailQuery(project, end, ServiceId: Guid.NewGuid()))).Logs);
        Assert.Single((await store.TailLogsAsync(new LogTailQuery(project, end, Search: "LATE"))).Logs);
        Assert.Empty((await store.TailLogsAsync(new LogTailQuery(project, end, MinSeverityNumber: 17))).Logs);

        // So do the filter bar's Environment and Version (TOBS-141).
        var (staging, v2) = (Guid.NewGuid(), Guid.NewGuid());
        var inStaging = Seed(project, service, v2)[1];
        inStaging.Body = "staging v2";
        inStaging.EnvironmentId = staging;
        inStaging.ReceivedAt = Received.AddSeconds(6);
        var elsewhere = Seed(project, service, version)[2];
        elsewhere.Body = "another environment";
        elsewhere.EnvironmentId = Guid.NewGuid();
        elsewhere.ReceivedAt = Received.AddSeconds(6);
        await write([inStaging, elsewhere]);
        var from = next.Last!.Value;
        async Task<IReadOnlyList<IngestedLog>> Tail(Guid? env, Guid? ver) =>
            (await store.TailLogsAsync(new LogTailQuery(project, from, EnvironmentId: env, VersionId: ver))).Logs;
        Assert.Equal(2, (await Tail(null, null)).Count);
        Assert.Equal(inStaging.Id, Assert.Single(await Tail(staging, null)).Id);
        Assert.Equal(inStaging.Id, Assert.Single(await Tail(null, v2)).Id);
        Assert.Equal(inStaging.Id, Assert.Single(await Tail(staging, v2)).Id);
        Assert.Empty(await Tail(staging, version));
        Assert.Empty(await Tail(Guid.NewGuid(), null));
    }

    /// <summary>
    /// Rows received at instants finer than a microsecond, which a tier may round or truncate when it stores them. The
    /// walk must still return each exactly once: the position a tier hands back is its own stored value, so resuming
    /// at it never re-serves the row it came from.
    /// </summary>
    public static async Task AssertSubMicrosecondReceiptsWalkOnceAsync(
        IObservabilityStore store, Func<IReadOnlyList<IngestedLog>, Task> write)
    {
        var project = Guid.NewGuid();
        var rows = Seed(project, Guid.NewGuid(), Guid.NewGuid()).Take(6).ToList();
        for (var i = 0; i < rows.Count; i++)
            rows[i].ReceivedAt = Received.AddTicks(i * 3 + 4); // .4, .7, 1.0, 1.3, 1.6, 1.9 microseconds in
        await write(rows);

        foreach (var limit in PageSizes)
        {
            var (logs, _) = await TailAll(store, project, LogReceipt.StartingAt(Received), limit);
            Assert.Equal(rows.Select(l => l.Id).Order(), logs.Select(l => l.Id).Order());
        }
    }
}
