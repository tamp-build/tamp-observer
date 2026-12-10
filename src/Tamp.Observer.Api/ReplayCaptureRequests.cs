using System.Globalization;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>
/// How long a recording request stays open (TOBS-230), read once at startup like the other API settings:
/// <c>OBSERVER_REPLAY_TRIGGER_TTL_MINUTES</c> (1 to 10080, default 60). A missing or invalid value falls back to the
/// default, so a typo never fails startup. A browser asks every few seconds while it is open (ADR 0011 section 3), and
/// a backgrounded tab about once a minute, so an hour reaches a user who steps away and comes back without leaving a
/// session that never asks flagged for long.
/// </summary>
public sealed record ReplayCaptureTriggerSettings(TimeSpan Lifetime)
{
    public const string LifetimeKey = "OBSERVER_REPLAY_TRIGGER_TTL_MINUTES";
    public const int DefaultMinutes = 60;
    public const int MaxMinutes = 7 * 24 * 60;

    public static ReplayCaptureTriggerSettings Default { get; } = new(TimeSpan.FromMinutes(DefaultMinutes));

    /// <summary>Read the setting through <paramref name="read"/> (the API's configuration, which carries the environment
    /// variables and lets a test host set it).</summary>
    public static ReplayCaptureTriggerSettings From(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var minutes = int.TryParse(read(LifetimeKey)?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            && n is >= 1 and <= MaxMinutes
                ? n
                : DefaultMinutes;
        return new(TimeSpan.FromMinutes(minutes));
    }
}

/// <summary>A session's recording request as the operator sees it (TOBS-230). <see cref="State"/> is
/// <c>requested</c> (open, nothing received yet: the browser has not asked, the host has not answered, or the host
/// declined, which the server cannot tell apart because a declined session sends nothing), <c>recording</c> (the
/// first chunk arrived at <see cref="RecordingStartedAtUtc"/>) or <c>expired</c> (closed at
/// <see cref="ExpiresAtUtc"/> with nothing received). <see cref="RequestedBy"/> is the operator's email, or null when
/// a rule flagged the session.</summary>
public sealed record RecordingRequestView(
    string SessionId,
    string State,
    DateTimeOffset RequestedAtUtc,
    string? RequestedBy,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RecordingStartedAtUtc,
    string? Reason);

/// <summary>
/// The operator's manual capture trigger (TOBS-230): ask for one session to be recorded, and see where each request
/// stands. It writes the same per-session flag the automatic rule will (ADR 0011 section 2; the rule itself waits on
/// ADR 0012's thresholds), with who asked and when.
/// <para>Asking is Editor+ (<see cref="Capability.EditCapturePolicy"/>, the Editor-tier verb, and capture is what it
/// changes); reading is <see cref="Capability.ViewReplay"/>. An unknown project is a 404 (the /api group's project
/// scope, TOBS-146). Asking again is idempotent: a request that is open or already recording is returned unchanged,
/// and only an expired one is renewed, as a new request by the caller.</para>
/// <para>Enforcement (ADR 0002, ADR 0011 section 5): a request is not a loosening. It only makes the server ask; the
/// browser still asks the host, and the front door still refuses every chunk without the host's consent verdict,
/// under enforcing and a locked floor without consulting any override. So the request is the same in every mode, and
/// it cannot make a session transmit without consent.</para>
/// </summary>
public static class ReplayCaptureRequests
{
    /// <summary>The reason a manual request records on its flag.</summary>
    public const string ManualReason = "requested by an operator";

    /// <summary>The request field a malformed session id is refused under.</summary>
    public const string SessionIdField = "sessionId";

    /// <summary>The operator's view of one flag at <paramref name="now"/>.</summary>
    public static RecordingRequestView View(ReplayCaptureTrigger trigger, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        return new(
            trigger.SessionId,
            trigger.StateAt(now).ToString().ToLowerInvariant(),
            trigger.TriggeredAtUtc,
            trigger.RequestedBy,
            trigger.ExpiresAtUtc,
            trigger.RecordingStartedAtUtc,
            trigger.Reason);
    }

