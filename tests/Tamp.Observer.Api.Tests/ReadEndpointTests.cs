using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The read endpoints over the read interface (ADR 0006), driven through the real pipeline against a recording
/// fake store. These pin the translation each endpoint owns: query string to read-interface query, the defaults
/// it fills in, the capability it demands, and that a malformed request is refused before any read happens.
/// </summary>
public sealed class ReadEndpointTests
{
    private static readonly Guid Project = Guid.NewGuid();
    private static readonly Guid Service = Guid.NewGuid();
    // Replay session ids are UUIDs (ADR 0010); anything else is a 404 (TOBS-146).
    private const string StoredSession = "5d3c2b1a-0000-4000-8000-000000000001";

    [Fact]
    public async Task Spa_config_is_anonymous_and_names_the_oidc_client()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var config = await client.GetFromJsonAsync<SpaConfig>("/config.json");

        Assert.NotNull(config);
        Assert.False(string.IsNullOrEmpty(config!.OidcClientId));
        Assert.False(string.IsNullOrEmpty(config.Environment));
    }

    [Fact]
    public async Task Latency_passes_the_window_and_service_filter_to_the_store()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/latency?start=100&end=200&service={Service}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new SpanQuery(Project, new TimeWindow(100, 200), Service), app.Store.LastSpanQuery);
    }

    [Fact]
    public async Task Latency_without_a_window_is_a_bad_request_and_never_reads()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/latency");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(app.Store.LastSpanQuery);
    }

    [Fact]
    public async Task Non_guid_project_id_does_not_match_a_route()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync("/api/projects/not-a-guid/latency?start=0&end=1");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(app.Store.LastSpanQuery);
    }

    [Fact]
    public async Task Span_series_defaults_to_48_buckets()
    {
        using var app = new ApiFactory();
        app.Store.SpanSeries.Add(new SeriesBucket(100, 7, 2, 900, 64));
        using var client = app.CreateAuthedClient();

        var series = await client.GetFromJsonAsync<List<SeriesBucket>>($"/api/projects/{Project}/series?start=100&end=200");

        Assert.Equal(48, app.Store.LastBuckets);
        Assert.Equal(new SpanQuery(Project, new TimeWindow(100, 200)), app.Store.LastSpanQuery);
        var bucket = Assert.Single(series!);
        Assert.Equal(new SeriesBucket(100, 7, 2, 900, 64), bucket);
    }

    [Fact]
    public async Task Span_series_honours_an_explicit_bucket_count_and_service()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/series?start=0&end=10&buckets=12&service={Service}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(12, app.Store.LastBuckets);
        Assert.Equal(Service, app.Store.LastSpanQuery!.ServiceId);
    }

    [Fact]
    public async Task Issue_series_defaults_to_24_buckets_over_the_window()
    {
        using var app = new ApiFactory();
        app.Store.IssueSeriesRows.Add(new IssueSeries("fp-1", [1, 0, 3], 2));
        using var client = app.CreateAuthedClient();

        var rows = await client.GetFromJsonAsync<List<IssueSeries>>($"/api/projects/{Project}/issues/series?start=5&end=50");

        Assert.Equal(24, app.Store.LastBuckets);
        Assert.Equal(new TimeWindow(5, 50), app.Store.LastWindow);
        var row = Assert.Single(rows!);
        Assert.Equal("fp-1", row.Fingerprint);
        Assert.Equal([1L, 0L, 3L], row.Buckets);
        Assert.Equal(2, row.Sessions);
    }

    [Fact]
    public async Task Issue_sessions_returns_the_distinct_count_over_the_window()
    {
        using var app = new ApiFactory();
        app.Store.IssueSeriesRows.Add(new IssueSeries("fp-1", [1], 2));
        app.Store.IssueSeriesRows.Add(new IssueSeries("fp-2", [1], 2));
        app.Store.IssueSessions = 3;
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<IssueSessionCount>($"/api/projects/{Project}/issues/sessions?start=5&end=50");

        // The tier's distinct answer, not the 4 the per-issue counts sum to.
        Assert.Equal(3, view!.Sessions);
        Assert.Equal(new TimeWindow(5, 50), app.Store.LastWindow);
    }

    [Fact]
    public async Task Issue_sessions_is_null_when_the_tier_cannot_answer_and_needs_a_window()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<IssueSessionCount>($"/api/projects/{Project}/issues/sessions?start=0&end=1");
        Assert.Null(view!.Sessions);

        var missing = await client.GetAsync($"/api/projects/{Project}/issues/sessions");
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(25, 25)]
    public async Task Top_operations_honours_an_explicit_limit(int requested, int expected)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var ops = await client.GetFromJsonAsync<List<OperationStat>>(
            $"/api/projects/{Project}/operations?start=0&end=10&limit={requested}");

        Assert.Equal(expected, app.Store.LastLimit);
        Assert.Equal("GET /", Assert.Single(ops!).Operation);
    }

    [Theory]
    [InlineData("/operations")]
    [InlineData("/operations/series")]
    public async Task Operations_default_to_10_when_no_limit_is_given(string path)
    {
        // limit is optional (TOBS-67): omitting it reads the top 10 rather than failing to bind.
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}{path}?start=0&end=10");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(10, app.Store.LastLimit);
    }

    [Fact]
    public async Task Operation_series_defaults_buckets_and_limit()
    {
        using var app = new ApiFactory();
        app.Store.OperationSeriesRows.Add(new OperationSeries("POST /x", 9, 1, 1234, [new SeriesBucket(0, 9, 1)]));
        using var client = app.CreateAuthedClient();

        var rows = await client.GetFromJsonAsync<List<OperationSeries>>(
            $"/api/projects/{Project}/operations/series?start=0&end=10&service={Service}");

        Assert.Equal(24, app.Store.LastBuckets);
        Assert.Equal(10, app.Store.LastLimit);
        Assert.Equal(Service, app.Store.LastSpanQuery!.ServiceId);
        var row = Assert.Single(rows!);
        Assert.Equal("POST /x", row.Operation);
        Assert.Equal(1234, row.P95Nano);
    }

    [Fact]
    public async Task Latest_metrics_are_served_for_the_window()
    {
        using var app = new ApiFactory();
        app.Store.LatestMetrics.Add(new MetricLatest("up", Service, 1, 99, MetricKinds.Gauge, 1));
        using var client = app.CreateAuthedClient();

        var rows = await client.GetFromJsonAsync<List<MetricLatest>>($"/api/projects/{Project}/metrics?start=1&end=2");

        Assert.Equal(new TimeWindow(1, 2), app.Store.LastWindow);
        Assert.Equal(new MetricLatest("up", Service, 1, 99, MetricKinds.Gauge, 1), Assert.Single(rows!));
    }

    [Fact]
    public async Task Metric_series_passes_name_service_and_default_buckets()
    {
        using var app = new ApiFactory();
        app.Store.MetricSeries.Add(new MetricBucket(10, 0.5));
        using var client = app.CreateAuthedClient();

        var rows = await client.GetFromJsonAsync<List<MetricBucket>>(
            $"/api/projects/{Project}/metrics/series?start=0&end=100&name=queue.depth&service={Service}");

        Assert.Equal("queue.depth", app.Store.LastMetricName);
        Assert.Equal(Service, app.Store.LastMetricService);
        Assert.Equal(48, app.Store.LastBuckets);
        Assert.Equal(new MetricBucket(10, 0.5), Assert.Single(rows!));
    }

    [Fact]
    public async Task Metric_series_without_a_name_is_a_bad_request()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/metrics/series?start=0&end=100");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(app.Store.LastMetricName);
    }

    [Fact]
    public async Task Trace_returns_the_spans_and_logs_for_the_trace_id()
    {
        using var app = new ApiFactory();
        app.Store.Traces["t-1"] = new TraceView(
            [Span("t-1", "s-1", "GET /a", 0, 10, 0)],
            [Log("t-1", 9, "hello")]);
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<TraceView>($"/api/projects/{Project}/traces/t-1");

        Assert.Equal("GET /a", Assert.Single(view!.Spans).Name);
        Assert.Equal("hello", Assert.Single(view.Logs).Body);
    }

    [Fact]
    public async Task Logs_translate_every_filter_into_the_log_query()
    {
        using var app = new ApiFactory();
        app.Store.Logs.Add(Log("t-9", 17, "boom"));
        using var client = app.CreateAuthedClient();
        var env = app.Catalog.AddEnvironment(Project, "staging").Id;
        var ver = app.Catalog.AddVersion(Project, Service, "1.2.3", 4).Id;

        var page = await client.GetFromJsonAsync<LogPageView>(
            $"/api/projects/{Project}/logs?start=10&end=20&service={Service}&minSeverity=13&category=App.Db&q=timeout" +
            $"&environment={env}&version={ver}&traceId=t-9&sessionId=sess-1&cursor=15");

        var q = app.Store.LastLogQuery!;
        Assert.Equal(Project, q.ProjectId);
        Assert.Equal(new TimeWindow(10, 20), q.Window);
        Assert.Equal(Service, q.ServiceId);
        Assert.Equal(13, q.MinSeverityNumber);
        Assert.Equal(200, q.Limit);
        Assert.Equal("App.Db", q.Category);
        Assert.Equal("timeout", q.Search);
        Assert.Equal(env, q.EnvironmentId);
        Assert.Equal(ver, q.VersionId);
        Assert.Equal("t-9", q.TraceId);
        Assert.Equal("sess-1", q.SessionId);
        // An old time-only cursor still pages: strictly before that nanosecond (the empty id sorts first).
        Assert.Equal(new LogKey(15, Guid.Empty), q.Before);
        Assert.False(q.Ascending);
        Assert.Equal("boom", Assert.Single(page!.Logs).Body);
        Assert.Null(page.NextCursor); // a short page: nothing older
    }

    [Fact]
    public async Task A_full_logs_page_hands_out_a_cursor_that_pages_strictly_after_its_last_row()
    {
        using var app = new ApiFactory();
        var newer = Log("t-1", 9, "newer");
        newer.TimeUnixNano = 500;
        var tied = Log("t-1", 9, "tied");
        tied.TimeUnixNano = 500;
        app.Store.Logs.AddRange([newer, tied]);
        using var client = app.CreateAuthedClient();

        var page = await client.GetFromJsonAsync<LogPageView>($"/api/projects/{Project}/logs?start=0&end=1000&limit=2");
        Assert.NotNull(page!.NextCursor);
        // Opaque: the id does not show through.
        Assert.DoesNotContain(tied.Id.ToString("N"), page.NextCursor, StringComparison.OrdinalIgnoreCase);

        await client.GetStringAsync($"/api/projects/{Project}/logs?start=0&end=1000&limit=2&cursor={page.NextCursor}");
        // Time and id together, so the next page resumes between rows that share the nanosecond.
        Assert.Equal(new LogKey(500, tied.Id), app.Store.LastLogQuery!.Before);
    }

    [Fact]
    public async Task A_logs_page_is_served_at_most_a_thousand_rows()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        await client.GetStringAsync($"/api/projects/{Project}/logs?start=0&end=1&limit=50000");

        Assert.Equal(LogCursors.MaxPage, app.Store.LastLogQuery!.Limit);
    }

    [Fact]
    public async Task Log_tail_without_a_cursor_starts_at_the_settle_horizon_and_hands_out_the_next()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();
        var now = app.Clock.GetUtcNow();

        var view = await client.GetFromJsonAsync<LogTailView>($"/api/projects/{Project}/logs/tail?limit=5&category=c&q=s");

        var q = app.Store.LastTailQuery!;
        Assert.Equal(LogTail.Start(now), q.After);
        Assert.Equal(5, q.Limit);
        Assert.Equal("c", q.Category);
        Assert.Equal("s", q.Search);
        Assert.Empty(view!.Logs);
        // Nothing was served: the next poll resumes at the horizon, which has not moved.
        Assert.True(LogCursors.TryParseTail(view.Cursor, out var next));
        Assert.Equal(LogTail.Start(now), next);
    }

    [Fact]
    public async Task Log_tail_cursor_round_trips_and_resumes_after_the_last_row_of_a_full_page()
    {
        using var app = new ApiFactory();
        var now = app.Clock.GetUtcNow();
        // Two rows received well before the settle horizon, one late arrival carrying an old event time.
        var first = Log("t-1", 9, "first");
        first.ReceivedAt = now.AddMinutes(-2);
        var late = Log("t-1", 9, "late");
        late.TimeUnixNano = 1;
        late.ReceivedAt = now.AddMinutes(-1);
        app.Store.Logs.AddRange([first, late]);
        using var client = app.CreateAuthedClient();
        var start = LogCursors.Tail(LogReceipt.StartingAt(now.AddMinutes(-3)));

        var view = await client.GetFromJsonAsync<LogTailView>($"/api/projects/{Project}/logs/tail?limit=2&cursor={start}");

        Assert.Equal(LogReceipt.StartingAt(now.AddMinutes(-3)), app.Store.LastTailQuery!.After);
        Assert.Equal(["first", "late"], view!.Logs.Select(l => l.Body));
        await client.GetStringAsync($"/api/projects/{Project}/logs/tail?limit=2&cursor={view.Cursor}");
        Assert.Equal(app.Store.ReceiptOf(late), app.Store.LastTailQuery!.After);
    }

    [Fact]
    public async Task Log_tail_cursor_older_than_the_bound_resumes_at_the_bound()
    {
        // TOBS-174: an eight-hour-old cursor (a tab that slept) asks the store only for what arrived in the last
        // MaxBehind, and the cursor handed back moves on from there.
        using var app = new ApiFactory();
        var now = app.Clock.GetUtcNow();
        using var client = app.CreateAuthedClient();
        var old = LogCursors.Tail(LogReceipt.StartingAt(now.AddHours(-8)));

        var view = await client.GetFromJsonAsync<LogTailView>($"/api/projects/{Project}/logs/tail?cursor={old}");

        Assert.Equal(LogReceipt.StartingAt(now - LogTail.MaxBehind), app.Store.LastTailQuery!.After);
        Assert.True(LogCursors.TryParseTail(view!.Cursor, out var next));
        Assert.Equal(LogTail.Start(now), next);
    }

    // Above 2^53 (9007199254740992): as a JSON number a browser reads this back as 1796822528155326976.
    private const long PastDoublePrecision = 1796822528155327100;

    [Fact]
    public async Task Log_timestamps_go_out_as_exact_strings_and_round_trip_as_cursors()
    {
        // TOBS-139: the SPA pages and tails logs with the timeUnixNano it was sent. As a JSON number that value
        // lost its low bits in the browser, so the tail re-sent rows and "load older" skipped or repeated them.
        using var app = new ApiFactory();
        var log = Log("t-1", 9, "edge");
        log.TimeUnixNano = PastDoublePrecision;
        app.Store.Logs.Add(log);
        using var client = app.CreateAuthedClient();

        using var doc = JsonDocument.Parse(await client.GetStringAsync($"/api/projects/{Project}/logs?start=0&end={long.MaxValue}"));
        var row = doc.RootElement.GetProperty("logs")[0];
        var time = row.GetProperty("timeUnixNano");
        Assert.Equal(JsonValueKind.String, time.ValueKind);
        Assert.Equal("1796822528155327100", time.GetString());
        // Other numbers keep their shape: only Unix-nanosecond timestamps are strings.
        Assert.Equal(JsonValueKind.Number, row.GetProperty("severityNumber").ValueKind);

        // The string sent back as an old time-only cursor is the exact value; so is the one inside an opaque cursor.
        await client.GetStringAsync($"/api/projects/{Project}/logs?start=0&end={long.MaxValue}&cursor={time.GetString()}");
        Assert.Equal(PastDoublePrecision, app.Store.LastLogQuery!.Before!.Value.TimeUnixNano);
        var full = await client.GetFromJsonAsync<LogPageView>($"/api/projects/{Project}/logs?start=0&end={long.MaxValue}&limit=1");
        await client.GetStringAsync($"/api/projects/{Project}/logs?start=0&end={long.MaxValue}&cursor={full!.NextCursor}");
        Assert.Equal(new LogKey(PastDoublePrecision, log.Id), app.Store.LastLogQuery!.Before);

        // A typed .NET client reads the string straight back into the long.
        var typed = await client.GetFromJsonAsync<LogPageView>($"/api/projects/{Project}/logs?start=0&end=1");
        Assert.Equal(PastDoublePrecision, Assert.Single(typed!.Logs).TimeUnixNano);
    }

    [Fact]
    public async Task Span_timestamps_are_strings_and_durations_stay_numbers()
    {
        using var app = new ApiFactory();
        app.Store.Traces["t-1"] = new TraceView(
            [Span("t-1", "s-1", "GET /a", PastDoublePrecision, PastDoublePrecision + 1500, 0)], []);
        using var client = app.CreateAuthedClient();

        using var doc = JsonDocument.Parse(await client.GetStringAsync($"/api/projects/{Project}/traces/t-1"));
        var span = doc.RootElement.GetProperty("spans")[0];

        Assert.Equal("1796822528155327100", span.GetProperty("startUnixNano").GetString());
        Assert.Equal("1796822528155328600", span.GetProperty("endUnixNano").GetString());
        Assert.Equal(1500, span.GetProperty("durationNano").GetInt64());
    }

    [Fact]
    public void Unix_nano_fields_read_either_shape_and_write_a_string()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        UnixNanoJson.Apply(options);

        Assert.Equal("""{"atUnixNano":"1796822528155327100","maybeUnixNano":null,"durationNano":7}""",
            JsonSerializer.Serialize(new NanoProbe(PastDoublePrecision, null, 7), options));
        Assert.Equal(new NanoProbe(PastDoublePrecision, 5, 7),
            JsonSerializer.Deserialize<NanoProbe>("""{"atUnixNano":1796822528155327100,"maybeUnixNano":"5","durationNano":7}""", options));
    }

    public sealed record NanoProbe(long AtUnixNano, long? MaybeUnixNano, long DurationNano);

    [Theory]
    [InlineData("/logs?start=0&end=1&cursor=not-a-cursor")]
    [InlineData("/logs/tail?cursor=not-a-cursor")]
    // The old tail cursor was an event time, which received order cannot honour.
    [InlineData("/logs/tail?cursor=1796822528155327100")]
    public async Task A_log_cursor_the_endpoint_did_not_hand_out_is_refused(string path)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}{path}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("cursor", out _));
        Assert.Null(app.Store.LastLogQuery);
        Assert.Null(app.Store.LastTailQuery);
    }

    [Fact]
    public async Task A_page_cursor_and_a_tail_cursor_are_not_interchangeable()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();
        var page = LogCursors.Page(new LogKey(5, Guid.NewGuid()));
        var tail = LogCursors.Tail(new LogReceipt(5, Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/projects/{Project}/logs/tail?cursor={page}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/projects/{Project}/logs?start=0&end=1&cursor={tail}")).StatusCode);
    }

    [Fact]
    public async Task Session_list_returns_the_project_sessions()
    {
        using var app = new ApiFactory();
        var now = DateTimeOffset.UtcNow;
        await app.Replays.UpsertAsync(new ReplaySession
        {
            Id = Guid.NewGuid(), SessionId = "s-1", ProjectId = Project, StartedAtUtc = now, LastEventAtUtc = now,
            EventCount = 4, PayloadBytes = 80, StartUrl = "/home",
        });
        await app.Replays.UpsertAsync(new ReplaySession { Id = Guid.NewGuid(), SessionId = "other", ProjectId = Guid.NewGuid() });
        using var client = app.CreateAuthedClient();

        var list = await client.GetFromJsonAsync<List<ReplaySessionSummary>>($"/api/projects/{Project}/sessions");

        var row = Assert.Single(list!);
        Assert.Equal("s-1", row.SessionId);
        Assert.Equal(4, row.EventCount);
        Assert.Equal("/home", row.StartUrl);
    }

    [Fact]
    public async Task Session_events_merge_every_chunk_into_one_array_in_order()
    {
        using var app = new ApiFactory();
        app.Blobs.Seed(Project, StoredSession, """[{"n":1}]""", """[{"n":2},{"n":3}]""");
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/sessions/{StoredSession}/events");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal([1, 2, 3], doc.RootElement.EnumerateArray().Select(e => e.GetProperty("n").GetInt32()));
    }

    [Fact]
    public async Task Session_events_for_a_session_with_nothing_stored_is_not_found()
    {
        // TOBS-146: was an empty array, which the player drew as a session with no events.
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/sessions/{Guid.NewGuid()}/events");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Alerts_lists_the_built_in_rules_with_no_history()
    {
        using var app = new ApiFactory(role: Role.Viewer);
        using var client = app.CreateAuthedClient();

        var alerts = await client.GetFromJsonAsync<AlertsView>($"/api/projects/{Project}/alerts");

        Assert.Equal(["new-issue", "regressed-issue"], alerts!.Rules.Select(r => r.Id));
        Assert.All(alerts.Rules, r => Assert.True(r.Enabled));
        Assert.Empty(alerts.History);
    }

    private static AlertEventView Fired(long id, Guid issue, DateTimeOffset at, string kind = "NewIssue") =>
        new(id, kind, issue, 42, "Boom", "TimeoutException", at, Service, "api", 3, "1.4.2", 7,
            [new AlertDeliveryView("smtp", "sent", null), new AlertDeliveryView("slack", "failed", "502")]);

    [Fact]
    public async Task Alerts_returns_the_recorded_history_and_the_next_cursor()
    {
        using var app = new ApiFactory(role: Role.Viewer);
        var issue = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        app.AlertHistory.History.AddRange([Fired(2, issue, at.AddMinutes(1)), Fired(1, issue, at)]);
        app.AlertHistory.NextCursor = "123.1";
        using var client = app.CreateAuthedClient();

        var alerts = await client.GetFromJsonAsync<AlertsView>($"/api/projects/{Project}/alerts");

        Assert.Equal([2L, 1L], alerts!.History.Select(h => h.Id));
        Assert.Equal("123.1", alerts.NextCursor);
        var first = alerts.History[0];
        Assert.Equal(("api", "1.4.2", 42L), (first.ServiceName, first.Version, first.IssueShortId!.Value));
        Assert.Equal(["sent", "failed"], first.Deliveries.Select(d => d.Outcome));
        Assert.Equal((Project, AlertHistoryViews.DefaultLimit, (string?)null, (DateTimeOffset?)null), app.AlertHistory.LastPage!.Value);
    }

    [Fact]
    public async Task Alerts_passes_the_paging_through_and_caps_the_limit()
    {
        using var app = new ApiFactory(role: Role.Viewer);
        using var client = app.CreateAuthedClient();

        await client.GetFromJsonAsync<AlertsView>(
            $"/api/projects/{Project}/alerts?limit=5000&cursor=1765274400000000.9&before=2026-12-09T10:00:00Z");
        Assert.Equal((Project, 200, "1765274400000000.9", new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero)),
            app.AlertHistory.LastPage!.Value);

        await client.GetFromJsonAsync<AlertsView>($"/api/projects/{Project}/alerts?limit=1");
        Assert.Equal(1, app.AlertHistory.LastPage!.Value.Limit);
    }

    [Fact]
    public async Task Alerts_refuses_a_cursor_it_did_not_hand_out()
    {
        using var app = new ApiFactory(role: Role.Viewer);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/alerts?cursor=not-a-cursor");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(app.AlertHistory.LastPage);
    }

    [Fact]
    public async Task Last_alert_is_the_issues_newest_or_null()
    {
        using var app = new ApiFactory(role: Role.Viewer);
        var issue = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        app.AlertHistory.History.AddRange([Fired(1, issue, at), Fired(2, issue, at.AddHours(1), "RegressedIssue")]);
        using var client = app.CreateAuthedClient();

        var last = await client.GetFromJsonAsync<IssueLastAlertView>($"/api/projects/{Project}/issues/{issue}/last-alert");
        var none = await client.GetFromJsonAsync<IssueLastAlertView>($"/api/projects/{Project}/issues/{Guid.NewGuid()}/last-alert");

        Assert.Equal((issue, 2L, "RegressedIssue"), (last!.IssueId, last.Latest!.Id, last.Latest.Kind));
        Assert.Null(none!.Latest);
    }

    [Theory]
    [InlineData("/alerts")]
    [InlineData("/issues/00000000-0000-0000-0000-000000000001/last-alert")]
    public async Task Alert_history_is_closed_without_view_errors(string path)
    {
        using var app = new ApiFactory(role: (Role)99);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}{path}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(app.AlertHistory.LastPage);
    }

    [Fact]
    public async Task Me_reports_the_role_and_its_capabilities_sorted()
    {
        using var app = new ApiFactory(role: Role.Viewer);
        using var client = app.CreateAuthedClient("viewer-1");

        var me = await client.GetFromJsonAsync<MeResponse>("/api/me");

        Assert.Equal("viewer-1@test.local", me!.Email);
        Assert.Equal("Viewer", me.Role);
        Assert.Equal(["ViewErrors", "ViewLogs", "ViewReplay", "ViewTraces"], me.Capabilities);
    }

    public static TheoryData<string> ReadPaths => new()
    {
        "/latency?start=0&end=1",
        "/series?start=0&end=1",
        "/issues/series?start=0&end=1",
        "/issues/sessions?start=0&end=1",
        "/operations?start=0&end=1&limit=1",
        "/operations/series?start=0&end=1&limit=1",
        "/metrics?start=0&end=1",
        "/metrics/series?start=0&end=1&name=up",
        "/traces/t-1",
        "/sessions",
        $"/sessions/{StoredSession}/events",
        "/issues",
        "/logs?start=0&end=1",
        "/logs/tail",
        "/alerts",
        "/traces/t-1/correlation",
        "/sessions/s-1/correlation",
    };

    [Theory]
    [MemberData(nameof(ReadPaths))]
    public async Task Every_read_is_open_to_a_viewer(string path)
    {
        using var app = new ApiFactory(role: Role.Viewer);
        // A trace and a session that exist: an empty one is a 404 (TOBS-146), its correlation walk too (TOBS-153).
        app.Store.Traces["t-1"] = new TraceView([Span("t-1", "s-1", "GET /a", 0, 10, 0)], []);
        app.Blobs.Seed(Project, StoredSession, "[]");
        await app.Replays.UpsertAsync(new ReplaySession { Id = Guid.NewGuid(), SessionId = "s-1", ProjectId = Project, EventCount = 1 });
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}{path}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ReadPaths))]
    [InlineData("/issues/00000000-0000-0000-0000-000000000001")]
    [InlineData("/issues/by-fingerprint?fingerprint=x")]
    [InlineData("/issues/counts")]
    [InlineData("/issues/00000000-0000-0000-0000-000000000001/correlation")]
    [InlineData("/issues/00000000-0000-0000-0000-000000000001/stacktrace")]
    public async Task A_role_this_build_does_not_know_grants_nothing(string path)
    {
        // An admitted identity whose stored role is outside the built-in set (a newer build's role, a bad row)
        // resolves to no capabilities, so every capability-checked read fails closed with 403.
        using var app = new ApiFactory(role: (Role)99);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}{path}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(app.Store.LastSpanQuery);
        Assert.Null(app.Store.LastLogQuery);
        Assert.Null(app.Issues.LastList);
    }

    [Theory]
    [InlineData("/latency?start=0&end=1")]
    [InlineData("/logs?start=0&end=1")]
    [InlineData("/issues")]
    [InlineData("/sessions")]
    public async Task Every_read_is_closed_to_an_identity_off_the_admission_list(string path)
    {
        using var app = new ApiFactory(allowlisted: false);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}{path}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(app.Store.LastSpanQuery);
        Assert.Null(app.Store.LastLogQuery);
    }

    internal static IngestedSpan Span(string traceId, string spanId, string name, long start, long end, int status,
        Guid? service = null) => new()
        {
            Id = Guid.NewGuid(), ProjectId = Project, ServiceId = service ?? Service, TraceId = traceId, SpanId = spanId,
            Name = name, StartUnixNano = start, EndUnixNano = end, DurationNano = end - start, StatusCode = status,
            ReceiptId = Guid.NewGuid().ToString(),
        };

    internal static IngestedLog Log(string? traceId, int severity, string? body) => new()
    {
        Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Service, TraceId = traceId, SeverityNumber = severity,
        Body = body, ReceiptId = Guid.NewGuid().ToString(),
    };
}
