using System.Text.Json;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Tests.Shared;

/// <summary>
/// TOBS-201, TOBS-202: what the raw span and log reads cost in Postgres, measured rather than guessed. A realistic
/// multi-project dataset (many projects writing side by side, each with its own services, releases, errors, sessions and
/// traces), and a plan inspector that runs a read's SQL under <c>EXPLAIN ANALYZE</c> and counts the table rows its plan
/// actually visited: the rows a scan node returned plus the rows it threw away by filter or recheck. A read served by an
/// index that matches its predicate visits about the rows it selects; a read walking an index or table every project
/// shares visits every project's rows. Linked into both storage test projects, so the floor's reads and the DuckDB
/// pushdown are held to the same numbers.
/// </summary>
public static class RawReadPlans
{
    public const string SpanTable = "mt_doc_ingestedspan";
    public const string LogTable = "mt_doc_ingestedlog";

    public const int Projects = 40;
    public const int RowsPerProject = 240;
    public const int ServicesPerProject = 8;
    public const int VersionsPerProject = 24;
    public const int SessionsPerProject = 10;

    private const long Hour = 3_600L * 1_000_000_000L;

    /// <summary>When the stored history starts: four hours before the end of <see cref="Window"/>.</summary>
    public const long HistoryStart = 1_800_000_000L * 1_000_000_000L;

    /// <summary>The read window: the last of the four hours stored, as a live install is read over its recent history
    /// while it keeps more. A read that narrows by project but not by time visits four times the rows it selects.</summary>
    public static TimeWindow Window { get; } = new(HistoryStart + 3 * Hour, HistoryStart + 4 * Hour);

    /// <summary>When row <paramref name="i"/> of the project at <paramref name="k"/> happened: the projects' rows
    /// interleave, a nanosecond apart, evenly over the history.</summary>
    public static long At(int i, int k) => HistoryStart + (i + 1) * (4 * Hour / (RowsPerProject + 1)) + k;

    /// <summary>The generated rows and each project's dimensions.</summary>
    public sealed record Dataset(
        Guid[] Projects, List<IngestedSpan> Spans, List<IngestedLog> Logs,
        Dictionary<Guid, Guid[]> Services, Dictionary<Guid, Guid[]> Versions, Dictionary<Guid, Guid[]> Environments);

    /// <summary>A recurring error of the project: about a tenth of its rows of each signal.</summary>
    public static string Fingerprint(Guid project, int k) => $"fp-{project:N}-{k}";

    /// <summary>An error the project raised once, at the start of the window: its latest occurrence is the oldest row.</summary>
    public static string RareFingerprint(Guid project) => $"fp-{project:N}-rare";

    /// <summary>A browser session of the project: every other row carries one.</summary>
    public static string Session(Guid project, int k) => $"session-{project:N}-{k}";

    /// <summary>A session seen once, at the start of the window, on an error.</summary>
    public static string RareSession(Guid project) => $"session-{project:N}-rare";

    public static string Trace(Guid project, int i) => $"{project:N}{i:D8}";

    /// <summary>Whether a row happened in <see cref="Window"/>.</summary>
    public static bool InWindow(long at) => at >= Window.StartUnixNano && at < Window.EndUnixNano;

    /// <summary>Whether a row can chart in <see cref="Window"/> on the DuckDB tier's raw series: its event time or its
    /// received time is within a 60 s rollup bucket and a second of it, the rows that tier's Postgres selection keeps
    /// (TOBS-199).</summary>
    public static bool InChartWindow(long at, DateTimeOffset received)
    {
        const long slack = 61_000_000_000L;
        var receivedNano = (received.UtcTicks - DateTime.UnixEpoch.Ticks) * 100;
        return (at >= Window.StartUnixNano - slack && at < Window.EndUnixNano + slack)
               || (receivedNano >= Window.StartUnixNano - slack && receivedNano < Window.EndUnixNano + slack);
    }

