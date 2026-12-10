using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using static Tamp.Observer.Tests.Shared.RawReadPlans;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-201: the DuckDB tier's raw span and log reads, pushed into Postgres (TOBS-199), run against the same realistic
/// multi-project dataset as the floor's plan checks under <c>EXPLAIN ANALYZE</c>, go through the floor's (project, ...)
/// indexes and visit about the rows they select, never every project's: the floor's reads, plus the span and issue
/// series, the issue sessions and the session issue counts, which this tier answers from the raw rows rather than the
/// rollup.
/// TOBS-202: the pushed-down percentiles and operation issues compare their scope with the floor's expressions, so a
/// read narrowed by service or release goes through the ServiceId or VersionId index, and both tiers select the same.
/// TOBS-203: an environment's fingerprint counts visit only the project's rows, and both tiers' issue environment reads,
/// which compare the project and the environments as uuid, select the same.
/// TOBS-204: with the floor's statistics on the fingerprint expression, analyzed, the unnarrowed operation issues and an
/// environment's fingerprint counts go through the (project, fingerprint, ...) indexes and visit only the errors.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RawTableIndexPushdownTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    [Fact]
    public async Task The_main_raw_reads_go_through_the_project_indexes_and_visit_about_the_rows_they_select()
    {
        var data = Generate();
        await db.Store.BulkInsertAsync(data.Spans);
        await db.Store.BulkInsertAsync(data.Logs);
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        foreach (var table in new[] { SpanTable, LogTable })
        {
            await using var analyze = new NpgsqlCommand($"ANALYZE observer.{table}", conn);
            await analyze.ExecuteNonQueryAsync();
        }

        var sent = new List<string>();
        // The production rollup grid (60s), which the series reads' chart window is widened by.
        using var reads = new DuckDbObservabilityStore(db.ConnectionString) { OnRemoteQuery = sent.Add };
        var p = data.Projects[7];
        var (service, version, env) = (data.Services[p][1], data.Versions[p][0], data.Environments[p][0]);
        var session = Session(p, 1);
        var page = new LogKey(Window.StartUnixNano + (Window.EndUnixNano - Window.StartUnixNano) / 2, Guid.NewGuid());
        long Rows(Func<IngestedSpan, bool> span) => data.Spans.Count(s => s.ProjectId == p && span(s));
        var projectRows = Rows(_ => true);
        var windowRows = Rows(s => InWindow(s.StartUnixNano));
        var chartRows = Rows(s => InChartWindow(s.StartUnixNano, s.ReceivedAt));
        var serviceRows = Rows(s => s.ServiceId == service);
        var versionRows = Rows(s => s.VersionId == version);
        var fingerprintRows = Rows(s => s.Fingerprint == Fingerprint(p, 0));
        var errorRows = Rows(s => s.Fingerprint is not null);
        var windowErrorRows = Rows(s => s.Fingerprint is not null && InWindow(s.StartUnixNano));
        string[] listed = [session, Session(p, 2), RareSession(p)];
        var sessionRows = Rows(s => s.Attributes.GetValueOrDefault("tamp.session.id") == session);
        var listedRows = Rows(s => s.Attributes.TryGetValue("tamp.session.id", out var sid) && listed.Contains(sid));
        Bound[] Both(long max) => [new(SpanTable, max), new(LogTable, max)];
        string[] window = [TelemetryIndexes.SpanProjectStartIndex, TelemetryIndexes.LogProjectTimeIndex];
        // The series read a row's chart time, its event time or its received time (TOBS-156): two ranges, one over each.
        string[] chart = [.. window, TelemetryIndexes.SpanProjectReceivedIndex, TelemetryIndexes.LogProjectReceivedIndex];
        string[] fingerprint = [TelemetryIndexes.SpanFingerprintIndex, TelemetryIndexes.LogFingerprintIndex];
        string[] sessions = [TelemetryIndexes.SpanSessionIndex, TelemetryIndexes.LogSessionIndex];
        var serviceIndex = await MartenIndexAsync(conn, SpanTable, "ServiceId");
        var versionIndex = await MartenIndexAsync(conn, SpanTable, "VersionId");

        // Each read, the most rows of each table it may visit, and the indexes it must go through. The trace reads and
        // the stack traces are served by Marten's TraceId and VersionId indexes.
        var cases = new (string Read, Func<Task> Run, Bound[] Bounds, string[] Indexes)[]
        {
            ("log window", () => reads.GetLogsAsync(new LogQuery(p, Window, Limit: 20)), Both(40), window),
            ("log window, ascending", () => reads.GetLogsAsync(new LogQuery(p, Window, Limit: 20, Ascending: true)), Both(40), window),
            ("log window, paged", () => reads.GetLogsAsync(new LogQuery(p, Window, Limit: 20, Before: page)), Both(40), window),
            ("log window, by service", () => reads.GetLogsAsync(new LogQuery(p, Window, ServiceId: service, Limit: 20)), Both(projectRows), []),
            ("trace", () => reads.GetTraceAsync(p, Trace(p, 3)), Both(2), []),
            ("latest by trace", () => reads.GetLatestOccurrenceByTraceAsync(p, Trace(p, 2)), Both(2), []),
            ("latest by fingerprint", () => reads.GetLatestOccurrenceAsync(p, Fingerprint(p, 0)), Both(1), fingerprint),
            ("latest by rare fingerprint", () => reads.GetLatestOccurrenceAsync(p, RareFingerprint(p)), Both(1), fingerprint),
            ("latest exception", () => reads.GetLatestExceptionAsync(p, RareFingerprint(p)), Both(1), fingerprint),
            ("issue environments", () => reads.GetIssueEnvironmentCountsAsync(p, Fingerprint(p, 0), Window), Both(fingerprintRows), fingerprint),
            // The project's error occurrences in any environment over all time, through the partial fingerprint index
            // now that the fingerprint statistics let the planner cost it (TOBS-204).
            ("environment fingerprints", () => reads.GetEnvironmentFingerprintCountsAsync(p, [env]), Both(errorRows), fingerprint),
            ("latest by session", () => reads.GetLatestOccurrenceBySessionAsync(p, RareSession(p)), Both(1), sessions),
            ("occurrences by session", () => reads.GetOccurrencesBySessionAsync(p, session), Both(sessionRows), sessions),
            ("session issue counts", () => reads.GetSessionIssueCountsAsync(p, listed), Both(listedRows), sessions),
            ("stack traces", () => reads.GetExceptionStacktracesAsync(p, version), Both(versionRows), []),
            ("percentiles", () => reads.GetLatencyPercentilesAsync(new SpanQuery(p, Window)), Both(windowRows), window),
            ("percentiles, by service", () => reads.GetLatencyPercentilesAsync(new SpanQuery(p, Window, ServiceId: service)),
                Both(serviceRows), [serviceIndex]),
            ("percentiles, by release", () => reads.GetLatencyPercentilesAsync(new SpanQuery(p, Window, VersionId: version)),
                Both(versionRows), [versionIndex]),
            // The window's error spans only, through the (project, fingerprint, start) index (TOBS-204).
            ("operation issues", () => reads.GetOperationIssuesAsync(new SpanQuery(p, Window)), Both(windowErrorRows),
                [TelemetryIndexes.SpanFingerprintIndex]),
            ("operation issues, by service", () => reads.GetOperationIssuesAsync(new SpanQuery(p, Window, ServiceId: service)),
                Both(serviceRows), [serviceIndex]),
            ("operation issues, by release", () => reads.GetOperationIssuesAsync(new SpanQuery(p, Window, VersionId: version)),
                Both(versionRows), [versionIndex]),
            ("span series", () => reads.GetSpanSeriesAsync(new SpanQuery(p, Window), 6), Both(chartRows), chart),
            // The issue series and sessions read the error occurrences in the chart window. Since the fingerprint
            // statistics (TOBS-204) the planner can cost the partial (project, fingerprint or session, time) indexes
            // too, which hold the project's errors over all of its history, against the two chart ranges, which hold all
            // of its rows near the window; here the two visit about as many rows, so which one it takes is its choice,
            // and the check is the rows visited.
            ("issue series", () => reads.GetIssueSeriesAsync(p, Window, 6, env), Both(chartRows), []),
            ("issue sessions", () => reads.GetIssueSessionCountAsync(p, Window), Both(chartRows), []),
        };

        var failures = new List<string>();
        foreach (var (read, run, bounds, indexes) in cases)
        {
            sent.Clear();
            await run();
            Assert.True(sent.Count > 0, $"{read}: nothing was sent to Postgres");
            foreach (var sql in sent)
                Check(read, await ExplainAsync(conn, sql), bounds, indexes, failures);
        }
        Assert.True(failures.Count == 0, string.Join("\n\n", failures));

        // TOBS-202: both tiers select what the scope names, through the same expressions.
        var floor = new MartenObservabilityStore(db.Store, db.ConnectionString);
        foreach (var query in SpanScopes(data, p))
        {
            var selected = Select(data, query).ToList();
            Assert.Equal(Percentiles(selected), await reads.GetLatencyPercentilesAsync(query));
            Assert.Equal(await floor.GetLatencyPercentilesAsync(query), await reads.GetLatencyPercentilesAsync(query));
            Assert.Equal(OperationIssues(selected), await reads.GetOperationIssuesAsync(query));
            Assert.Equal(await floor.GetOperationIssuesAsync(query), await reads.GetOperationIssuesAsync(query));
        }

        // TOBS-203: both tiers' issue environment reads select what they name, through the same expressions.
        var other = data.Projects.First(q => q != p);
        foreach (var fp in new[] { Fingerprint(p, 0), Fingerprint(p, 2), RareFingerprint(p), Fingerprint(other, 0) })
            foreach (var w in new[] { Window, new TimeWindow(HistoryStart, Window.EndUnixNano) })
            {
                Assert.Equal(IssueEnvironmentCounts(data, p, fp, w), await reads.GetIssueEnvironmentCountsAsync(p, fp, w));
                Assert.Equal(await floor.GetIssueEnvironmentCountsAsync(p, fp, w), await reads.GetIssueEnvironmentCountsAsync(p, fp, w));
            }
        foreach (var envs in EnvironmentScopes(data, p))
        {
            Assert.Equal(EnvironmentFingerprintCounts(data, p, envs), await reads.GetEnvironmentFingerprintCountsAsync(p, envs));
            Assert.Equal(await floor.GetEnvironmentFingerprintCountsAsync(p, envs), await reads.GetEnvironmentFingerprintCountsAsync(p, envs));
        }
    }
}
