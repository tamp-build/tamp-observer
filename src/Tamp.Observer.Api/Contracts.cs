using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Marten;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Tamp.Observer.Alerting;
using Tamp.Observer.Connector.AspNetCore;
using Tamp.Observer.Domain;
using Tamp.Observer.Replay.FileBlob;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
using Tamp.Observer.Storage.DuckDb;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api;

/// <summary>Who the caller is and what they can do (ADR 0013): the subject + email the IdP asserted, whether
/// they are admitted, their role, and the capability verbs that drive the UI's gating.</summary>
public sealed record MeResponse(
    string SubjectId, string Email, bool Admitted, string? Role, IReadOnlyList<string> Capabilities);

/// <summary>A project in the switcher.</summary>
public sealed record ProjectSummary(Guid Id, string Key, string Name);

public sealed record ServiceSummary(Guid Id, string ServiceName, string? Namespace);

/// <summary>A discovered Environment for the trace/header env tag (TOBS-28).</summary>
public sealed record EnvironmentSummary(Guid Id, string Name);

/// <summary>A discovered Service version for the trace/header version tag (TOBS-28). Sequence is the server
/// ordering key (ADR 0008); VersionString is the display label. FirstSeenAtUtc is when the collector first saw the
/// version, which the issue detail draws as the deploy marker on its occurrences chart (TOBS-26).</summary>
public sealed record VersionSummary(Guid Id, Guid ServiceId, string VersionString, long Sequence, DateTimeOffset FirstSeenAtUtc);

/// <summary>A page of the logs explorer (TOBS-150), newest first. <see cref="NextCursor"/> is set when the page is full:
/// sent back as <c>cursor</c> it loads the next (older) page. Null when there is nothing older in the window.</summary>
public sealed record LogPageView(IReadOnlyList<IngestedLog> Logs, string? NextCursor);

/// <summary>A live-tail poll (TOBS-150): the logs received since the cursor, oldest received first, and the cursor for
/// the next poll. A poll may repeat rows it served before (see <see cref="LogTail"/>); the client drops them by id.</summary>
public sealed record LogTailView(IReadOnlyList<IngestedLog> Logs, string Cursor);

public sealed record IssueCounts(int Unresolved, int Regressed, int Resolved, int Muted, int Total);

/// <summary>How many distinct sessions hit any Issue over a window (TOBS-140). Null when the storage tier cannot
/// answer, so the UI says nothing rather than "0 sessions".</summary>
public sealed record IssueSessionCount(long? Sessions);

// Correlation walk (ADR 0014): the thread linking an error occurrence to its trace, logs and session. Resolvable
// from any anchor (issue, trace or session), so the same view drives the walk on every surface. Fields are
// nullable because any leg of the thread may be absent (a client error has no server trace; a worker job has no
// session). IssueShortId is the resolved Issue's per-project number (TOBS-65, shown as ISS-1042), null when there is
// no Issue or it has no number yet (TOBS-98). HasError says whether there is an error to show at all (TOBS-147): a
// session or trace with no error occurrence still anchors the walk, and then has no error step.
public sealed record CorrelationView(
    Guid? IssueId, string? ErrorType, long? AtUnixNano, string? TraceId, string? SpanId, string? SessionId,
    TraceSummary? Trace, LogsOnTrace? Logs, ReplayLink? Replay, long? IssueShortId = null, bool HasError = true);

public sealed record TraceSummary(
    string RootOperation, long DurationNano, int SpanCount, int ServiceCount, int ErrorSpanCount);

public sealed record LogsOnTrace(int Total, int ErrorCount, int WarnCount, string? TopMessage);

public sealed record ReplayLink(string SessionId, bool Available, int EventCount);

/// <summary>A row of the session list (TOBS-30): the replay metadata plus how many distinct Issues the session
/// hit. <see cref="IssueCount"/> is null when the read tier cannot answer, so the UI shows "unknown", not 0.
/// <see cref="Attributes"/> is whatever the capture stamped (environment, version, masking, identity mode).</summary>
public sealed record SessionListItem(
    string SessionId, DateTimeOffset StartedAtUtc, DateTimeOffset LastEventAtUtc, int EventCount, long PayloadBytes,
    string? StartUrl, string? UserAgent, IReadOnlyDictionary<string, string> Attributes, int? IssueCount);

