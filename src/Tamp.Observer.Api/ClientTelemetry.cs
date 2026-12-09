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
    /// <summary>The service a batch is filed under when it does not name a valid one: the observer's own web UI.</summary>
    public const string DefaultService = "tamp-observer-web";

    /// <summary>
    /// The OTLP/JSON document for <paramref name="body"/>. The resource states the sender's <c>service.name</c>,
    /// <c>service.version</c> and <c>deployment.environment</c> when the request carries valid ones (TOBS-104), and
    /// otherwise <paramref name="defaultService"/> and <paramref name="defaultEnv"/> with no version. An error-level
    /// event also carries <c>exception.type</c> (when given) and <c>exception.message</c>, the attributes a server
    /// exception carries, so it groups into Issues and shows in the Issue detail the same way.
    /// </summary>
    public static string BuildOtlpLogs(string projectKey, string defaultService, string defaultEnv, ClientTelemetryRequest body)
    {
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
            Attr("service.name", ClientAttribution.ServiceName(body.ServiceName) ?? defaultService),
        };
        if (ClientAttribution.Label(body.ServiceVersion) is { } version)
            resource.Add(Attr("service.version", version));
        resource.Add(Attr("deployment.environment", ClientAttribution.Label(body.DeploymentEnvironment) ?? defaultEnv));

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

    /// <summary>Longest <c>exception.type</c> kept.</summary>
    public const int MaxExceptionTypeLength = 256;

    // Letters, digits and . _ - / : @, starting with a letter or digit (e.g. "shop-web", "team/checkout", "app@edge").
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-/:@]*$")]
    private static partial Regex ServiceNamePattern();

    // An identifier path: a JavaScript Error.name ("TypeError", "$Custom_Error") or a .NET full type name, nested
    // types included ("System.InvalidOperationException", "App.Outer+Inner", "App.Failure`1").
    [GeneratedRegex(@"^[A-Za-z_$][A-Za-z0-9_$.+`\-]*$")]
    private static partial Regex ExceptionTypePattern();

    /// <summary>A valid <c>service.name</c>, or null.</summary>
    public static string? ServiceName(string? value) =>
        Clean(value) is { Length: <= MaxServiceNameLength } v && ServiceNamePattern().IsMatch(v) ? v : null;

    /// <summary>A valid <c>service.version</c> or <c>deployment.environment</c>, or null. The same rule the replay
    /// front door applies to those labels, so a session's replay and its errors agree.</summary>
    public static string? Label(string? value) =>
        Clean(value) is { } v && ReplaySessionAttributes.IsLabel(v) ? v : null;

    /// <summary>A valid <c>exception.type</c>, or null.</summary>
    public static string? ExceptionType(string? value) =>
        Clean(value) is { Length: <= MaxExceptionTypeLength } v && ExceptionTypePattern().IsMatch(v) ? v : null;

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
