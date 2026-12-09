using System.Net;
using System.Net.Http.Json;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>The issue-list query and the Overview reads at the HTTP boundary (TOBS-32).</summary>
public sealed class IssueQueryApiTests
{
    private static readonly Guid Project = Guid.NewGuid();

    private static HttpClient Client(ApiFactory app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "user-123");
        return client;
    }

    [Fact]
    public async Task Text_query_status_and_sort_reach_the_store()
    {
        var issues = new FakeIssueStore();
        using var app = new ApiFactory(issues: issues);
        using var client = Client(app);

        var response = await client.GetAsync($"/api/projects/{Project}/issues?q=is:open%20timeout&status=Resolved&sort=events&limit=25");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var f = issues.LastFilter!;
        Assert.Equal(Project, f.ProjectId);
        Assert.Equal([IssueStatus.Unresolved, IssueStatus.Regressed], f.Statuses);
        Assert.Equal(["timeout"], f.Text);
        Assert.Equal(IssueSort.Events, f.Sort);
        Assert.Equal(25, f.Limit);
    }

    [Fact]
    public async Task Plain_list_keeps_the_status_parameter()
    {
        var issues = new FakeIssueStore();
        using var app = new ApiFactory(issues: issues);
        using var client = Client(app);

        var list = await client.GetFromJsonAsync<List<Issue>>($"/api/projects/{Project}/issues?status=regressed");

        Assert.Empty(list!);
        Assert.Equal([IssueStatus.Regressed], issues.LastFilter!.Statuses);
        Assert.Equal(IssueSort.LastSeen, issues.LastFilter.Sort);
    }

    [Fact]
    public async Task Malformed_query_is_a_bad_request()
    {
        using var app = new ApiFactory();
        using var client = Client(app);

        var response = await client.GetAsync($"/api/projects/{Project}/issues?q=is:fixed");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("is:fixed", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unknown_sort_is_a_bad_request()
    {
        using var app = new ApiFactory();
        using var client = Client(app);

        var response = await client.GetAsync($"/api/projects/{Project}/issues?sort=sideways");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Setting_status_to_regressed_is_refused_and_leaves_the_issue_unchanged()
    {
        using var app = new ApiFactory();
        var issue = new Issue { Id = Guid.NewGuid(), ProjectId = Project, Fingerprint = "fp", Title = "t", Status = IssueStatus.Resolved };
        app.Issues.Issues.Add(issue);
        using var client = Client(app);

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{issue.Id}/status", new IssueStatusRequest("Regressed", null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("evaluator", await response.Content.ReadAsStringAsync());
        Assert.Equal(IssueStatus.Resolved, issue.Status);
    }

    [Fact]
    public async Task Setting_status_to_a_user_settable_value_still_works()
    {
        using var app = new ApiFactory();
        var issue = new Issue { Id = Guid.NewGuid(), ProjectId = Project, Fingerprint = "fp", Title = "t" };
        app.Issues.Issues.Add(issue);
        using var client = Client(app);

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{issue.Id}/status", new IssueStatusRequest("resolved", null));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(IssueStatus.Resolved, issue.Status);
    }

    [Fact]
    public async Task Counts_report_each_status_and_the_total_in_the_same_shape()
    {
        using var app = new ApiFactory();
        foreach (var s in new[] { IssueStatus.Unresolved, IssueStatus.Unresolved, IssueStatus.Regressed, IssueStatus.Resolved, IssueStatus.Ignored })
            app.Issues.Issues.Add(new Issue { Id = Guid.NewGuid(), ProjectId = Project, Fingerprint = Guid.NewGuid().ToString(), Title = "t", Status = s });
        app.Issues.Issues.Add(new Issue { Id = Guid.NewGuid(), ProjectId = Guid.NewGuid(), Fingerprint = "other", Title = "t" });
        using var client = Client(app);

        var counts = await client.GetFromJsonAsync<IssueCounts>($"/api/projects/{Project}/issues/counts");

        Assert.Equal(new IssueCounts(2, 1, 1, 1, 5), counts);
    }

    [Fact]
    public async Task Operation_top_issues_is_empty_from_an_empty_store()
    {
        using var app = new ApiFactory();
        using var client = Client(app);

        var rows = await client.GetFromJsonAsync<List<OperationTopIssue>>($"/api/projects/{Project}/operations/issues?start=0&end=1000");

        Assert.Empty(rows!);
    }

    [Fact]
    public async Task Overview_reads_require_authentication()
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/api/projects/{Project}/operations/issues?start=0&end=1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/api/projects/{Project}/releases")).StatusCode);
    }

    [Fact]
    public async Task Overview_reads_refuse_a_caller_who_is_not_admitted()
    {
        using var app = new ApiFactory(allowlisted: false);
        using var client = Client(app);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/projects/{Project}/operations/issues?start=0&end=1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/projects/{Project}/releases")).StatusCode);
    }
}