    /// <summary>
    /// <see cref="Projects"/> projects, each with <see cref="RowsPerProject"/> spans and as many logs over the history
    /// (<see cref="At"/>), interleaved in time with the other projects' rows. Row i of a project: service i % 8, release
    /// i % 24, environment i / 4 % 2 (so each environment has errors) except none on every twelfth row (i % 12 == 10, an
    /// error with fingerprint 2); every even row carries a session (one of ten); every fourth row (i % 4 == 2) is an
    /// error with one of three fingerprints; row 0, the oldest, is an error with the rare fingerprint and the rare
    /// session. Received two seconds after it happened.
    /// </summary>
    public static Dataset Generate()
    {
        var projects = Enumerable.Range(0, Projects).Select(_ => Guid.NewGuid()).ToArray();
        var services = projects.ToDictionary(p => p, _ => Enumerable.Range(0, ServicesPerProject).Select(_ => Guid.NewGuid()).ToArray());
        var versions = projects.ToDictionary(p => p, _ => Enumerable.Range(0, VersionsPerProject).Select(_ => Guid.NewGuid()).ToArray());
        var environments = projects.ToDictionary(p => p, _ => new[] { Guid.NewGuid(), Guid.NewGuid() });
        var spans = new List<IngestedSpan>();
        var logs = new List<IngestedLog>();
        for (var i = 0; i < RowsPerProject; i++)
            for (var k = 0; k < Projects; k++)
            {
                var p = projects[k];
                var at = At(i, k);
                var received = DateTimeOffset.FromUnixTimeMilliseconds(at / 1_000_000 + 2_000);
                var fingerprint = i == 0 ? RareFingerprint(p) : i % 4 == 2 ? Fingerprint(p, i / 4 % 3) : null;
                Guid? environment = i % 12 == 10 ? null : environments[p][i / 4 % 2];
                var attributes = new Dictionary<string, string>();
                if (i == 0)
                    attributes["tamp.session.id"] = RareSession(p);
                else if (i % 2 == 0)
                    attributes["tamp.session.id"] = Session(p, i / 2 % SessionsPerProject);
                if (fingerprint is not null)
                    attributes["exception.stacktrace"] = $"at Frame{i % 3}";
                spans.Add(new IngestedSpan
                {
                    Id = Guid.NewGuid(), ProjectId = p, ServiceId = services[p][i % ServicesPerProject],
                    EnvironmentId = environment, VersionId = versions[p][i % VersionsPerProject],
                    TraceId = Trace(p, i), SpanId = $"{i:D16}", Name = $"op-{i % 5}", Kind = 2,
                    StartUnixNano = at, EndUnixNano = at + 1_000 + i, DurationNano = 1_000 + i,
                    StatusCode = fingerprint is null ? 0 : 2, Attributes = new(attributes), Fingerprint = fingerprint,
                    ReceiptId = "r-plans", ReceivedAt = received,
                });
                logs.Add(new IngestedLog
                {
                    Id = Guid.NewGuid(), ProjectId = p, ServiceId = services[p][i % ServicesPerProject],
                    EnvironmentId = environment, VersionId = versions[p][i % VersionsPerProject],
                    TraceId = Trace(p, i), SpanId = $"{i:D16}", TimeUnixNano = at,
                    SeverityNumber = fingerprint is null ? 9 : 17, SeverityText = fingerprint is null ? "INFO" : "ERROR",
                    Body = $"line {i}", Attributes = new(attributes), Fingerprint = fingerprint,
                    ReceiptId = "r-plans", ReceivedAt = received,
                });
            }
        return new Dataset(projects, spans, logs, services, versions, environments);
    }

    /// <summary>A read's plan as Postgres ran it: the table rows each relation's scan nodes visited, the indexes the plan
    /// went through, and the plan's text.</summary>
    public sealed record Plan(string Sql, string Text, IReadOnlyDictionary<string, long> RowsVisited, IReadOnlyList<string> Indexes)
    {
        public long Visited(string table) => RowsVisited.GetValueOrDefault(table);
        public bool Uses(string index) => Indexes.Contains(index);
        public bool Limited => Text.StartsWith("Limit", StringComparison.Ordinal);
        public override string ToString() => $"{Sql}\n{Text}";
    }

    /// <summary>
    /// Run <paramref name="sql"/> under <c>EXPLAIN ANALYZE</c> with sequential scans priced out, as the index tests do: of
    /// the indexes its predicate can use, the planner takes the one its statistics say is cheapest, so a read with no
    /// index matching its predicate shows up as a walk over one every project shares rather than as a small-table seq
    /// scan. Parallel workers are off so the counts are the whole plan's.
    /// </summary>
    public static async Task<Plan> ExplainAsync(NpgsqlConnection conn, string sql, IEnumerable<NpgsqlParameter>? parameters = null)
    {
        await using (var settings = new NpgsqlCommand("SET enable_seqscan = off; SET max_parallel_workers_per_gather = 0", conn))
            await settings.ExecuteNonQueryAsync();
        var parameterList = parameters?.ToList() ?? [];

        string json;
        await using (var cmd = Command(conn, "EXPLAIN (ANALYZE, FORMAT JSON) " + sql, parameterList))
            json = (string)(await cmd.ExecuteScalarAsync())!;
        var lines = new List<string>();
        await using (var cmd = Command(conn, "EXPLAIN (ANALYZE, COSTS OFF, TIMING OFF, SUMMARY OFF) " + sql, parameterList))
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                lines.Add(reader.GetString(0));

        var visited = new Dictionary<string, long>(StringComparer.Ordinal);
        var indexes = new List<string>();
        using var doc = JsonDocument.Parse(json);
        Walk(doc.RootElement[0].GetProperty("Plan"), visited, indexes);
        return new Plan(sql, string.Join("\n", lines), visited, indexes);
    }