    /// <summary>
    /// What a request does given the session's current flag: the flag to write, or null when the current one stands.
    /// No flag, or an expired one: a fresh request by <paramref name="requestedBy"/>, open for
    /// <paramref name="lifetime"/> from <paramref name="now"/> (an expired flag keeps its document id). An open or
    /// recording flag stands unchanged, so a repeated request neither moves its expiry nor changes who asked.
    /// </summary>
    public static ReplayCaptureTrigger? Decide(
        ReplayCaptureTrigger? current, Guid projectId, string sessionId, string? requestedBy, TimeSpan lifetime, DateTimeOffset now)
    {
        if (current is not null && current.StateAt(now) != ReplayCaptureState.Expired)
            return null;
        return new ReplayCaptureTrigger
        {
            Id = current?.Id ?? ReplayCaptureTrigger.IdFor(projectId, sessionId),
            ProjectId = projectId,
            SessionId = sessionId,
            TriggeredAtUtc = now,
            ExpiresAtUtc = now + lifetime,
            RequestedBy = requestedBy,
            Reason = ManualReason,
        };
    }

    /// <summary>A session id as the browser mints it (a UUID, lowercase and hyphenated, as <c>crypto.randomUUID</c> and
    /// the front door's own check produce), or null when <paramref name="raw"/> is not a UUID. The flag is looked up by
    /// the exact string the browser sends, so a pasted id in another form is normalized first.</summary>
    public static string? NormalizeSessionId(string? raw) =>
        Guid.TryParse(raw?.Trim(), out var id) ? id.ToString("D") : null;

    public static RouteGroupBuilder MapReplayCaptureRequests(this RouteGroupBuilder api)
    {
        // Ask for a session to be recorded. 201 with the new request; 200 with the standing one when it is open or
        // already recording (idempotent). A session id that is not a UUID is a 400 keyed `sessionId`.
        api.MapPost("/projects/{projectId:guid}/sessions/{sessionId}/recording", async (
                Guid projectId, string sessionId,
                HttpContext http, IAllowedIdentityStore allow, IReplayCaptureTriggerStore triggers,
                ReplayCaptureTriggerSettings settings, TimeProvider clock, CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.EditCapturePolicy, ct);
                if (denied is not null)
                    return denied;
                if (NormalizeSessionId(sessionId) is not { } id)
                    return ReadQuery.Check().Error(SessionIdField, "sessionId must be a UUID").Problem!;
                var now = clock.GetUtcNow();
                var current = await triggers.FindAsync(projectId, id, ct);
                if (Decide(current, projectId, id, http.User.Email(), settings.Lifetime, now) is not { } next)
                    return Results.Ok(View(current!, now));
                await triggers.SaveAsync(next, ct);
                return Results.Created($"/api/projects/{projectId}/sessions/{id}/recording", View(next, now));
            })
            .WithName("RequestSessionRecording")
            .Produces<RecordingRequestView>()
            .Produces<RecordingRequestView>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status403Forbidden);

        // Where one session's request stands; 404 when nobody asked for it (or retention removed the expired request).
        api.MapGet("/projects/{projectId:guid}/sessions/{sessionId}/recording", async (
                Guid projectId, string sessionId,
                HttpContext http, IAllowedIdentityStore allow, IReplayCaptureTriggerStore triggers, TimeProvider clock,
                CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewReplay, ct);
                if (denied is not null)
                    return denied;
                var trigger = NormalizeSessionId(sessionId) is { } id ? await triggers.FindAsync(projectId, id, ct) : null;
                return trigger is null
                    ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "no recording request")
                    : Results.Ok(View(trigger, clock.GetUtcNow()));
            })
            .WithName("GetSessionRecording")
            .Produces<RecordingRequestView>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status403Forbidden);

        // The project's recording requests, most recent first (at most `limit`, default 100). Expired ones stay listed
        // until the replay retention pass removes them.
        api.MapGet("/projects/{projectId:guid}/recording-requests", async (
                Guid projectId, int? limit,
                HttpContext http, IAllowedIdentityStore allow, IReplayCaptureTriggerStore triggers, TimeProvider clock,
                CancellationToken ct) =>
            {
                var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewReplay, ct);
                if (denied is not null)
                    return denied;
                if (ReadQuery.Check().Between("limit", limit, 1, IReplayCaptureTriggerStore.MaxListLimit).Problem is { } invalid)
                    return invalid;
                var now = clock.GetUtcNow();
                var all = await triggers.ListAsync(projectId, limit ?? 100, ct);
                return Results.Ok(all.Select(t => View(t, now)).ToList());
            })
            .WithName("ListRecordingRequests")
            .Produces<IReadOnlyList<RecordingRequestView>>()
            .ProducesValidationProblem()
            .Produces(StatusCodes.Status403Forbidden);

        return api;
    }
}
