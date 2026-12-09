using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>An Area of a project's managed vocabulary (ADR 0007).</summary>
public sealed record AreaView(Guid Id, string Name);

/// <summary>An Issue's triage state (TOBS-26): its assignee (an admitted identity's email, or null) and Area tags.
/// An Issue nobody has triaged reads as unassigned with no Areas and no update stamp.</summary>
public sealed record IssueTriageView(
    Guid IssueId, string? AssigneeEmail, IReadOnlyList<AreaView> Areas, DateTimeOffset? UpdatedAtUtc, string? UpdatedBy);

/// <summary>Assign an Issue to an admitted identity by email, or unassign it with a null email.</summary>
public sealed record AssignIssueRequest(string? Email);

/// <summary>Add a name to a project's Area vocabulary.</summary>
public sealed record CreateAreaRequest(string Name);

/// <summary>Someone an Issue can be assigned to: an admitted identity (ADR 0013).</summary>
public sealed record AssigneeView(string Email);

/// <summary>
/// Issue triage and the issue-detail side reads (TOBS-26, design 7.2): assignee, Area tags, the Area vocabulary,
/// the assignable identities, and the per-environment occurrence breakdown. Kept out of Program.cs so the host file
/// only gains one line.
///
/// Mutations are Editor+ (EditCapturePolicy, the Editor-tier verb the status mutation already uses) and are
/// per-Issue and idempotent: assigning the current assignee, adding a tag that is present or removing one that is
/// absent all succeed without writing. A bulk action is therefore a loop of the same call over Issues.
/// </summary>
public static class IssueTriageEndpoints
{
    public static RouteGroupBuilder MapIssueTriage(this RouteGroupBuilder api)
    {
        // Every triaged Issue in the project (untriaged ones are absent): lets a list join assignee + Areas onto
        // its rows with one call. ViewErrors.
        api.MapGet("/projects/{projectId:guid}/issues/triage", async (
                Guid projectId, HttpContext http, IAllowedIdentityStore allow, IIssueTriageStore triage, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
                if (denied is not null)
                    return denied;
                var areas = await AreaNames(triage, projectId, ct);
                var all = await triage.ListAsync(projectId, ct);
                return Results.Ok(all.Select(t => ToView(t.Id, t, areas)).ToList());
            })
            .WithName("ListIssueTriage")
            .Produces<IReadOnlyList<IssueTriageView>>()
            .Produces(StatusCodes.Status403Forbidden);

        api.MapGet("/projects/{projectId:guid}/issues/{issueId:guid}/triage", async (
                Guid projectId, Guid issueId,
                HttpContext http, IAllowedIdentityStore allow, IIssueStore issues, IIssueTriageStore triage, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
                if (denied is not null)
                    return denied;
                if (await issues.GetAsync(projectId, issueId, ct) is null)
                    return Results.NotFound();
                var areas = await AreaNames(triage, projectId, ct);
                return Results.Ok(ToView(issueId, await triage.GetAsync(projectId, issueId, ct), areas));
            })
            .WithName("GetIssueTriage")
            .Produces<IssueTriageView>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status403Forbidden);

