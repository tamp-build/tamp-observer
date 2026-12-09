using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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

/// <summary>Builds OTLP/JSON logs from a browser telemetry batch so the normal collector->evaluator->store path
/// ingests them like any other logs. String-valued attributes keep the JSON robust across the int64 wire rules.</summary>
public static class ClientTelemetry
{
    /// <summary>The service a batch is filed under unless it names one the project already has: the observer's own
    /// web UI.</summary>
    public const string DefaultService = "tamp-observer-web";

    /// <summary>
    /// The OTLP/JSON document for <paramref name="body"/>, filed under <paramref name="identity"/> (see
    /// <see cref="ClientIdentityResolver"/>). An error-level event also carries <c>exception.message</c> and, when the
    /// sender gave a valid one, <c>exception.type</c> (TOBS-104). Only <c>exception.type</c> changes how an event
    /// groups: the evaluator fingerprints an error log by <c>exception.type</c>, else by its body and
    /// <c>log.category</c>, and never reads <c>exception.message</c>, so an event without a type groups exactly as
    /// it did before these attributes existed.
    /// </summary>
    public static string BuildOtlpLogs(string projectKey, ClientIdentity identity, ClientTelemetryRequest body)
    {
        ArgumentNullException.ThrowIfNull(identity);
        static object Attr(string k, string v) => new { key = k, value = new { stringValue = v } };
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var records = (body.Events ?? []).Select(e =>
        {
            var warn = string.Equals(e.Level, "warn", StringComparison.OrdinalIgnoreCase);
            var attrs = new List<object>();
            if (!string.IsNullOrEmpty(body.SessionId)) attrs.Add(Attr("tamp.session.id", body.SessionId!));
            if (!string.IsNullOrEmpty(e.Kind)) attrs.Add(Attr("client.kind", e.Kind!));
            if (!string.IsNullOrEmpty(e.Url)) attrs.Add(Attr("url.full", e.Url!));
            if (e.Status is int s) attrs.Add(Attr("http.response.status_code", s.ToString()));
            if (!warn)
            {
                if (ClientAttribution.ExceptionType(e.ExceptionType) is { } type) attrs.Add(Attr("exception.type", type));
                if (!string.IsNullOrEmpty(e.Message)) attrs.Add(Attr("exception.message", e.Message));
            }
            if (!string.IsNullOrEmpty(e.Stack)) attrs.Add(Attr("exception.stacktrace", e.Stack!));
            if (!string.IsNullOrEmpty(body.UserAgent)) attrs.Add(Attr("user_agent.original", body.UserAgent!));

            return new
            {
                timeUnixNano = ((e.AtUnixMs ?? nowMs) * 1_000_000L).ToString(),
                severityNumber = warn ? 13 : 17,
                severityText = warn ? "WARN" : "ERROR",
                body = new { stringValue = e.Message ?? string.Empty },
                attributes = attrs,
            };
        }).ToList();

        var resource = new List<object>
        {
            Attr("tamp.project.key", projectKey),
            Attr("service.name", identity.ServiceName),
        };
        if (identity.ServiceVersion is { } version)
            resource.Add(Attr("service.version", version));
        resource.Add(Attr("deployment.environment", identity.Environment));

        var doc = new
        {
            resourceLogs = new[]
            {
                new
                {
                    resource = new { attributes = resource },
                    scopeLogs = new[]
                    {
                        new { scope = new { name = DefaultService }, logRecords = records },
                    },
                },
            },
        };
        return JsonSerializer.Serialize(doc);
    }
}

/// <summary>The service, environment and (optional) version a browser batch is filed under.</summary>
public sealed record ClientIdentity(string ServiceName, string Environment, string? ServiceVersion);

/// <summary>Which of the identity values a batch states the project already has (each false when not asked).</summary>
public sealed record KnownClientIdentity(bool Service, bool Environment, bool Version);

/// <summary>
/// Looks up whether a project already has a service, environment and service version, as the evaluator registered
/// them from telemetry. <c>Version</c> is true only when the service exists and has that version.
/// </summary>
public interface IClientIdentityCatalog
{
    Task<KnownClientIdentity> FindAsync(
        Guid projectId, string? serviceName, string? environment, string? version, CancellationToken ct);
}