/// <summary>A server-side error occurrence correlated to a session by its id (TOBS-30), resolved to its Issue
/// when one exists. Drives the replay timeline's error marks, the overlay pill and the header links.
/// <see cref="IssueShortId"/> is that Issue's per-project number (TOBS-65), null until it has one.</summary>
public sealed record SessionServerError(
    long AtUnixNano, string Source, Guid? IssueId, string? ErrorType, string? TraceId, string? SpanId,
    long? IssueShortId = null);

/// <summary>One session's metadata and its correlated server errors, oldest first (TOBS-30).</summary>
public sealed record SessionDetailView(
    string SessionId, DateTimeOffset StartedAtUtc, DateTimeOffset LastEventAtUtc, int EventCount, int ChunkCount,
    long PayloadBytes, string? StartUrl, string? UserAgent, IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<SessionServerError> ServerErrors);

/// <summary>The instance enforcement posture (ADR 0002).</summary>
public sealed record EnforcementView(string Mode, bool Locked);

/// <summary>A pre-registered identity (ADR 0013).</summary>
public sealed record UserView(string Email, string Role, DateTimeOffset CreatedAtUtc);

/// <summary>Pre-register an email with a role.</summary>
public sealed record AllowUserRequest(string Email, string? Role);

/// <summary>Which storage tiers this instance runs (ADR 0005).</summary>
public sealed record StorageHealth(string WriteStore, string ReadStore, bool ClickHouseConfigured);

/// <summary>Set an issue's status (ADR 0015).</summary>
public sealed record IssueStatusRequest(string Status, long? ResolvedInVersionSequence);

/// <summary>An alert rule (ADR 0016).</summary>
public sealed record AlertRuleView(string Id, string Name, bool Enabled);

/// <summary>What one enabled channel did with a fired alert (TOBS-99). <see cref="Outcome"/> is <c>sent</c>,
/// <c>failed</c>, <c>skipped</c> (policy: a reachback channel refused under enforcement) or <c>not-routed</c> (the
/// routing matrix leaves the channel out); <see cref="Reason"/> says why for anything but sent.</summary>
public sealed record AlertDeliveryView(string Channel, string Outcome, string? Reason);

/// <summary>A fired alert from the alert history (TOBS-99). <see cref="Kind"/> is NewIssue or RegressedIssue.
/// <see cref="IssueShortId"/> is the Issue's per-project number (TOBS-65), null until it has one, so the row links to
/// /issues/ISS-n (TOBS-98). <see cref="ServiceName"/> and <see cref="Version"/> are resolved when the history is read
/// (null once the service or version is gone); <see cref="Count"/> is the Issue's count when the alert fired. An
/// empty <see cref="Deliveries"/> means no channel was enabled.</summary>
public sealed record AlertEventView(
    long Id,
    string Kind,
    Guid IssueId,
    long? IssueShortId,
    string Title,
    string? ErrorType,
    DateTimeOffset AtUtc,
    Guid ServiceId,
    string? ServiceName,
    long VersionSequence,
    string? Version,
    long Count,
    IReadOnlyList<AlertDeliveryView> Deliveries);

/// <summary>Alert rules + recent history for a project, newest first. <see cref="NextCursor"/> fetches the next
/// (older) page; null on the last.</summary>
public sealed record AlertsView(IReadOnlyList<AlertRuleView> Rules, IReadOnlyList<AlertEventView> History, string? NextCursor = null);

/// <summary>The latest alert recorded for one Issue (TOBS-99), or null when none was.</summary>
public sealed record IssueLastAlertView(Guid IssueId, AlertEventView? Latest);

/// <summary>Runtime OIDC settings the SPA fetches at startup (ADR 0014), so the image is deployment-portable.
/// <see cref="ClientReplayPreapproved"/> is the deployment's consent verdict for the SPA's own session replay (ADR 0011
/// section 4, <c>OBSERVER_SELF_REPLAY_CONSENT</c>): without it the SPA records no replay at all.</summary>
public sealed record SpaConfig(
    string OidcAuthority, string OidcAudience, string OidcClientId, string ClientProjectKey, string Environment,
    bool ClientReplayPreapproved = false);

