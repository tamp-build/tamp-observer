using System.Net;
using System.Net.Http.Json;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The Issues surface (ADR 0015) and the correlation walk (ADR 0014) over the real pipeline with in-memory stores:
/// list filtering, lookups and their 404s, the walk from each anchor (issue, trace, session), the stack-trace
/// panel, and triage, which is the one mutation gated to Editor and above.
/// </summary>
public sealed class IssueEndpointTests
{
    private static readonly Guid Project = Guid.NewGuid();

    private static Issue NewIssue(string fingerprint, string title = "Boom", string? errorType = "System.InvalidOperationException",
        IssueStatus status = IssueStatus.Unresolved) => new()
        {
            Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Guid.NewGuid(), Fingerprint = fingerprint, Title = title,
            ErrorType = errorType, Status = status, LastSeenVersionSequence = 7,
        };

    [Theory]
    [InlineData("resolved", IssueStatus.Resolved)]
    [InlineData("REGRESSED", IssueStatus.Regressed)]
    [InlineData("", null)]
    public async Task Issue_list_parses_status_case_insensitively_and_treats_an_empty_one_as_omitted(string status, IssueStatus? expected)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/issues?status={status}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // The list endpoint answers through the issue query (TOBS-32); the tab's status becomes the filter's status.
        var filter = app.Issues.LastFilter!;
        Assert.Equal(expected, filter.Statuses is { } statuses ? Assert.Single(statuses) : null);
        Assert.Equal(100, filter.Limit);
    }

    [Fact]
    public async Task Issue_list_returns_the_filtered_issues()
    {
        using var app = new ApiFactory();
        app.Issues.Issues.Add(NewIssue("a"));
        app.Issues.Issues.Add(NewIssue("b", status: IssueStatus.Ignored));
        using var client = app.CreateAuthedClient();

        var list = await client.GetFromJsonAsync<List<Issue>>($"/api/projects/{Project}/issues?status=ignored&limit=5");

        Assert.Equal("b", Assert.Single(list!).Fingerprint);
        Assert.Equal(5, app.Issues.LastFilter!.Limit);
    }

    [Fact]
    public async Task Get_issue_returns_it_or_404()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp");
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var found = await client.GetFromJsonAsync<Issue>($"/api/projects/{Project}/issues/{issue.Id}");
        var missing = await client.GetAsync($"/api/projects/{Project}/issues/{Guid.NewGuid()}");

        Assert.Equal(issue.Id, found!.Id);
        Assert.Equal("fp", found.Fingerprint);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Theory]
    [InlineData("ISS-1042")]
    [InlineData("iss-1042")]
    [InlineData("ISS-01042")]
    public async Task Get_issue_resolves_a_short_id_within_the_project(string key)
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp");
        issue.ShortId = 1042;
        var other = NewIssue("other");
        other.ShortId = 7;
        app.Issues.Issues.Add(issue);
        app.Issues.Issues.Add(other);
        using var client = app.CreateAuthedClient();

        var found = await client.GetFromJsonAsync<Issue>($"/api/projects/{Project}/issues/{key}");

        Assert.Equal(issue.Id, found!.Id);
        Assert.Equal(1042, found.ShortId);
    }

    [Theory]
    [InlineData("ISS-9")]       // no such number
    [InlineData("1042")]        // a bare number is not an Issue address
    [InlineData("ISS-")]
    [InlineData("ISS-0")]
    [InlineData("not-an-issue")]
    public async Task Get_issue_is_404_for_an_unknown_or_malformed_short_id(string key)
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp");
        issue.ShortId = 1042;
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/issues/{key}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_issue_by_short_id_does_not_reach_another_project()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp");
        issue.ShortId = 1042;
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Guid.NewGuid()}/issues/ISS-1042");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Issue_list_query_with_a_short_id_finds_it_whatever_the_tab()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp", status: IssueStatus.Resolved);
        issue.ShortId = 1042;
        app.Issues.Issues.Add(issue);
        app.Issues.Issues.Add(NewIssue("other", status: IssueStatus.Resolved));
        using var client = app.CreateAuthedClient();

        // On the Unresolved tab, ISS-1042 still finds the resolved Issue: the number is the more specific statement.
        var list = await client.GetFromJsonAsync<List<Issue>>($"/api/projects/{Project}/issues?status=unresolved&q=ISS-1042");

        Assert.Equal(issue.Id, Assert.Single(list!).Id);
        Assert.Equal([1042L], app.Issues.LastFilter!.ShortIds);
        Assert.Null(app.Issues.LastFilter.Statuses);
    }

    [Fact]
    public async Task Issue_list_refuses_a_malformed_id_term()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/issues?q=id:abc");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("id:abc", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Issue_by_fingerprint_resolves_a_known_fingerprint()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("abc+/=");
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var found = await client.GetFromJsonAsync<Issue>(
            $"/api/projects/{Project}/issues/by-fingerprint?fingerprint={Uri.EscapeDataString("abc+/=")}");

        Assert.Equal(issue.Id, found!.Id);
    }

    [Theory]
    [InlineData("?fingerprint=%20%20")]
    [InlineData("")]
    public async Task Issue_by_fingerprint_refuses_a_blank_or_missing_fingerprint(string query)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/issues/by-fingerprint{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Issue_correlation_is_404_for_an_unknown_issue()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/issues/{Guid.NewGuid()}/correlation");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Issue_correlation_walks_to_the_trace_its_logs_and_the_session()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp-walk");
        app.Issues.Issues.Add(issue);
        var svcA = Guid.NewGuid();
        var svcB = Guid.NewGuid();
        app.Store.OccurrencesByFingerprint["fp-walk"] =
            new IssueOccurrence("span", 1_000, "t-1", "s-2", "sess-1", svcA, "fp-walk");
        app.Store.Traces["t-1"] = new TraceView(
            [
                ReadEndpointTests.Span("t-1", "s-2", "child", 150, 400, 2, svcB),
                ReadEndpointTests.Span("t-1", "s-1", "GET /checkout", 100, 500, 0, svcA),
            ],
            [
                ReadEndpointTests.Log("t-1", 9, "info line"),
                ReadEndpointTests.Log("t-1", 13, "warn line"),
                ReadEndpointTests.Log("t-1", 17, "error line"),
            ]);
        await app.Replays.UpsertAsync(new ReplaySession
        {
            Id = Guid.NewGuid(), SessionId = "sess-1", ProjectId = Project, EventCount = 12,
        });
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/issues/{issue.Id}/correlation");

        Assert.Equal(issue.Id, view!.IssueId);
        Assert.Equal("System.InvalidOperationException", view.ErrorType);
        Assert.Equal(1_000, view.AtUnixNano);
        Assert.Equal("t-1", view.TraceId);
        Assert.Equal("s-2", view.SpanId);
        Assert.Equal(new TraceSummary("GET /checkout", 400, 2, 2, 1), view.Trace);
        Assert.Equal(new LogsOnTrace(3, 1, 1, "error line"), view.Logs);
        Assert.Equal(new ReplayLink("sess-1", true, 12), view.Replay);
    }

    [Fact]
    public async Task Issue_correlation_without_an_occurrence_still_names_the_issue()
    {
        // No stored occurrence: the error type falls back to the title and every leg of the walk is absent.
        using var app = new ApiFactory();
        var issue = NewIssue("fp-none", title: "Something broke", errorType: null);
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/issues/{issue.Id}/correlation");

        Assert.Equal(issue.Id, view!.IssueId);
        Assert.Equal("Something broke", view.ErrorType);
        Assert.Null(view.TraceId);
        Assert.Null(view.Trace);
        Assert.Null(view.Logs);
        Assert.Null(view.Replay);
    }

    [Fact]
    public async Task Trace_correlation_resolves_back_to_the_issue_through_the_fingerprint()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp-trace");
        app.Issues.Issues.Add(issue);
        app.Store.OccurrencesByTrace["t-7"] = new IssueOccurrence("log", 9, "t-7", null, null, Guid.Empty, "fp-trace");
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/traces/t-7/correlation");

        Assert.Equal(issue.Id, view!.IssueId);
        Assert.Equal(issue.ErrorType, view.ErrorType);
        Assert.Equal("t-7", view.TraceId);
        Assert.Null(view.Replay);
    }

    [Fact]
    public async Task Trace_correlation_with_an_unknown_fingerprint_has_no_issue()
    {
        using var app = new ApiFactory();
        app.Store.OccurrencesByTrace["t-8"] = new IssueOccurrence("span", 9, "t-8", "s", null, Guid.Empty, "fp-orphan");
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/traces/t-8/correlation");

        Assert.Null(view!.IssueId);
        Assert.Null(view.ErrorType);
        Assert.Equal("t-8", view.TraceId);
    }

    [Fact]
    public async Task Trace_correlation_without_an_occurrence_anchors_on_the_trace_with_no_error()
    {
        // TOBS-147: a trace with no error still walks to itself, and says there is no error to show. It has to be
        // stored: one with nothing under it is a 404 (TOBS-153).
        using var app = new ApiFactory();
        app.Store.Traces["quiet"] = new TraceView([], [ReadEndpointTests.Log("quiet", 9, "a log")]);
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/traces/quiet/correlation");

        Assert.Equal(new CorrelationView(null, null, null, "quiet", null, null, null, new LogsOnTrace(1, 0, 0, "a log"), null, null, HasError: false), view);
    }

    [Fact]
    public async Task Session_correlation_anchors_on_the_session_even_without_an_error()
    {
        using var app = new ApiFactory();
        await app.Replays.UpsertAsync(new ReplaySession { Id = Guid.NewGuid(), SessionId = "sess-9", ProjectId = Project, EventCount = 3 });
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/sessions/sess-9/correlation");

        Assert.Null(view!.IssueId);
        Assert.Equal("sess-9", view.SessionId);
        Assert.Equal(new ReplayLink("sess-9", true, 3), view.Replay);
        // TOBS-147: no error occurrence, so no error step and no error time.
        Assert.False(view.HasError);
        Assert.Null(view.AtUnixNano);
    }

    [Fact]
    public async Task Session_correlation_links_the_session_error_to_its_issue()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp-sess");
        app.Issues.Issues.Add(issue);
        app.Store.OccurrencesBySession["sess-2"] = new IssueOccurrence("log", 5, null, null, "sess-2", Guid.Empty, "fp-sess");
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/sessions/sess-2/correlation");

        Assert.Equal(issue.Id, view!.IssueId);
        Assert.Equal(new ReplayLink("sess-2", false, 0), view.Replay);
        Assert.True(view.HasError);
    }

    /// <summary>TOBS-98: the walk from every anchor carries the Issue's short number, so the Error card shows and
    /// links ISS-n; an Issue with no number yet carries null and the card keeps linking by id.</summary>
    [Fact]
    public async Task Correlation_from_every_anchor_carries_the_issue_short_id()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp-key");
        issue.ShortId = 1042;
        app.Issues.Issues.Add(issue);
        var occ = new IssueOccurrence("span", 5, "t-key", "s-1", "sess-key", Guid.Empty, "fp-key");
        app.Store.OccurrencesByFingerprint["fp-key"] = occ;
        app.Store.OccurrencesByTrace["t-key"] = occ;
        app.Store.OccurrencesBySession["sess-key"] = occ;
        using var client = app.CreateAuthedClient();

        foreach (var anchor in new[] { $"issues/{issue.Id}", "traces/t-key", "sessions/sess-key" })
        {
            var view = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/{anchor}/correlation");
            Assert.Equal(issue.Id, view!.IssueId);
            Assert.Equal(1042, view.IssueShortId);
        }
    }

    [Fact]
    public async Task Correlation_to_an_unnumbered_issue_has_no_short_id()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp-old");
        app.Issues.Issues.Add(issue);
        app.Store.OccurrencesByTrace["t-old"] = new IssueOccurrence("span", 5, "t-old", "s-1", null, Guid.Empty, "fp-old");
        using var client = app.CreateAuthedClient();

        var byTrace = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/traces/t-old/correlation");
        var byIssue = await client.GetFromJsonAsync<CorrelationView>($"/api/projects/{Project}/issues/{issue.Id}/correlation");

        Assert.Equal(issue.Id, byTrace!.IssueId);
        Assert.Null(byTrace.IssueShortId);
        Assert.Equal(issue.Id, byIssue!.IssueId);
        Assert.Null(byIssue.IssueShortId);
    }

    [Fact]
    public async Task Stacktrace_is_404_for_an_unknown_issue()
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.GetAsync($"/api/projects/{Project}/issues/{Guid.NewGuid()}/stacktrace");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Stacktrace_parses_the_latest_exception_into_frames()
    {
        // The endpoint resolves the issue's release from Marten before building the view (TOBS-27), which this
        // database-free host cannot serve, so the view is built directly; the endpoint itself is covered by the
        // integration lane.
        const string raw = "System.InvalidOperationException: nope\n" +
                           "   at Shop.Checkout.Pay() in /src/Shop/Checkout.cs:line 42\n" +
                           "   at System.Threading.Tasks.Task.Run()";
        var view = await StackTraceSymbolication.BuildAsync(
            "System.InvalidOperationException", "nope", raw, release: null, NoMaps());

        Assert.Equal("System.InvalidOperationException", view!.ErrorType);
        Assert.Equal("nope", view.Message);
        Assert.False(view.Symbolicated);
        Assert.Equal("raw", view.Source);
        Assert.Equal(raw, view.Raw);
        Assert.Equal(2, view.Frames.Count);
        Assert.Equal("Shop.Checkout.Pay()", view.Frames[0].Function);
        Assert.Equal(42, view.Frames[0].Line);
        Assert.True(view.Frames[0].InApp);
        Assert.False(view.Frames[1].InApp);
    }

    [Fact]
    public async Task Stacktrace_parses_a_browser_error_stack()
    {
        // A client error carries a JS Error.stack: named and anonymous frames, with URLs shortened to the file.
        const string raw = "TypeError: x is undefined\n" +
                           "    at handleClick (https://app.example.test/assets/app.js:12:34)\n" +
                           "    at https://app.example.test/node_modules/lib/index.js:1:2";
        var view = await StackTraceSymbolication.BuildAsync("TypeError", "x is undefined", raw, release: null, NoMaps());

        Assert.Equal("TypeError", view!.ErrorType);
        Assert.Equal(
            new (string, string?, int?)[] { ("handleClick", "app.js", 12), ("(anonymous)", "index.js", 1) },
            view.Frames.Select(f => (f.Function, f.File, f.Line)));
        Assert.True(view.Frames[0].InApp);
    }

    private static Tamp.Observer.Symbolication.SourceMapSymbolicator NoMaps() => new(new InMemorySymbolArtifactStore());

    [Fact]
    public async Task Stacktrace_without_a_captured_exception_falls_back_to_the_issue()
    {
        using var app = new ApiFactory();
        var issue = NewIssue("fp-bare", title: "Bare title", errorType: "Err");
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var view = await client.GetFromJsonAsync<StackTraceView>($"/api/projects/{Project}/issues/{issue.Id}/stacktrace");

        Assert.Equal("Err", view!.ErrorType);
        Assert.Equal("Bare title", view.Message);
        Assert.Null(view.Source);
        Assert.Null(view.Raw);
        Assert.Empty(view.Frames);
    }

    [Fact]
    public async Task Triage_is_forbidden_to_a_viewer_and_changes_nothing()
    {
        using var app = new ApiFactory(role: Role.Viewer);
        var issue = NewIssue("fp-t");
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{issue.Id}/status", new IssueStatusRequest("resolved", null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(IssueStatus.Unresolved, issue.Status);
    }

    [Theory]
    [InlineData(Role.Editor)]
    [InlineData(Role.Admin)]
    public async Task Triage_by_an_editor_or_above_sets_the_status(Role role)
    {
        using var app = new ApiFactory(role: role);
        var issue = NewIssue("fp-t");
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{issue.Id}/status", new IssueStatusRequest("Resolved", 9));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(IssueStatus.Resolved, issue.Status);
        Assert.Equal(9, issue.ResolvedInVersionSequence);
    }

    [Fact]
    public async Task Triage_with_an_unknown_status_is_a_bad_request()
    {
        using var app = new ApiFactory(role: Role.Editor);
        var issue = NewIssue("fp-t");
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{issue.Id}/status", new IssueStatusRequest("closed", null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(IssueStatus.Unresolved, issue.Status);
    }

    [Fact]
    public async Task Triage_of_an_unknown_issue_is_404()
    {
        using var app = new ApiFactory(role: Role.Editor);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{Guid.NewGuid()}/status", new IssueStatusRequest("ignored", null));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Triage_requires_authentication()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{Guid.NewGuid()}/status", new IssueStatusRequest("ignored", null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
