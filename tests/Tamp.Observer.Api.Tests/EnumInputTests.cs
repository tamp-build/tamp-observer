using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-130: an enum taken from a request is read by name only. Enum.TryParse also reads a number ("7", "-1") or a
/// comma list as a value no name stands for; stored, that value drops out of every view that lists by name. The
/// status write parses exactly as the list's ?status= filter does, and a given role must name a role. Anything else
/// is a 400 validation problem naming the field, and nothing is written.
/// </summary>
public sealed class EnumInputTests
{
    private static readonly Guid Project = Guid.NewGuid();

    private static Issue NewIssue(IssueStatus status = IssueStatus.Unresolved) => new()
    {
        Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Guid.NewGuid(), Fingerprint = "fp-" + Guid.NewGuid(),
        Title = "Boom", Status = status, LastSeenVersionSequence = 7,
    };

    private static async Task<string[]> FieldErrorsAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = doc.RootElement.GetProperty("errors");
        Assert.Equal([field], errors.EnumerateObject().Select(p => p.Name));
        return errors.GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("Resolved,Ignored")]
    [InlineData("closed")]
    [InlineData("")]
    public async Task Setting_a_status_that_names_no_status_is_a_validation_problem_and_writes_nothing(string status)
    {
        using var app = new ApiFactory(role: Role.Editor);
        var issue = NewIssue();
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{issue.Id}/status", new IssueStatusRequest(status, null));

        var errors = await FieldErrorsAsync(response, "status");
        Assert.Equal("status must be one of: unresolved, resolved, ignored", Assert.Single(errors));
        Assert.Equal(IssueStatus.Unresolved, issue.Status);
    }

    [Fact]
    public async Task Setting_regressed_is_a_validation_problem_naming_the_status()
    {
        using var app = new ApiFactory(role: Role.Editor);
        var issue = NewIssue();
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{issue.Id}/status", new IssueStatusRequest("Regressed", null));

        Assert.Contains("evaluator", Assert.Single(await FieldErrorsAsync(response, "status")));
        Assert.Equal(IssueStatus.Unresolved, issue.Status);
    }

    [Theory]
    [InlineData("IGNORED", IssueStatus.Ignored)]
    [InlineData(" resolved ", IssueStatus.Resolved)]
    [InlineData("Unresolved", IssueStatus.Unresolved)]
    public async Task A_status_name_in_any_case_is_set(string status, IssueStatus expected)
    {
        using var app = new ApiFactory(role: Role.Editor);
        var issue = NewIssue(IssueStatus.Regressed);
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{issue.Id}/status", new IssueStatusRequest(status, null));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(expected, issue.Status);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("1")]
    [InlineData("-1")]
    public async Task The_status_list_filter_and_the_status_write_refuse_the_same_numbers(string status)
    {
        using var app = new ApiFactory(role: Role.Editor);
        var issue = NewIssue();
        app.Issues.Issues.Add(issue);
        using var client = app.CreateAuthedClient();

        var read = await client.GetAsync($"/api/projects/{Project}/issues?status={Uri.EscapeDataString(status)}");
        var write = await client.PostAsJsonAsync(
            $"/api/projects/{Project}/issues/{issue.Id}/status", new IssueStatusRequest(status, null));

        await FieldErrorsAsync(read, "status");
        await FieldErrorsAsync(write, "status");
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("2")]
    [InlineData("superuser")]
    [InlineData("Viewer,Admin")]
    public async Task Allowing_a_user_with_a_role_that_names_no_role_is_a_validation_problem_and_admits_nobody(string role)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync("/api/users/allow", new AllowUserRequest("r@example.test", role));
        var users = await client.GetFromJsonAsync<List<UserView>>("/api/users");

        Assert.Equal("role must be one of: viewer, editor, admin", Assert.Single(await FieldErrorsAsync(response, "role")));
        Assert.Empty(users!);
    }

    [Theory]
    [InlineData("ADMIN", "Admin")]
    [InlineData(" editor ", "Editor")]
    [InlineData("viewer", "Viewer")]
    public async Task A_role_name_in_any_case_is_admitted(string role, string expected)
    {
        using var app = new ApiFactory();
        using var client = app.CreateAuthedClient();

        var response = await client.PostAsJsonAsync("/api/users/allow", new AllowUserRequest("r@example.test", role));
        var view = await response.Content.ReadFromJsonAsync<UserView>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, view!.Role);
    }
}