/// <summary>One browser-captured event shipped to <c>/ingest/client</c>. <see cref="ExceptionType"/> is a .NET
/// exception's full type name (the Blazor connector's WebAssembly forwarding) and becomes <c>exception.type</c> on an
/// error-level event, which is what the evaluator groups Issues by (TOBS-104). JavaScript errors send none and group
/// by their normalized message, as before.</summary>
public sealed record ClientEvent(
    string? Kind, string? Level, string Message, string? Url, int? Status, string? Stack, long? AtUnixMs,
    string? ExceptionType = null);

/// <summary>A batch of browser events plus the session context used to correlate them (ADR 0010/0018), and the
/// identity of the app that sent it (TOBS-104): <see cref="ServiceName"/>, <see cref="ServiceVersion"/> and
/// <see cref="DeploymentEnvironment"/> become the batch's <c>service.name</c>, <c>service.version</c> and
/// <c>deployment.environment</c>, but only when the project already has them (see <see cref="ClientIdentityResolver"/>).
/// All three are optional; an absent, malformed or unknown value falls back to the observer's own web service and
/// environment, and an unknown version is left off.</summary>
public sealed record ClientTelemetryRequest(
    string? SessionId, string? UserAgent, ClientEvent[] Events,
    string? ServiceName = null, string? ServiceVersion = null, string? DeploymentEnvironment = null);

/// <summary>One delivered replay chunk from the browser SDK (ADR 0010): a batch of rrweb events plus the
/// session identity and first-chunk context. <see cref="Events"/> is the raw rrweb events JSON array.
/// <see cref="Attributes"/> is what the capture states about itself (masking level, identity mode, environment,
/// version, viewport; TOBS-63), validated by <see cref="ReplaySessionAttributes"/> before it is kept. It binds
/// leniently (<see cref="LenientStringMapConverter"/>) so a malformed attribute can never fail the chunk.</summary>
public sealed record ReplayChunkRequest(
    string SessionId, string? StartUrl, string? UserAgent, JsonElement Events,
    [property: JsonConverter(typeof(LenientStringMapConverter))] Dictionary<string, string>? Attributes = null);

/// <summary>The replay masking floor a project's recorder must honour (TOBS-107), from <c>GET /ingest/replay/policy</c>.
/// <see cref="MinimumMaskingLevel"/> is <c>strict</c> when the project's effective enforcement mode refuses sub-strict
/// masking (<see cref="Enforced"/> is then true, and the front door refuses any chunk not stated strict); otherwise
/// <c>inputs</c>, the lowest level the recorder implements, and the recorder's own configured level decides.
/// <see cref="Record"/> is the recorder's directive when it asks about its session (<c>?session=</c>, ADR 0011
/// section 3): true once the server has flagged that session for recording, and always false without a session.</summary>
public sealed record ReplayPolicyResponse(string MinimumMaskingLevel, bool Enforced, bool Record = false);

/// <summary>
/// Reads a JSON object of string values, dropping any entry whose value is not a string (a number, a boolean,
/// null, a nested object or array) instead of failing the whole request. Anything other than an object reads as
/// null. Used where a strict <c>Dictionary&lt;string, string&gt;</c> bind would turn one bad value into a 400
/// for the entire body (the replay chunk's attributes, TOBS-63).
/// </summary>
public sealed class LenientStringMapConverter : JsonConverter<Dictionary<string, string>?>
{
    public override bool HandleNull => true;

    public override Dictionary<string, string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            SkipValue(ref reader);
            return null;
        }
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = reader.GetString()!;
            reader.Read();
            if (reader.TokenType == JsonTokenType.String)
                map[key] = reader.GetString()!;
            else
                SkipValue(ref reader);
        }
        return map;
    }

    // Skip() refuses on a streamed (partial) reader even when the value is buffered, which it always is for a
    // custom converter: the serializer reads the whole value ahead before calling Read. TrySkip works there.
    private static void SkipValue(ref Utf8JsonReader reader)
    {
        if (!reader.TrySkip())
            throw new JsonException("Incomplete JSON value.");
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, string>? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        writer.WriteStartObject();
        foreach (var (key, v) in value)
            writer.WriteString(key, v);
        writer.WriteEndObject();
    }
}