        // Assign (email) or unassign (null). The email must belong to an admitted identity: otherwise a 400 validation
        // problem keyed by the request's field, `email` (TOBS-160), so the picker can say what was refused.
        api.MapPut("/projects/{projectId:guid}/issues/{issueId:guid}/assignee", async (
                Guid projectId, Guid issueId, AssignIssueRequest body,
                HttpContext http, IAllowedIdentityStore allow, IIssueTriageStore triage, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.EditCapturePolicy, ct);
                if (denied is not null)
                    return denied;
                var email = string.IsNullOrWhiteSpace(body.Email) ? null : body.Email;
                var result = await triage.AssignAsync(projectId, issueId, email, http.User.Email(), ct);
                return await Respond(result, projectId, issueId, triage, ct);
            })
            .WithName("AssignIssue")
            .Produces<IssueTriageView>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status403Forbidden);

        api.MapPut("/projects/{projectId:guid}/issues/{issueId:guid}/areas/{areaId:guid}", async (
                Guid projectId, Guid issueId, Guid areaId,
                HttpContext http, IAllowedIdentityStore allow, IIssueTriageStore triage, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.EditCapturePolicy, ct);
                if (denied is not null)
                    return denied;
                var result = await triage.AddAreaAsync(projectId, issueId, areaId, http.User.Email(), ct);
                return await Respond(result, projectId, issueId, triage, ct);
            })
            .WithName("TagIssueArea")
            .Produces<IssueTriageView>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status403Forbidden);

        api.MapDelete("/projects/{projectId:guid}/issues/{issueId:guid}/areas/{areaId:guid}", async (
                Guid projectId, Guid issueId, Guid areaId,
                HttpContext http, IAllowedIdentityStore allow, IIssueTriageStore triage, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.EditCapturePolicy, ct);
                if (denied is not null)
                    return denied;
                var result = await triage.RemoveAreaAsync(projectId, issueId, areaId, http.User.Email(), ct);
                return await Respond(result, projectId, issueId, triage, ct);
            })
            .WithName("UntagIssueArea")
            .Produces<IssueTriageView>()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status403Forbidden);

        // The project's Area vocabulary. ViewErrors (it labels issues every viewer sees).
        api.MapGet("/projects/{projectId:guid}/areas", async (
                Guid projectId, HttpContext http, IAllowedIdentityStore allow, IIssueTriageStore triage, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
                if (denied is not null)
                    return denied;
                var areas = await triage.ListAreasAsync(projectId, ct);
                return Results.Ok(areas.Select(a => new AreaView(a.Id, a.Name)).ToList());
            })
            .WithName("ListAreas")
            .Produces<IReadOnlyList<AreaView>>()
            .Produces(StatusCodes.Status403Forbidden);

        // Add to the vocabulary (Editor+). Idempotent by normalized name: an existing name returns its Area. A name that
        // is not a valid Area name is a 400 validation problem keyed `name` (TOBS-160).
        api.MapPost("/projects/{projectId:guid}/areas", async (
                Guid projectId, CreateAreaRequest body,
                HttpContext http, IAllowedIdentityStore allow, IIssueTriageStore triage, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.EditCapturePolicy, ct);
                if (denied is not null)
                    return denied;
                var name = Area.NormalizeName(body.Name);
                if (name is null)
                    return ReadQuery.Check().Error("name", AreaNameRule).Problem!;
                var area = await triage.EnsureAreaAsync(projectId, name, ct);
                return Results.Ok(new AreaView(area.Id, area.Name));
            })
            .WithName("CreateArea")
            .Produces<AreaView>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status403Forbidden);

        // Who an Issue can be assigned to: the admitted identities (ADR 0013). Editor+, the same people who can
        // assign; it is the picker for that mutation, not a user directory.
        api.MapGet("/projects/{projectId:guid}/assignees", async (
                Guid projectId, HttpContext http, IAllowedIdentityStore allow, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.EditCapturePolicy, ct);
                if (denied is not null)
                    return denied;
                var users = await allow.ListAsync(ct);
                return Results.Ok(users.Select(u => u.Email).Distinct().Order(StringComparer.Ordinal)
                    .Select(e => new AssigneeView(e)).ToList());
            })
            .WithName("ListAssignees")
            .Produces<IReadOnlyList<AssigneeView>>()
            .Produces(StatusCodes.Status403Forbidden);

        // Occurrences per environment over the window (the side column's environment breakdown). ViewErrors.
        api.MapGet("/projects/{projectId:guid}/issues/{issueId:guid}/environments", async (
                Guid projectId, Guid issueId, long start, long end,
                HttpContext http, IAllowedIdentityStore allow, IIssueStore issues, IObservabilityStore store, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
                if (denied is not null)
                    return denied;
                if (ReadQuery.Check().Window(start, end).Problem is { } invalid)
                    return invalid;
                var issue = await issues.GetAsync(projectId, issueId, ct);
                if (issue is null)
                    return Results.NotFound();
                var counts = await store.GetIssueEnvironmentCountsAsync(projectId, issue.Fingerprint, new TimeWindow(start, end), ct);
                return Results.Ok(counts);
            })
            .WithName("IssueEnvironments")
            .Produces<IReadOnlyList<EnvironmentCount>>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status403Forbidden);

        return api;
    }

    /// <summary>The view of a (possibly absent) triage document, with Area ids resolved to names. An id with no
    /// Area behind it is dropped rather than shown as a bare id.</summary>
    public static IssueTriageView ToView(Guid issueId, IssueTriage? t, IReadOnlyDictionary<Guid, string> areaNames) =>
        new(
            issueId,
            t?.AssigneeEmail,
            (t?.AreaIds ?? [])
                .Where(areaNames.ContainsKey)
                .Select(id => new AreaView(id, areaNames[id]))
                .OrderBy(a => a.Name, StringComparer.Ordinal)
                .ToList(),
            t?.UpdatedAtUtc,
            t?.UpdatedBy);

    /// <summary>Map a mutation outcome to its HTTP result.</summary>
    private static async Task<IResult> Respond(
        TriageResult result, Guid projectId, Guid issueId, IIssueTriageStore triage, CancellationToken ct) =>
        result.Outcome switch
        {
            TriageOutcome.Ok => Results.Ok(ToView(issueId, result.Triage, await AreaNames(triage, projectId, ct))),
            TriageOutcome.IssueNotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "issue not found"),
            TriageOutcome.UnknownArea => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "area not found"),
            // TriageOutcome.UnknownAssignee, the only outcome left.
            _ => ReadQuery.Check().Error(AssigneeField, UnknownAssignee).Problem!,
        };

    /// <summary>The request field an assignee is named by (<see cref="AssignIssueRequest.Email"/>), and so the key a
    /// refused one is reported under.</summary>
    public const string AssigneeField = "email";

    /// <summary>What a refused assignee is told.</summary>
    public const string UnknownAssignee = "the assignee must be an admitted user";

    /// <summary>What a refused Area name is told.</summary>
    public static readonly string AreaNameRule =
        $"an area name must be 1-{Area.MaxNameLength} characters of letters, digits, '.', '_', '-' or '/'";

    private static async Task<IReadOnlyDictionary<Guid, string>> AreaNames(
        IIssueTriageStore triage, Guid projectId, CancellationToken ct) =>
        (await triage.ListAreasAsync(projectId, ct)).ToDictionary(a => a.Id, a => a.Name);
}
