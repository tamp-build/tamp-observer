using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// The log explorer read (TOBS-38) on the DuckDB tier: every optional filter, keyset paging, live-tail
/// ordering, the limit default and the row mapping, each asserted against the same seeded set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DuckDbLogQueryTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private static readonly TimeWindow Window = new(0, 1000);

    private sealed record Seed(Guid Project, Guid SvcA, Guid SvcB, Guid Env1, Guid Env2, Guid Ver1, Guid Ver2);

    // Four in-window logs (L1..L4 by time), one past the window end and one in another project.
    private async Task<Seed> SeedLogs()
    {
        var s = new Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        var l1 = Log(s.Project, s.SvcA, 100, "L1 Started worker", severity: 9, trace: "t1",
            attrs: new() { ["log.category"] = "Worker", ["tamp.session.id"] = "sess-1" });
        l1.EnvironmentId = s.Env1;
        l1.VersionId = s.Ver1;
        l1.SpanId = "span0001";

        var l2 = Log(s.Project, s.SvcA, 200, "L2 Connection REFUSED by upstream", severity: 17, trace: "t2",
            fingerprint: "fp-net", attrs: new() { ["log.category"] = "Net" });
        l2.VersionId = s.Ver2;

        var l3 = Log(s.Project, s.SvcB, 300, "L3 slow request", severity: 13,
            attrs: new() { ["tamp.session.id"] = "sess-2" });
        l3.EnvironmentId = s.Env1;
        l3.VersionId = s.Ver1;

        var l4 = Log(s.Project, s.SvcB, 400, "L4 connection reset", severity: 21, trace: "t2",
            attrs: new() { ["log.category"] = "Net", ["tamp.session.id"] = "sess-1" });
        l4.EnvironmentId = s.Env2;
        l4.VersionId = s.Ver2;

        await db.Save(l1, l2, l3, l4,
            Log(s.Project, s.SvcA, 1000, "L5 past the window"),
            Log(Guid.NewGuid(), s.SvcA, 150, "foreign project"));
        return s;
    }

    private async Task<string[]> Bodies(LogQuery query) =>
        (await db.Reads.GetLogsAsync(query)).Select(l => l.Body![..2]).ToArray();

    [Fact]
    public async Task Baseline_returns_the_window_newest_first()
    {
        var s = await SeedLogs();

        Assert.Equal(["L4", "L3", "L2", "L1"], await Bodies(new LogQuery(s.Project, Window)));
    }

    [Fact]
    public async Task Limit_caps_the_page_and_a_non_positive_limit_uses_the_default()
    {
        var s = await SeedLogs();

        Assert.Equal(["L4", "L3"], await Bodies(new LogQuery(s.Project, Window, Limit: 2)));
        Assert.Equal(["L4", "L3", "L2", "L1"], await Bodies(new LogQuery(s.Project, Window, Limit: 0)));
    }

    [Fact]
    public async Task Entity_filters_narrow_by_service_environment_and_version()
    {
        var s = await SeedLogs();

        Assert.Equal(["L2", "L1"], await Bodies(new LogQuery(s.Project, Window, ServiceId: s.SvcA)));
        Assert.Equal(["L3", "L1"], await Bodies(new LogQuery(s.Project, Window, EnvironmentId: s.Env1)));
        Assert.Equal(["L4", "L2"], await Bodies(new LogQuery(s.Project, Window, VersionId: s.Ver2)));
        Assert.Empty(await Bodies(new LogQuery(s.Project, Window, ServiceId: s.SvcA, EnvironmentId: s.Env2)));
    }

    [Fact]
    public async Task Severity_trace_category_and_session_filters_apply()
    {
        var s = await SeedLogs();

        Assert.Equal(["L4", "L2"], await Bodies(new LogQuery(s.Project, Window, MinSeverityNumber: 17)));
        Assert.Equal(["L4", "L2"], await Bodies(new LogQuery(s.Project, Window, TraceId: "t2")));
        Assert.Equal(["L4", "L2"], await Bodies(new LogQuery(s.Project, Window, Category: "Net")));
        Assert.Equal(["L4", "L1"], await Bodies(new LogQuery(s.Project, Window, SessionId: "sess-1")));

        // Empty strings mean "no filter", not "match the empty value".
        Assert.Equal(4, (await Bodies(new LogQuery(s.Project, Window, TraceId: "", Category: "", SessionId: "", Search: ""))).Length);
    }

    [Fact]
    public async Task Search_is_a_case_insensitive_body_substring()
    {
        var s = await SeedLogs();

        Assert.Equal(["L4", "L2"], await Bodies(new LogQuery(s.Project, Window, Search: "CONNECTION")));
        Assert.Equal(["L2"], await Bodies(new LogQuery(s.Project, Window, Search: "refused")));
        Assert.Equal(["L3"], await Bodies(new LogQuery(s.Project, Window, ServiceId: s.SvcB, MinSeverityNumber: 13, Search: "slow")));
    }

    [Fact]
    public async Task Before_pages_older_rows_and_the_tail_follows_received_order()
    {
        var s = await SeedLogs();

        // An old time-only cursor (the empty id) excludes its whole nanosecond.
        Assert.Equal(["L2", "L1"], await Bodies(new LogQuery(s.Project, Window, Before: new LogKey(300, Guid.Empty))));

        // The tail ignores event time: a row received later is served later, whatever time it carries.
        var project = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        IngestedLog Received(IngestedLog log, DateTimeOffset when)
        {
            log.ReceivedAt = when;
            return log;
        }
        await db.Save(
            Received(Log(project, s.SvcA, 300, "T1"), at),
            Received(Log(project, s.SvcA, 100, "T2"), at.AddSeconds(1)),
            Received(Log(project, s.SvcB, 200, "T3"), at.AddSeconds(2)));
        var tail = await db.Reads.TailLogsAsync(new LogTailQuery(project, LogReceipt.StartingAt(at.AddSeconds(1))));
        Assert.Equal(["T2", "T3"], tail.Logs.Select(l => l.Body));
        Assert.Equal(["T3"], (await db.Reads.TailLogsAsync(
            new LogTailQuery(project, LogReceipt.StartingAt(at), ServiceId: s.SvcB))).Logs.Select(l => l.Body));
        Assert.Empty((await db.Reads.TailLogsAsync(new LogTailQuery(project, tail.Last!.Value))).Logs);
    }

    [Fact]
    public async Task Rows_map_every_log_field()
    {
        var s = await SeedLogs();

        var logs = await db.Reads.GetLogsAsync(new LogQuery(s.Project, Window));

        IngestedLog l1 = logs.Single(l => l.Body!.StartsWith("L1", StringComparison.Ordinal));
        Assert.Equal(s.Project, l1.ProjectId);
        Assert.Equal(s.SvcA, l1.ServiceId);
        Assert.Equal(s.Env1, l1.EnvironmentId);
        Assert.Equal(s.Ver1, l1.VersionId);
        Assert.Equal(100, l1.TimeUnixNano);
        Assert.Equal(9, l1.SeverityNumber);
        Assert.Equal("INFO", l1.SeverityText);
        Assert.Equal("t1", l1.TraceId);
        Assert.Equal("span0001", l1.SpanId);
        Assert.Equal("Worker", l1.Attributes["log.category"]);
        Assert.Equal("sess-1", l1.Attributes["tamp.session.id"]);
        Assert.Null(l1.Fingerprint);
        Assert.Equal("host-1", l1.InstanceId);
        Assert.False(string.IsNullOrEmpty(l1.ReceiptId));

        IngestedLog l2 = logs.Single(l => l.Body!.StartsWith("L2", StringComparison.Ordinal));
        Assert.Null(l2.EnvironmentId);
        Assert.Null(l2.SpanId);
        Assert.Equal("fp-net", l2.Fingerprint);

        IngestedLog l3 = logs.Single(l => l.Body!.StartsWith("L3", StringComparison.Ordinal));
        Assert.Null(l3.TraceId);
    }

    [Fact]
    public async Task An_unknown_project_returns_no_logs()
    {
        Assert.Empty(await db.Reads.GetLogsAsync(new LogQuery(Guid.NewGuid(), Window)));
    }
}