    private static NpgsqlCommand Command(NpgsqlConnection conn, string sql, List<NpgsqlParameter> parameters)
    {
        var cmd = new NpgsqlCommand(sql, conn);
        foreach (var p in parameters)
            cmd.Parameters.Add(p.Clone());
        return cmd;
    }

    private static void Walk(JsonElement node, Dictionary<string, long> visited, List<string> indexes)
    {
        if (node.TryGetProperty("Index Name", out var index))
            indexes.Add(index.GetString()!);
        if (node.TryGetProperty("Relation Name", out var relation))
        {
            var loops = Number(node, "Actual Loops");
            var rows = Number(node, "Actual Rows") + Number(node, "Rows Removed by Filter") + Number(node, "Rows Removed by Index Recheck");
            var name = relation.GetString()!;
            visited[name] = visited.GetValueOrDefault(name) + (long)Math.Round(rows * Math.Max(loops, 1));
        }
        if (node.TryGetProperty("Plans", out var children))
            foreach (var child in children.EnumerateArray())
                Walk(child, visited, indexes);
    }

    private static double Number(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) ? value.GetDouble() : 0;

    /// <summary>A read and the most rows of each table its plan may visit.</summary>
    public sealed record Bound(string Table, long MaxRows);

    /// <summary>Check one plan against its bounds and the indexes it must go through, adding a line per miss. An index
    /// on one telemetry table is required only of the plans that read that table.</summary>
    public static void Check(string read, Plan plan, IEnumerable<Bound> bounds, IEnumerable<string> mustUse, List<string> failures)
    {
        foreach (var (table, max) in bounds)
            if (plan.Sql.Contains(table, StringComparison.Ordinal) && plan.Visited(table) > max)
                failures.Add($"{read}: visits {plan.Visited(table)} rows of {table}, at most {max} expected:\n{plan}");
        foreach (var index in mustUse)
        {
            var table = index.StartsWith(SpanTable, StringComparison.Ordinal) ? SpanTable
                : index.StartsWith(LogTable, StringComparison.Ordinal) ? LogTable : null;
            if ((table is null || plan.Sql.Contains(table, StringComparison.Ordinal)) && !plan.Uses(index))
                failures.Add($"{read}: does not go through {index}:\n{plan}");
        }
    }

    /// <summary>The one index Marten built on <paramref name="table"/> over <paramref name="member"/>, apart from the
    /// observer's own (project, ...) indexes.</summary>
    public static async Task<string> MartenIndexAsync(NpgsqlConnection conn, string table, string member)
    {
        await using var cmd = new NpgsqlCommand(
            "SELECT indexname FROM pg_indexes WHERE schemaname = 'observer' AND tablename = @table"
            + " AND strpos(indexdef, @member) > 0 AND strpos(indexdef, '''ProjectId''') = 0", conn);
        cmd.Parameters.AddWithValue("table", table);
        cmd.Parameters.AddWithValue("member", $"'{member}'");
        var found = new List<string>();
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                found.Add(reader.GetString(0));
        return found.Count == 1 ? found[0] : throw new InvalidOperationException($"{found.Count} indexes over {member} on {table}");
    }

    /// <summary>The reference percentiles of the given spans: nearest-rank over their durations (TOBS-143), as every tier
    /// computes them.</summary>
    public static LatencyPercentiles Percentiles(IEnumerable<IngestedSpan> spans)
    {
        var list = spans.ToList();
        if (list.Count == 0)
            return new LatencyPercentiles(0, 0, 0, 0);
        var sorted = list.Select(s => s.DurationNano).Order().ToList();
        return new LatencyPercentiles(list.Count, NearestRank.Of(sorted, 50), NearestRank.Of(sorted, 95), NearestRank.Of(sorted, 99),
            list.Count(s => s.StatusCode == 2));
    }