/// <summary>
/// The identity a browser batch is filed under (TOBS-104). The front door is keyed by a project key every visitor's
/// browser holds, so a browser may only ATTRIBUTE its errors to what the project already has, never create
/// anything: a stated service or environment is used only when the project already has one by that name, and a
/// stated version only when that accepted service already has it. Services, environments and versions come into
/// being from the server side's telemetry (the evaluator registers them from OTLP), which an ingest token can gate.
/// Anything malformed or unknown falls back: the default service, the default environment, no version.
/// </summary>
public static class ClientIdentityResolver
{
    public static async Task<ClientIdentity> ResolveAsync(
        IClientIdentityCatalog catalog, Guid projectId, ClientTelemetryRequest body,
        string defaultService, string defaultEnvironment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(body);
        var service = ClientAttribution.ServiceName(body.ServiceName);
        var environment = ClientAttribution.Label(body.DeploymentEnvironment);
        // A version means nothing without the service it belongs to.
        var version = service is null ? null : ClientAttribution.Label(body.ServiceVersion);

        // Nothing stated (the observer's own UI): no lookup at all.
        if (service is null && environment is null)
            return new ClientIdentity(defaultService, defaultEnvironment, null);

        var known = await catalog.FindAsync(projectId, service, environment, version, ct);
        var serviceAccepted = service is not null && known.Service;
        return new ClientIdentity(
            serviceAccepted ? service! : defaultService,
            environment is not null && known.Environment ? environment : defaultEnvironment,
            serviceAccepted && version is not null && known.Version ? version : null);
    }
}

/// <summary>
/// <see cref="IClientIdentityCatalog"/> over the Marten documents the evaluator registers (<see cref="Service"/>,
/// <see cref="DeploymentEnvironment"/>, <see cref="ServiceVersion"/>). One batched round trip per request, however
/// many events it carries: the service by (project, name) with its version by (service, version) included, and the
/// environment by (project, name). Each is a single-row lookup on a unique index.
/// </summary>
public sealed class MartenClientIdentityCatalog(IQuerySession session) : IClientIdentityCatalog
{
    public async Task<KnownClientIdentity> FindAsync(
        Guid projectId, string? serviceName, string? environment, string? version, CancellationToken ct)
    {
        if (serviceName is null && environment is null)
            return new KnownClientIdentity(false, false, false);

        var batch = session.CreateBatchQuery();
        var versions = new List<ServiceVersion>();
        Task<Service?>? service = null;
        if (serviceName is not null)
        {
            var query = batch.Query<Service>().Where(s => s.ProjectId == projectId && s.ServiceName == serviceName);
            if (version is not null)
                query = query.Include(versions).On(s => s.Id, v => v.ServiceId, v => v.VersionString == version);
            service = query.FirstOrDefault();
        }
        var env = environment is null
            ? null
            : batch.Query<DeploymentEnvironment>().Any(e => e.ProjectId == projectId && e.Name == environment);

        await batch.Execute(ct);

        var found = service is null ? null : await service;
        var envKnown = env is not null && await env;
        var versionKnown = found is not null && versions.Any(v => v.ServiceId == found.Id && v.VersionString == version);
        return new KnownClientIdentity(found is not null, envKnown, versionKnown);
    }
}

/// <summary>
/// Validation for the identity a browser states on <c>/ingest/client</c> (TOBS-104). Each method returns the trimmed
/// value when it is well formed and null otherwise, and the relay falls back to its default on null: a malformed
/// label never fails the batch. The front door is keyed by a project key every visitor's browser holds, so it only
/// passes on short, plain values; anything else (control characters, markup, an overlong string) is dropped.
/// </summary>
public static partial class ClientAttribution
{
    /// <summary>Longest <c>service.name</c> kept.</summary>
    public const int MaxServiceNameLength = 128;

    /// <summary>Longest <c>exception.type</c> kept (after a generic type's arguments are stripped).</summary>
    public const int MaxExceptionTypeLength = 256;