    /// <summary>The reference operation issues of the given spans: the most frequent fingerprint per operation.</summary>
    public static IReadOnlyList<OperationIssue> OperationIssues(IEnumerable<IngestedSpan> spans) =>
        OperationIssue.TopPerOperation(spans
            .Where(s => !string.IsNullOrEmpty(s.Fingerprint) && s.Name is not null)
            .GroupBy(s => (Name: s.Name!, Fingerprint: s.Fingerprint!))
            .Select(g => (g.Key.Name, g.Key.Fingerprint, (long)g.Count())));

    /// <summary>The span scopes the TOBS-202 checks compare: the project alone, then each of its service, environment
    /// and release, and all three, then another project's service and release, which select nothing.</summary>
    public static IEnumerable<SpanQuery> SpanScopes(Dataset data, Guid p)
    {
        var other = data.Projects.First(q => q != p);
        var (service, env, version) = (data.Services[p][2], data.Environments[p][0], data.Versions[p][2]);
        yield return new SpanQuery(p, Window);
        yield return new SpanQuery(p, Window, ServiceId: service);
        yield return new SpanQuery(p, Window, EnvironmentId: env);
        yield return new SpanQuery(p, Window, VersionId: version);
        yield return new SpanQuery(p, Window, service, env, version);
        yield return new SpanQuery(p, Window, ServiceId: data.Services[other][2]);
        yield return new SpanQuery(p, Window, VersionId: data.Versions[other][2]);
    }

    /// <summary>Each of the dataset's rows (span and log) as (project, environment, fingerprint, time).</summary>
    private static IEnumerable<(Guid Project, Guid? Environment, string? Fingerprint, long At)> Occurrences(Dataset data) =>
        data.Spans.Select(s => (s.ProjectId, s.EnvironmentId, s.Fingerprint, s.StartUnixNano))
            .Concat(data.Logs.Select(l => (l.ProjectId, l.EnvironmentId, l.Fingerprint, l.TimeUnixNano)));

    /// <summary>The reference issue environment breakdown (TOBS-26): the Issue's span and log occurrences in the window,
    /// counted per environment, largest first, the unattributed ones last as a null environment.</summary>
    public static IReadOnlyList<EnvironmentCount> IssueEnvironmentCounts(Dataset data, Guid project, string fingerprint, TimeWindow window) =>
        Occurrences(data)
            .Where(o => o.Project == project && o.Fingerprint == fingerprint && o.At >= window.StartUnixNano && o.At < window.EndUnixNano)
            .GroupBy(o => o.Environment)
            .Select(g => new EnvironmentCount(g.Key, g.LongCount()))
            .OrderByDescending(c => c.Count).ThenBy(c => c.EnvironmentId is null).ThenBy(c => c.EnvironmentId)
            .ToList();

    /// <summary>The reference fingerprint counts of a project's environments: its span and log occurrences with a
    /// fingerprint, in any of the environments, counted per fingerprint.</summary>
    public static EnvironmentFingerprintCounts EnvironmentFingerprintCounts(Dataset data, Guid project, IReadOnlyCollection<Guid> environments)
    {
        var counts = new EnvironmentFingerprintCounts();
        foreach (var o in Occurrences(data))
            if (o.Project == project && o.Environment is Guid env && environments.Contains(env) && !string.IsNullOrEmpty(o.Fingerprint))
                counts.Tally(o.Fingerprint, 1);
        return counts;
    }

    /// <summary>The environment scopes the TOBS-203 checks compare: each of the project's environments, both, and
    /// another project's, which selects nothing.</summary>
    public static IEnumerable<Guid[]> EnvironmentScopes(Dataset data, Guid p)
    {
        var (envs, other) = (data.Environments[p], data.Environments[data.Projects.First(q => q != p)]);
        yield return [envs[0]];
        yield return [envs[1]];
        yield return envs;
        yield return [other[0]];
    }

    /// <summary>The dataset's spans a span query selects, as every tier must: the project's spans that started in the
    /// window, in its service, environment and release when given.</summary>
    public static IEnumerable<IngestedSpan> Select(Dataset data, SpanQuery q) => data.Spans.Where(s =>
        s.ProjectId == q.ProjectId && s.StartUnixNano >= q.Window.StartUnixNano && s.StartUnixNano < q.Window.EndUnixNano
        && (q.ServiceId is null || s.ServiceId == q.ServiceId) && (q.EnvironmentId is null || s.EnvironmentId == q.EnvironmentId)
        && (q.VersionId is null || s.VersionId == q.VersionId));
}