    // Letters, digits and . _ - / : @, starting with a letter or digit (e.g. "shop-web", "team/checkout", "app@edge").
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-/:@]*$")]
    private static partial Regex ServiceNamePattern();

    // An identifier path: a .NET full type name, nested types and generic arity included
    // ("System.InvalidOperationException", "App.Outer+Inner", "System.Collections.Generic.List`1").
    [GeneratedRegex(@"^[A-Za-z_$][A-Za-z0-9_$.+`\-]*$")]
    private static partial Regex ExceptionTypePattern();

    /// <summary>A valid <c>service.name</c>, or null.</summary>
    public static string? ServiceName(string? value) =>
        Clean(value) is { Length: <= MaxServiceNameLength } v && ServiceNamePattern().IsMatch(v) ? v : null;

    /// <summary>A valid <c>service.version</c> or <c>deployment.environment</c>, or null. The same rule the replay
    /// front door applies to those labels, so a session's replay and its errors agree.</summary>
    public static string? Label(string? value) =>
        Clean(value) is { } v && ReplaySessionAttributes.IsLabel(v) ? v : null;

    /// <summary>
    /// A valid <c>exception.type</c>, or null. A closed generic type's full name carries its assembly-qualified
    /// arguments (<c>App.Failure`1[[System.String, System.Private.CoreLib, Version=...]]</c>); those are stripped to
    /// the open generic name (<c>App.Failure`1</c>, <see cref="ExceptionTypeName.OpenGeneric"/>) rather than dropping
    /// the type, so the class still groups as one.
    /// </summary>
    public static string? ExceptionType(string? value)
    {
        if (Clean(value) is not { } v)
            return null;
        v = ExceptionTypeName.OpenGeneric(v);
        return v.Length <= MaxExceptionTypeLength && ExceptionTypePattern().IsMatch(v) ? v : null;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Relays OTLP/JSON logs built by <see cref="ClientTelemetry"/> to the collector's OTLP/HTTP receiver (ADR 0018),
/// carrying the ingest token when one is configured (ADR 0020, TOBS-92). With no endpoint the relay is off and
/// <c>/ingest/client</c> drops batches quietly, so the floor is unaffected.
/// </summary>
public sealed class ClientTelemetryRelay(string? endpoint, CollectorIngestToken token)
{
    private readonly string? _endpoint = string.IsNullOrWhiteSpace(endpoint) ? null : endpoint.TrimEnd('/');

    /// <summary>True when a collector OTLP/HTTP endpoint is configured.</summary>
    public bool Enabled => _endpoint is not null;

    /// <summary>
    /// The relay's collector endpoint from the API's settings: <paramref name="relayEndpoint"/>
    /// (<c>OBSERVER_SELF_OTLP_HTTP</c>) when it has a value, otherwise the self-telemetry gRPC endpoint
    /// <paramref name="selfOtlp"/> (<c>OBSERVER_SELF_OTLP</c>) moved to the OTLP/HTTP port, otherwise null (off).
    /// An empty or whitespace value counts as unset (TOBS-183): compose passes a declared but unset variable as an
    /// empty string, and that must fall back to the default rather than turn the relay off.
    /// </summary>
    public static string? ResolveEndpoint(string? relayEndpoint, string? selfOtlp)
    {
        if (!string.IsNullOrWhiteSpace(relayEndpoint))
            return relayEndpoint.Trim();
        return string.IsNullOrWhiteSpace(selfOtlp) ? null : selfOtlp.Trim().Replace(":4317", ":4318");
    }

    /// <summary>POSTs <paramref name="otlpJson"/> to <c>{endpoint}/v1/logs</c>. True on a 2xx reply. Throws on a
    /// transport failure, as <see cref="HttpClient"/> does.</summary>
    public async Task<bool> SendLogsAsync(HttpClient client, string otlpJson, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (_endpoint is null)
            throw new InvalidOperationException("The client telemetry relay has no collector endpoint.");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_endpoint}/v1/logs")
        {
            Content = new StringContent(otlpJson, Encoding.UTF8, "application/json"),
        };
        token.ApplyTo(request);
        using var response = await client.SendAsync(request, ct);
        return response.IsSuccessStatusCode;
    }
}
