using System.Text.Json;
using Marten;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Tamp.Observer.Alerting;
using Tamp.Observer.Api;
using Tamp.Observer.Connector.AspNetCore;
using Tamp.Observer.Domain;
using Tamp.Observer.Replay.FileBlob;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
using Tamp.Observer.Storage.DuckDb;
using Tamp.Observer.Storage.Postgres;

// The read-facing HTTP API (ADR 0014): a plain .NET OpenAPI surface that a generated typed TS client (the
// Svelte frontend) consumes. Every read routes through the RBAC chokepoint (ADR 0013). Floor config is env
// vars only; no cloud anything, and authN is always external (no local credential store).

var builder = WebApplication.CreateBuilder(args);

var connectionString = Environment.GetEnvironmentVariable("OBSERVER_DB")
    ?? "Host=localhost;Port=5432;Database=observer;Username=observer;Password=observer";

// Read interface + authorization chokepoint come from the Postgres baseline tier (ADR 0005/0006/0013).
builder.Services.AddTampObserverStore(connectionString);

// Storage-tier read dial (ADR 0005/0006, TOBS-19): the floor reads from Postgres. DuckDB is an in-process
// accelerator that reads the same Postgres (no extra service); ClickHouse reads its own columnar tier (and
// requires the evaluator to be writing there via OBSERVER_SINK=clickhouse). Absent OBSERVER_STORE = postgres
// floor; only the Postgres read path is on by default, the analytical tiers are opt-in. The value matches
// case-insensitively and an unknown one refuses to boot, read the same way as the evaluator's dials (TOBS-137).
var storeTier = TierDials.Store(Environment.GetEnvironmentVariable(TierDials.StoreVariable));
// The clock-skew tolerance the evaluator buckets the rollup with (TOBS-156). DuckDB answers the span and issue series
// from raw rows and charts them with it, so it must match the evaluator's OBSERVER_CLOCK_SKEW_* settings.
var clockSkew = ClockSkewTolerance.FromEnvironment(Environment.GetEnvironmentVariable);
switch (storeTier)
{
    case "duckdb":
        builder.Services.AddSingleton<IObservabilityStore>(new DuckDbObservabilityStore(connectionString, clockSkew: clockSkew));
        break;
    case "clickhouse":
        // Empty or whitespace counts as unset and refuses to boot here (TOBS-209).
        var clickHouse = TierDials.RequireClickHouse(
            TierDials.StoreVariable, Environment.GetEnvironmentVariable(TierDials.ClickHouseVariable));
        // Metrics and the ingest-health rollup stay in Postgres on this tier (ADR 0005): the ClickHouse store reads
        // those from the Postgres floor rather than answering empty (TOBS-135).
        builder.Services.AddSingleton<IObservabilityStore>(sp => new ClickHouseObservabilityStore(
            clickHouse, new MartenObservabilityStore(sp.GetRequiredService<IDocumentStore>(), connectionString)));
        break;
}
// Resolved once with the tier above, so the storage health report describes the store this process is actually
// using rather than whatever the environment says at request time (TOBS-67).
var clickHouseConn = TierDials.ClickHouse(Environment.GetEnvironmentVariable(TierDials.ClickHouseVariable));
var clickHouseConfigured = clickHouseConn is not null;

// AuthN: always external OIDC (ADR 0013). A configurable authority serves both the GitHub-OIDC MVP
// (connected/dev) and the definable in-enclave IdP (Keycloak/AD) that air-gapped installs require. When no
// authority is configured the scheme still registers, so every protected route answers 401 rather than
// starting up insecure.
var authority = Environment.GetEnvironmentVariable("OBSERVER_OIDC_AUTHORITY");
var audience = Environment.GetEnvironmentVariable("OBSERVER_OIDC_AUDIENCE");
// The SPA's OIDC client id (the IdP's public PKCE client). Distinct from the audience; served to the browser.
var oidcClientId = Environment.GetEnvironmentVariable("OBSERVER_OIDC_CLIENT_ID") ?? "tamp-observer";
// Plain-HTTP IdP metadata is a development convenience, refused at startup on an enforcing or locked instance (TOBS-129).
var allowHttpMetadata = OidcHttpMetadata.Allowed(Environment.GetEnvironmentVariable(OidcHttpMetadata.AllowHttpKey));
var requireHttps = !allowHttpMetadata;
// The Content-Security-Policy on the SPA's responses (TOBS-218): connect-src takes the authority's origin, since the
// browser fetches the IdP's discovery document and token endpoint, plus OBSERVER_CSP_CONNECT_ORIGINS; replays may load
// recorded assets from OBSERVER_CSP_REPLAY_ORIGINS. A malformed origin setting fails startup.
var spaCsp = SpaContentSecurityPolicy.From(authority, key => builder.Configuration[key]);
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        if (!string.IsNullOrWhiteSpace(authority))
            options.Authority = authority;
        if (!string.IsNullOrWhiteSpace(audience))
        {
            options.Audience = audience;
            options.TokenValidationParameters.ValidateAudience = true;
        }
        options.RequireHttpsMetadata = requireHttps;
    });

// AuthZ: every /api route requires an authenticated user whose email is on the admission list (ADR 0013).
// Authentication proves identity; the allowlist decides admission (no self-service accounts).
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AllowlistedHandler.PolicyName, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new AllowlistedRequirement());
    });
builder.Services.AddSingleton<IAuthorizationHandler, AllowlistedHandler>();
// Admission by email needs the IdP to vouch for the email (TOBS-129): email_verified false is always refused, and an
// absent claim is refused unless OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED=false. Read through the configuration so a test
// host can set it.
builder.Services.AddSingleton(EmailVerification.From(key => builder.Configuration[key]));

// Machine identities for CI source-map uploads (ADR 0019, TOBS-71): an operator-configured map from an IdP
// client-credentials client id to the projects it may upload source maps to. Same authority and audience as
// human logins; no credential is held here. Unset = no machine is admitted anywhere. A malformed value, or one
// that maps the SPA's own client id, fails startup.
builder.Services.AddSingleton(SymbolUploadClients.Parse(
    Environment.GetEnvironmentVariable(SymbolUploadClients.EnvVar), oidcClientId));
builder.Services.AddSingleton<ISymbolUploadTargets, MartenSymbolUploadTargets>();
// Project-scoped routes 404 an unknown project (TOBS-146); the directory remembers the projects it has seen.
builder.Services.AddSingleton<IProjectDirectory, MartenProjectDirectory>();
builder.Services.AddSingleton<IScopeCatalog, MartenScopeCatalog>();

// Replay payload blob store (ADR 0010): the filesystem floor; object storage slots in behind the interface.
var replayBlobDir = Environment.GetEnvironmentVariable("OBSERVER_REPLAY_BLOB") ?? "./_replay";
builder.Services.AddSingleton<IReplayBlobStore>(new FileReplayBlobStore(replayBlobDir));
// Symbolication (ADR 0017): source maps over the Postgres-backed ISymbolArtifactStore. TOBS-80: uploads are capped
// (OBSERVER_SYMBOLS_MAX_UPLOAD_MB) and parsed maps are cached by artifact revision within a size budget
// (OBSERVER_SYMBOLS_CACHE_MB). Read through the configuration so a test host can set them.
var symbolLimits = SymbolLimits.From(key => builder.Configuration[key]);
builder.Services.AddSingleton(symbolLimits);
builder.Services.AddSingleton(new Tamp.Observer.Symbolication.SourceMapCache(symbolLimits.CacheBytes));
builder.Services.AddSingleton<ISymbolicator, Tamp.Observer.Symbolication.SourceMapSymbolicator>();
// Browser front-door caps (TOBS-125): the replay chunk body (OBSERVER_REPLAY_MAX_CHUNK_MB) and the browser-telemetry
// batch (OBSERVER_CLIENT_MAX_BATCH_KB, OBSERVER_CLIENT_MAX_EVENTS, OBSERVER_CLIENT_MAX_FIELD_CHARS).
builder.Services.AddSingleton(IngestLimits.From(key => builder.Configuration[key]));
// How long an operator's recording request stays open (TOBS-230): OBSERVER_REPLAY_TRIGGER_TTL_MINUTES, default 60.
builder.Services.AddSingleton(ReplayCaptureTriggerSettings.From(key => builder.Configuration[key]));
// The clock the live tail's settle window reads (TOBS-150); a test host swaps in a fixed one.
builder.Services.AddSingleton(TimeProvider.System);

// Self-telemetry (ADR 0018, TOBS-21): dogfood the API's own runtime telemetry into tamp-observer via the .NET
// connector. Off unless a collector endpoint is configured, so the floor is unaffected.
var selfOtlp = Environment.GetEnvironmentVariable("OBSERVER_SELF_OTLP");
// The project and environment it reports under; empty counts as unset (TOBS-184).
var (selfProject, selfEnv) = SelfTelemetrySettings.From(Environment.GetEnvironmentVariable);
// Whether the deployment pre-approves the UI's own replay (ADR 0011 section 4); an unknown value fails startup.
var selfReplayPreapproved = SelfTelemetrySettings.ReplayPreapproved(Environment.GetEnvironmentVariable);
// OTLP/HTTP endpoint for relaying browser telemetry (ADR 0018): browsers cannot carry the Access-gated OTLP
// endpoint, so the API relays client events to the collector's HTTP receiver. Default: the gRPC collector host
// on the HTTP port (collectors expose both), overridable explicitly. Empty counts as unset (TOBS-183).
var selfOtlpHttp = ClientTelemetryRelay.ResolveEndpoint(
    Environment.GetEnvironmentVariable("OBSERVER_SELF_OTLP_HTTP"), selfOtlp);
// OTLP ingest auth (ADR 0020, TOBS-92): the API's own sends to the collector (self-telemetry and the browser relay)
// carry the same bearer token the collector requires, read from the collector's own variable. Unset = no header.
var ingestToken = CollectorIngestToken.FromEnvironment();
if (!string.IsNullOrWhiteSpace(selfOtlp))
{
    builder.Services.AddTampObserver(o =>
    {
        o.ProjectKey = selfProject;
        o.ServiceName = "tamp-observer-api";
        o.ServiceNamespace = "backend";
        o.ServiceVersion = "0.1.0-alpha";
        o.DeploymentEnvironment = selfEnv;
        o.CollectorEndpoint = selfOtlp;
        ingestToken.ApplyTo(o);
    });
}

// The browser-telemetry relay (POST /ingest/client -> collector OTLP/HTTP) and its HttpClient.
builder.Services.AddSingleton(new ClientTelemetryRelay(selfOtlpHttp, ingestToken));
builder.Services.AddHttpClient();

// Read-only Valkey address for the Storage & health page (raw-bucket introspection). Absent on the floor tier.
var valkeyConn = Environment.GetEnvironmentVariable("OBSERVER_VALKEY");

// Health watcher (TOBS-33, design 7.8): evaluates the Storage & health rules every 30 s (configurable) and keeps
// the persisted health-event log, one writer across replicas via a Postgres advisory lock. Opening and resolving
// an event writes a Health alert to the alert outbox with it (TOBS-128), sent through the saved channel routing
// (ADR 0016) by the delivery worker registered alongside. OBSERVER_HEALTH_WATCH_ENABLED=0
// turns it off; the log stays readable. Read through the configuration (environment variables included) so a test
// host can turn it off with a setting: the fast lane must never touch a real database.
var healthWatch = HealthWatchSettings.From(key => builder.Configuration[key]);
// The build-time OpenAPI generator boots this host too; it must not start polling Postgres.
var generatingOpenApi = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

// Every Postgres schema object (Marten documents, rollup, health-event log, alert history and outbox, short ids) is
// applied once as the host starts, before the workers below start and before the server takes a request, one replica
// at a time (TOBS-152). Registered ahead of them, and run in the host's "starting" phase, which precedes every start.
// Created lazily instead, a first request, the health watcher and the evaluator ran the same DDL at once on a fresh
// database. OBSERVER_SCHEMA_APPLY=0 turns it off, for a test host with no database.
if (ObserverSchemaStartup.IsEnabled(builder.Configuration[ObserverSchemaStartup.EnabledKey]) && !generatingOpenApi)
    builder.Services.AddTampObserverSchemaStartup(connectionString);

// With OBSERVER_OIDC_ALLOW_HTTP=1, stop before serving anything if the stored posture is enforcing or locked
// (TOBS-129). Registered ahead of the background workers so it runs first; absent unless the setting is on.
builder.Services.AddSingleton<IInstanceSettingsSource, MartenInstanceSettingsSource>();
if (allowHttpMetadata && !generatingOpenApi)
    builder.Services.AddHostedService<OidcHttpMetadataGuard>();

// The evaluator's sink is set in its own process, so the API learns it only from the evaluator's last retention report
// (TOBS-206). When that report names a sink this store cannot read, spans and logs are invisible here: warn as the API
// starts (TOBS-209). Not a refusal, since the evaluator may be mid-way through a tier move.
builder.Services.AddSingleton<IRetentionStatusSource, MartenRetentionStatusSource>();
if (!generatingOpenApi)
    builder.Services.AddHostedService(sp => new EvaluatorSinkStartupCheck(
        sp.GetRequiredService<IRetentionStatusSource>(), storeTier, sp.GetRequiredService<ILogger<EvaluatorSinkStartupCheck>>()));

if (healthWatch.Enabled && !generatingOpenApi)
{
    builder.Services.AddHostedService(sp =>
    {
        var docs = sp.GetRequiredService<IDocumentStore>();
        var store = sp.GetRequiredService<IObservabilityStore>();
        return new HealthWatcher(
            healthWatch,
            new PostgresHealthEventStore(connectionString),
            new PostgresSingleWriterLock(connectionString),
            async ct => new HealthObservation(
                await HealthReport.BuildAsync(connectionString, valkeyConn, storeTier, clickHouseConn, docs, store, "1h", ct),
                await HealthReport.RetentionStatusAsync(docs, ct),
                await HealthReport.RawBucketStatusAsync(docs, ct)),
            sp.GetRequiredService<ILogger<HealthWatcher>>());
    });

    // The API's alert delivery worker (TOBS-128): sends the Health alerts the watcher writes to the outbox with their
    // events, through the saved channel settings and routing (no environment fallback channels: those are the
    // evaluator's), each channel bounded by OBSERVER_ALERT_CHANNEL_TIMEOUT_SEC and retried with a capped backoff, and
    // records each alert once in the alert history (TOBS-99). Every replica runs one; claims never overlap.
    var alertHttp = new HttpClient();
    builder.Services.AddSingleton(sp => new AlertDelivery(
        new PostgresAlertOutbox(connectionString, AlertSources.Api),
        AlertChannels.Resolver(sp.GetRequiredService<IDocumentStore>(), alertHttp, []),
        AlertDeliveryOptions.From(key => builder.Configuration[key]),
        sp.GetRequiredService<ILogger<AlertDelivery>>()));
    builder.Services.AddHostedService<AlertDeliveryWorker>();
}

// Replay retention (TOBS-126): sessions whose last chunk arrived more than OBSERVER_REPLAY_RETENTION_DAYS ago (default
// 30, the raw telemetry default) are removed hourly, metadata first and then their blobs, with orphan blobs swept up.
// It runs here, not in the evaluator's retention pass, because the blobs are on this process's volume (ADR 0024
// section 6). OBSERVER_REPLAY_RETENTION_ENABLED=0 turns it off; a test host turns it off with the same setting.
var replayRetention = ReplayRetentionSettings.From(key => builder.Configuration[key]);
if (replayRetention.Enabled && !generatingOpenApi)
{
    builder.Services.AddHostedService(sp => new ReplayRetentionService(
        connectionString, sp.GetRequiredService<IDocumentStore>(), sp.GetRequiredService<IReplayBlobStore>(),
        replayRetention.Policy, sp.GetRequiredService<ILogger<ReplayRetentionService>>()));
}

// The alert history (TOBS-99): the evaluator records issue alerts and the health watcher health alerts, in Postgres
// whatever the telemetry tier; the Alerts page and issue detail read it here.
builder.Services.AddSingleton<IAlertHistoryReader>(sp =>
    new PostgresAlertHistoryReader(connectionString, sp.GetRequiredService<IDocumentStore>()));
// The health-event log with the alerts each event raised (TOBS-101), for the Storage and health page.
builder.Services.AddSingleton<IHealthEventReader>(new PostgresHealthEventReader(connectionString));
// The API's alert history writer: the health watcher's alerts and the event log's manual sends (TOBS-102).
builder.Services.AddSingleton<IAlertRecorder>(new PostgresAlertRecorder(connectionString));

// Unix-nanosecond timestamps go out as strings so a browser reads them exactly (TOBS-139); see UnixNanoJson.
builder.Services.ConfigureHttpJsonOptions(o => UnixNanoJson.Apply(o.SerializerOptions));
// A request that cannot be bound to an endpoint's parameters (a required query parameter left out, a value that does
// not parse, a missing or malformed JSON body) throws, so BindingFailures can answer with a validation problem naming
// the parameter instead of a bare 400 (TOBS-153). In every environment, not only Development.
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);

// OpenAPI document (ADR 0014): this is the contract the typed TS client is generated from.
builder.Services.AddOpenApi();

var app = builder.Build();

// Diagnostic one-shot: run a single read through whichever store the dial selected (OBSERVER_STORE), so an
// operator can confirm a storage-tier variant actually works in this environment (e.g. DuckDB installing its
// postgres extension, or ClickHouse reachability) without needing an IdP token to call the HTTP API. Usage:
//   dotnet Tamp.Observer.Api.dll selftest-store [projectId]
if (args.Length >= 1 && args[0] == "selftest-store")
{
    var store = app.Services.GetRequiredService<IObservabilityStore>();
    var projectId = args.Length >= 2 && Guid.TryParse(args[1], out var p) ? p : Guid.Empty;
    var result = await store.GetLatencyPercentilesAsync(
        new SpanQuery(projectId, new TimeWindow(0, long.MaxValue)));
    Console.WriteLine($"store selftest ok: engine={storeTier} project={projectId} span_count={result.Count}");
    return;
}

// The SPA's responses (index.html, its fallback for client-side routes, and its static assets) carry the
// Content-Security-Policy (TOBS-218). API, ingest, OpenAPI, health and runtime-config responses do not.
app.Use(spaCsp.Middleware);

// Serve the built Svelte SPA (ADR 0014) from wwwroot so one host serves UI and API (the single-host floor,
// ADR 0001). In dev there is no wwwroot and these are no-ops; the Vite dev server proxies to the API instead.
app.UseDefaultFiles();
app.UseStaticFiles();

// Stamp the browser-minted session id (ADR 0010/0014) onto the server span so a server error correlates back
// to the user's session replay. Runs inside the ASP.NET Core instrumentation Activity, so it exports as a span
// attribute and lands on the stored span.
app.Use(async (ctx, next) =>
{
    var sid = ctx.Request.Headers["X-Tamp-Session-Id"].ToString();
    if (!string.IsNullOrEmpty(sid))
        System.Diagnostics.Activity.Current?.SetTag("tamp.session.id", sid);
    await next();
});

// A request under an API prefix that no endpoint matched is a JSON 404 problem (TOBS-146), whatever its method.
app.Use(UnmatchedPaths.Middleware);
// The router's own 405 (method) and 415 (content type) under an API prefix carry a problem body (TOBS-160).
app.Use(UnmatchedPaths.RejectionMiddleware);
// A request the framework could not bind is a 400 validation problem naming the parameter (TOBS-153).
app.Use(BindingFailures.Middleware);

app.UseAuthentication();
app.UseAuthorization();

// Liveness: anonymous on purpose so an orchestrator can probe without a token.
app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .AllowAnonymous()
    .WithName("Health");

// Runtime SPA config (ADR 0013/0014): the frontend fetches its OIDC settings here instead of baking them at
// build time, so one image works across deployments (dev Dex, GitHub-via-Dex, any in-enclave IdP). Anonymous;
// none of these values are secret (they ride in redirects and tokens anyway).
app.MapGet("/config.json", () =>
        Results.Ok(new SpaConfig(
            authority ?? string.Empty,
            audience ?? string.Empty,
            oidcClientId,
            // The project the SPA reports its own errors/replay under; empty disables the client sink (no relay).
            ClientProjectKey: selfOtlpHttp is not null ? selfProject : string.Empty,
            Environment: selfEnv,
            ClientReplayPreapproved: selfReplayPreapproved)))
    .AllowAnonymous()
    .WithName("SpaConfig");

// The OpenAPI spec the frontend's typed client generates from.
app.MapOpenApi();

// The session/replay front door (ADR 0009/0010): a separate ingestion path from OTLP, authed by the project
// key the browser SDK holds (not an OIDC user token), accepting bursty rrweb event chunks over the session's
// life. Metadata advances in the analytical store; the event firehose goes to the blob store. A chunk is stored only
// for a session the server flagged for recording, and only with the host's consent verdict (ADR 0011).
app.MapPost("/ingest/replay", async (
        HttpContext http,
        IDocumentStore docs,
        IReplayBlobStore blobs,
        IReplaySessionStore sessions,
        IReplayCaptureTriggerStore triggers,
        IngestLimits limits,
        TimeProvider clock,
        CancellationToken ct) =>
    {
        // Read under the chunk cap (TOBS-125) before anything else: an oversize body is refused with 413, never held.
        var (body, unreadable) = await CappedBody.ReadJsonAsync<ReplayChunkRequest>(
            http, limits.ReplayMaxChunkBytes, "Replay chunk too large", ct);
        if (unreadable is not null)
            return unreadable;
        // Trimmed (TOBS-192): a padded key names the same project as the bare one.
        var key = Project.NormalizeKey(http.Request.Headers["X-Tamp-Project-Key"].ToString());
        if (key is null)
            return Results.Unauthorized();
        if (ReplayIngest.Validate(body!) is { } invalid)
            return Results.BadRequest(invalid);

        await using var qs = docs.QuerySession();
        if (await ReplayFrontDoor.ResolveAsync(qs, key, body!.SessionId, ct) is not { } front)
            return Results.Unauthorized();
        // Masking below strict is a loosening (ADR 0002/0010, TOBS-107): under enforcing (or a locked floor) a chunk
        // that does not state strict is refused before anything is stored. 403, not 422: the chunk is well-formed and
        // the key is valid; the project's posture forbids it, and no edit of this payload can make its events strict.
        if (ReplayMaskingPolicy.Refusal(front.Gate, body!.Attributes) is { } refused)
            return Results.Problem(refused, statusCode: StatusCodes.Status403Forbidden, title: "Replay masking below strict is refused");
        // Server-triggered, consented capture (ADR 0011): nothing is stored for a session the server did not flag (or
        // whose flag closed before its recording began, TOBS-230), and nothing without the host's consent verdict. 403
        // for the same reason as above: the posture forbids it.
        var now = clock.GetUtcNow();
        if (ReplayCapturePolicy.Refusal(front.Gate, front.Admits(now), body.Attributes) is { } withheld)
            return Results.Problem(withheld.Detail, statusCode: StatusCodes.Status403Forbidden, title: withheld.Title);
        // The first chunk under the flag marks the recording as begun (TOBS-230), before the chunk is stored: a failed
        // mark stores nothing and the recorder sends the chunk again, and a mark whose chunk then fails only keeps the
        // flag admitting the retry. Once begun, the recording outlives the flag's lifetime.
        if (front.Trigger is { RecordingStartedAtUtc: null } begun)
        {
            begun.RecordingStartedAtUtc = now;
            await triggers.SaveAsync(begun, ct);
        }

        try
        {
            await ReplayIngest.AcceptAsync(front.Project.Id, body, blobs, sessions, DateTimeOffset.UtcNow, ct);
        }
        catch (ReplaySessionContendedException)
        {
            // Other chunks of this session kept saving first (TOBS-125). Nothing was kept; the recorder retries 503.
            http.Response.Headers.RetryAfter = "1";
            return Results.Problem("Other chunks of this session are being recorded; send this one again.",
                statusCode: StatusCodes.Status503ServiceUnavailable, title: "Replay session busy");
        }
        return Results.Accepted();
    })
    .AllowAnonymous()
    .WithName("IngestReplay")
    .Accepts<ReplayChunkRequest>("application/json")
    .Produces(StatusCodes.Status202Accepted)
    .Produces(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status401Unauthorized)
    .ProducesProblem(StatusCodes.Status403Forbidden)
    .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
    .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

// The replay masking floor for the project behind a front-door key (TOBS-107): the recorder asks before it records
// and never records below it. Anonymous like the front door itself and keyed the same way; it reveals only whether
// the project enforces strict masking, which any capture refused at the front door would learn anyway.
// It is also the recorder's pull channel (ADR 0011 section 3): asked with `?session=<its session id>` every few seconds
// while it buffers, it answers `record: true` once the server has flagged that session. A session id is a UUID the
// browser minted, so the answer tells nothing to anyone who does not already hold it.
app.MapGet("/ingest/replay/policy", async (HttpContext http, IDocumentStore docs, TimeProvider clock, string? session, CancellationToken ct) =>
    {
        // Trimmed (TOBS-192): a padded key names the same project as the bare one.
        var key = Project.NormalizeKey(http.Request.Headers["X-Tamp-Project-Key"].ToString());
        if (key is null)
            return Results.Unauthorized();
        if (session is not null && !Guid.TryParse(session, out _))
            return Results.BadRequest("session must be a UUID");
        await using var qs = docs.QuerySession();
        if (await ReplayFrontDoor.ResolveAsync(qs, key, session, ct) is not { } front)
            return Results.Unauthorized();
        // Record only while the session's flag is open: a flag past its lifetime (TOBS-230) starts nothing.
        return Results.Ok(ReplayCapturePolicy.Directive(ReplayMaskingPolicy.Describe(front.Gate), front.Directs(clock.GetUtcNow())));
    })
    .AllowAnonymous()
    .WithName("ReplayPolicy")
    .Produces<ReplayPolicyResponse>()
    .Produces(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status401Unauthorized);

// Browser telemetry relay (ADR 0018): the SPA and the embedded connectors capture browser errors and ship them here;
// browsers cannot hold the Access-gated OTLP endpoint, so the API relays them to the collector as OTLP logs under the
// project key the browser carries. Correlates to replay by tamp.session.id. The batch may name its own service, version
// and environment (TOBS-104), used only when the project already has them (the browser key is public, so it can
// attribute but never create); otherwise tamp-observer-web and this deployment's environment, as before.
app.MapPost("/ingest/client", async (
        HttpContext http,
        IDocumentStore docs,
        IHttpClientFactory httpFactory,
        ClientTelemetryRelay relay,
        IngestLimits limits,
        CancellationToken ct) =>
    {
        // Capped (TOBS-125): the body by size and the batch by event count, both 413; over-long strings are cut below.
        var (read, unreadable) = await CappedBody.ReadJsonAsync<ClientTelemetryRequest>(
            http, limits.ClientMaxBatchBytes, "Client batch too large", ct);
        if (unreadable is not null)
            return unreadable;
        // Trimmed (TOBS-192): a padded key names the same project as the bare one.
        var key = Project.NormalizeKey(http.Request.Headers["X-Tamp-Project-Key"].ToString());
        if (key is null)
            return Results.Unauthorized();
        if (read!.Events is null || read.Events.Length == 0)
            return Results.NoContent();
        if (read.Events.Length > limits.ClientMaxEvents)
            return Results.Problem($"this server accepts at most {limits.ClientMaxEvents} events per batch; this one has {read.Events.Length}",
                statusCode: StatusCodes.Status413PayloadTooLarge, title: "Client batch too large");
        var body = ClientTelemetryLimits.Clip(read, limits.ClientMaxFieldChars);
        if (!relay.Enabled)
            return Results.Accepted(); // relay not configured; drop quietly so the floor is unaffected

        await using var qs = docs.QuerySession();
        var project = await qs.Query<Project>().Where(p => p.Key == key).FirstOrDefaultAsync(ct);
        if (project is null)
            return Results.Unauthorized();

        // The browser may only attribute to a service, environment and version the project already has (TOBS-104).
        var identity = await ClientIdentityResolver.ResolveAsync(
            new MartenClientIdentityCatalog(qs), project.Id, body, ClientTelemetry.DefaultService, selfEnv, ct);
        var payload = ClientTelemetry.BuildOtlpLogs(key, identity, body);
        try
        {
            return await relay.SendLogsAsync(httpFactory.CreateClient(), payload, ct)
                ? Results.Accepted()
                : Results.StatusCode(StatusCodes.Status502BadGateway);
        }
        catch
        {
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        }
    })
    .AllowAnonymous()
    .Accepts<ClientTelemetryRequest>("application/json")
    .Produces(StatusCodes.Status202Accepted)
    .Produces(StatusCodes.Status204NoContent)
    .Produces(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status401Unauthorized)
    .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
    .Produces(StatusCodes.Status502BadGateway)
    .WithName("IngestClient");

// Every /api/projects/{projectId}/... route answers 404 for a project that does not exist (TOBS-146), checked
// after admission so only an admitted caller can tell.
var api = app.MapGroup("/api").RequireAuthorization(AllowlistedHandler.PolicyName).RequireKnownProject();

// Whoami + access: who you are and what you can do. Drives the UI's capability gating (ADR 0013) so the
// frontend never shows an action that would 403.
api.MapGet("/me", async (HttpContext http, IAllowedIdentityStore allow, CancellationToken ct) =>
    {
        var (role, capabilities) = await HttpAuthorization.AccessAsync(http, allow, ct);
        return Results.Ok(new MeResponse(
            http.User.SubjectId() ?? string.Empty,
            http.User.Email() ?? string.Empty,
            role is not null,
            role?.ToString(),
            capabilities.Select(c => c.ToString()).OrderBy(x => x).ToArray()));
    })
    .WithName("Me")
    .Produces<MeResponse>();

// Projects the viewer can access (project switcher). Instance-role MVP: an admitted user sees all projects;
// per-project scoping is future work on the same seam.
api.MapGet("/projects", async (IDocumentStore docs, CancellationToken ct) =>
    {
        await using var session = docs.QuerySession();
        var projects = await session.Query<Project>().OrderBy(p => p.Name).ToListAsync(ct);
        return projects.Select(p => new ProjectSummary(p.Id, p.Key, p.Name)).ToList();
    })
    .WithName("ListProjects")
    .Produces<IReadOnlyList<ProjectSummary>>();

// Services discovered within a project (ADR 0007). Reference data the UI resolves ServiceId -> name against
// for logs, traces and operations. Admission is enough; no extra capability beyond seeing the project.
api.MapGet("/projects/{projectId:guid}/services", async (Guid projectId, IDocumentStore docs, CancellationToken ct) =>
    {
        await using var session = docs.QuerySession();
        var services = await session.Query<Service>()
            .Where(s => s.ProjectId == projectId)
            .OrderBy(s => s.ServiceName)
            .ToListAsync(ct);
        return services.Select(s => new ServiceSummary(s.Id, s.ServiceName, s.Namespace)).ToList();
    })
    .WithName("ListServices")
    .Produces<IReadOnlyList<ServiceSummary>>();

// Discovered Environments for a project (TOBS-28): resolves a span's EnvironmentId -> name for the trace
// header env tag. Low-sensitivity metadata, same as /services; group auth (allowlist) is enough.
api.MapGet("/projects/{projectId:guid}/environments", async (Guid projectId, IDocumentStore docs, CancellationToken ct) =>
    {
        await using var session = docs.QuerySession();
        var envs = await session.Query<DeploymentEnvironment>()
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.Name)
            .ToListAsync(ct);
        return envs.Select(e => new EnvironmentSummary(e.Id, e.Name)).ToList();
    })
    .WithName("ListEnvironments")
    .Produces<IReadOnlyList<EnvironmentSummary>>();

// Discovered Service versions for a project (TOBS-28): resolves a span's VersionId -> version string for the
// trace header version tag.
api.MapGet("/projects/{projectId:guid}/versions", async (Guid projectId, IDocumentStore docs, CancellationToken ct) =>
    {
        await using var session = docs.QuerySession();
        var versions = await session.Query<ServiceVersion>()
            .Where(v => v.ProjectId == projectId)
            .OrderByDescending(v => v.Sequence)
            .ToListAsync(ct);
        return versions.Select(v => new VersionSummary(v.Id, v.ServiceId, v.VersionString, v.Sequence, v.FirstSeenAtUtc)).ToList();
    })
    .WithName("ListVersions")
    .Produces<IReadOnlyList<VersionSummary>>();

// Enforcement posture (the mode badge + explainer, ADR 0002).
api.MapGet("/enforcement", async (IDocumentStore docs, CancellationToken ct) =>
    {
        await using var session = docs.QuerySession();
        var settings = await session.LoadAsync<InstanceSettings>(InstanceSettings.SingletonId, ct) ?? new InstanceSettings();
        return new EnforcementView(settings.EnforcementMode.ToString(), settings.Locked);
    })
    .WithName("Enforcement")
    .Produces<EnforcementView>();

// Notification channels (ADR 0016, TOBS-29, design 7.5): editable per-channel config, send-test, and the routing
// matrix. AdministerInstance only. Secrets are masked out of the view; the persisted ChannelSettings document is
// the source of truth shared with the evaluator's live dispatch.
async Task<(EnforcementMode Mode, ChannelSettings Settings)> LoadChannelsAsync(IQuerySession session, CancellationToken ct)
{
    // Channels are instance-wide: the effective mode is the instance's, resolved with no project (ADR 0002).
    var instance = await session.LoadAsync<InstanceSettings>(InstanceSettings.SingletonId, ct) ?? new InstanceSettings();
    var mode = EnforcementResolver.Resolve(instance, projectMode: null);
    var settings = await session.LoadAsync<ChannelSettings>(ChannelSettings.SingletonId, ct) ?? new ChannelSettings();
    return (mode, settings);
}

api.MapGet("/channels", async (HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.AdministerInstance, ct);
        if (denied is not null)
            return denied;
        await using var session = docs.QuerySession();
        var (mode, settings) = await LoadChannelsAsync(session, ct);
        return Results.Ok(ChannelMapper.Build(settings, mode));
    })
    .WithName("Channels")
    .Produces<ChannelsView>()
    .Produces(StatusCodes.Status403Forbidden);

// Save per-channel config. A blank secret keeps the stored one (ADR 0016). Every supplied value is validated first
// and a channel cannot be enabled unless it would be configured; any failure is a 400 ValidationProblem keyed by
// field (smtp.host, slack.webhookUrl, ...) and nothing is saved (TOBS-148). Outside advisory mode a write that would
// enable a reachback channel or give it a new destination is refused the same way (ADR 0002, TOBS-215).
api.MapPut("/channels/config", async (ChannelConfigUpdate body, HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.AdministerInstance, ct);
        if (denied is not null)
            return denied;
        await using var session = docs.LightweightSession();
        var (mode, settings) = await LoadChannelsAsync(session, ct);
        var errors = ChannelMapper.Validate(settings, body, mode);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors, title: "The channel configuration was not saved.");
        ChannelMapper.Apply(settings, body);
        session.Store(settings);
        await session.SaveChangesAsync(ct);
        return Results.Ok(ChannelMapper.Build(settings, mode));
    })
    .WithName("SaveChannelConfig")
    .Produces<ChannelsView>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Save the routing matrix: the given rows replace the stored matrix (ADR 0016). An alert kind or channel type this
// build does not know is a 400 ValidationProblem naming it (keyed rows[i].kind, rows[i].channels) and nothing is
// saved (TOBS-153), rather than being dropped from the saved matrix without a word.
api.MapPut("/channels/routing", async (RoutingUpdate body, HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.AdministerInstance, ct);
        if (denied is not null)
            return denied;
        var errors = ChannelMapper.ValidateRouting(body);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors, title: "The routing was not saved.");
        await using var session = docs.LightweightSession();
        var (mode, settings) = await LoadChannelsAsync(session, ct);
        ChannelMapper.ApplyRouting(settings, body);
        session.Store(settings);
        await session.SaveChangesAsync(ct);
        return Results.Ok(ChannelMapper.Build(settings, mode));
    })
    .WithName("SaveChannelRouting")
    .Produces<ChannelsView>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Send a test alert through one channel and record the outcome (ADR 0016). A refused reachback channel or an
// unconfigured one returns a test result with Ok=false rather than an error status, so the UI shows it inline.
api.MapPost("/channels/{type}/test", async (string type, HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.AdministerInstance, ct);
        if (denied is not null)
            return denied;
        if (!ChannelFactory.Types.Contains(type))
            return Results.NotFound();
        await using var session = docs.LightweightSession();
        var (mode, settings) = await LoadChannelsAsync(session, ct);

        if (ChannelFactory.IsReachback(type) && !ChannelMapper.ReachbackAllowed(mode))
            return Results.Ok(new ChannelTestView(DateTime.UtcNow, false, 0, ManualHealthSend.RefusedReason(mode)));
        if (!ChannelFactory.Configured(type, settings))
            return Results.Ok(new ChannelTestView(DateTime.UtcNow, false, 0, ManualHealthSend.NotConfiguredReason));

        // The same delivery as a manual health send (TOBS-103): a channel that throws or hits the client's own
        // timeout is a failed test with its reason, recorded below; only the caller's cancellation is raised.
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var alert = new AlertEvent(AlertKind.NewIssue, Guid.Empty, Guid.Empty, Guid.Empty, "test",
            "Test alert from tamp/observer", "Observer.TestAlert", 1, 0);
        var (delivery, ms) = await ManualHealthSend.DeliverAsync(
            type, mode, settings, alert, () => ChannelFactory.Build(type, settings, client)!, ct);
        var sent = delivery.Outcome == DeliveryOutcome.Sent;
        var result = new ChannelTestResult { AtUtc = DateTime.UtcNow, Ok = sent, Ms = ms, Error = sent ? null : delivery.Reason };
        settings.LastTest[type] = result;
        session.Store(settings);
        await session.SaveChangesAsync(ct);
        return Results.Ok(new ChannelTestView(result.AtUtc, result.Ok, result.Ms, result.Error));
    })
    .WithName("TestChannel")
    .Produces<ChannelTestView>()
    .Produces(StatusCodes.Status403Forbidden);

// Admission list (Users & roles). ManageUsers only.
api.MapGet("/users", async (HttpContext http, IAllowedIdentityStore allow, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ManageUsers, ct);
        if (denied is not null)
            return denied;
        var users = await allow.ListAsync(ct);
        return Results.Ok(users.Select(u => new UserView(u.Email, u.Role.ToString(), u.CreatedAtUtc)).ToList());
    })
    .WithName("ListUsers")
    .Produces<IReadOnlyList<UserView>>()
    .Produces(StatusCodes.Status403Forbidden);

api.MapPost("/users/allow", async (AllowUserRequest body, HttpContext http, IAllowedIdentityStore allow, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ManageUsers, ct);
        if (denied is not null)
            return denied;
        // A validation problem keyed by the field (TOBS-153), as every other refused input is, so the form can show it.
        if (string.IsNullOrWhiteSpace(body.Email))
            return ReadQuery.Check().Error("email", "email is required").Problem!;
        // No role admits a viewer. A given role must name one (TOBS-130): a number such as "7" would store a role
        // that grants nothing and lists as a bare number, and a mistyped name would silently admit a viewer.
        var role = Role.Viewer;
        if (!string.IsNullOrWhiteSpace(body.Role) && !EnumNames.TryParse(body.Role, out role))
            return ReadQuery.Check().Error("role", "role must be one of: " + string.Join(", ", EnumNames.Lower<Role>())).Problem!;
        await allow.AddAsync(body.Email, role, ct);
        return Results.Ok(new UserView(AllowedIdentity.Normalize(body.Email), role.ToString(), DateTimeOffset.UtcNow));
    })
    .WithName("AllowUser")
    .Produces<UserView>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Storage/health (what tiers this instance runs). AdministerInstance only. The API knows its read store and
// whether ClickHouse is configured; the write-side tiers live on the evaluator.
api.MapGet("/health/storage", async (HttpContext http, IAllowedIdentityStore allow, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.AdministerInstance, ct);
        if (denied is not null)
            return denied;
        return Results.Ok(new StorageHealth("postgres", storeTier, clickHouseConfigured));
    })
    .WithName("StorageHealth")
    .Produces<StorageHealth>()
    .Produces(StatusCodes.Status403Forbidden);

// Full Storage & health aggregation (ADR 0014, README 7.8): live Valkey + Postgres + pipeline + components.
// AdministerInstance only. Poll from the UI while the tab is visible.
// window = 1h (default) | 6h | 24h picks the history chart window (TOBS-33).
api.MapGet("/health/overview", async (
        HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, IObservabilityStore store, IHealthEventReader log,
        string? window, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.AdministerInstance, ct);
        if (denied is not null)
            return denied;
        if (!string.IsNullOrWhiteSpace(window) && !HealthLogic.IsWindow(window))
            return ReadQuery.Check().Error("window", "window must be one of: 1h, 6h, 24h").Problem!;
        // The startup selection, not the environment at request time (TOBS-75, as /health/storage does since TOBS-67).
        var view = await HealthReport.BuildAsync(connectionString, valkeyConn, storeTier, clickHouseConn, docs, store, window, ct);
        // The banner reflects every open warning in the health-event log (TOBS-147), so it never reads healthy above
        // an ongoing incident.
        var (status, message) = HealthLogic.WithOpenEvents((view.OverallStatus, view.OverallMessage), await HealthReport.OpenEventsAsync(log, ct));
        return Results.Ok(view with { OverallStatus = status, OverallMessage = message });
    })
    .WithName("HealthOverview")
    .Produces<HealthView>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// The persisted health-event log (TOBS-33, design 7.8): warnings with start and end, and retention purges, newest
// first. AdministerInstance only. hours = the window (default 24, at most 720); open events always show. Each event
// carries the alerts it raised with every channel's outcome (TOBS-101), read for exactly the events served, so the
// response stays bounded by the event cap.
api.MapGet("/health/events", async (
        HttpContext http, IAllowedIdentityStore allow, IHealthEventReader log, int? hours, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.AdministerInstance, ct);
        if (denied is not null)
            return denied;
        if (ReadQuery.Check().Positive("hours", hours).Problem is { } invalid)
            return invalid;
        var h = HealthEventViews.Hours(hours);
        var now = DateTimeOffset.UtcNow;
        var rows = await log.RecentAsync(now.AddHours(-h), HealthEventViews.MaxEvents, ct);
        var warnings = rows.Where(r => r.Severity != "info").Select(r => r.Id).ToList();
        var alerts = await log.AlertsAsync(warnings, ct);
        return Results.Ok(HealthEventViews.Build(rows, healthWatch, h, now, alerts));
    })
    .WithName("HealthEvents")
    .Produces<HealthEventsView>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Send one health event to one channel on demand (the panel's "send to a channel" action). Same rules as the
// channel send-test: a reachback channel is refused under enforcing/locked, an unconfigured one says so. The
// result comes back as a test result so the UI shows it inline; the routing matrix is not consulted, since the
// admin picked the channel. Every attempt on a known event and channel is recorded in the alert history as a manual
// alert linked to the event, with that channel's outcome and the caller's email (TOBS-102), so the event log lists it;
// a recording failure is logged and the result still returned, as the dispatcher does for the watcher's alerts.
api.MapPost("/health/events/{id:long}/send/{type}", async (
        long id, string type, HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, IHealthEventReader log,
        IAlertRecorder recorder, ILogger<HealthWatcher> logger, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.AdministerInstance, ct);
        if (denied is not null)
            return denied;
        if (!ChannelFactory.Types.Contains(type))
            return Results.NotFound();
        if (await log.GetAsync(id, ct) is not { } row)
            return Results.NotFound();
        await using var session = docs.QuerySession();
        var (mode, settings) = await LoadChannelsAsync(session, ct);

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var alert = AlertEvent.ForHealth(HealthWatcher.Alert(row));
        var firedAt = DateTimeOffset.UtcNow;
        var (delivery, ms) = await ManualHealthSend.DeliverAsync(
            type, mode, settings, alert, () => ChannelFactory.Build(type, settings, client)!, ct);
        try
        {
            await recorder.RecordAsync([ManualHealthSend.Record(alert, firedAt, delivery, http.User.Email())], ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Recording the manual send of health event {EventId} to {Channel} failed", id, type);
        }
        return Results.Ok(ManualHealthSend.View(delivery, DateTime.UtcNow, ms));
    })
    .WithName("SendHealthEvent")
    .Produces<ChannelTestView>()
    .Produces(StatusCodes.Status403Forbidden)
    .Produces(StatusCodes.Status404NotFound);

// Latency percentiles for a project window (read interface, ADR 0006). Guarded by ViewTraces at the project
// scope through the chokepoint (ADR 0013). Narrowed by the filter bar's environment and version (TOBS-141).
api.MapGet("/projects/{projectId:guid}/latency", async (
        Guid projectId,
        long start,
        long end,
        Guid? service,
        Guid? environment,
        Guid? version,
        HttpContext http,
        IAllowedIdentityStore allow,
        IObservabilityStore store,
        IScopeCatalog catalog,
        CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewTraces, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Window(start, end);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;

        var result = await store.GetLatencyPercentilesAsync(
            new SpanQuery(projectId, new TimeWindow(start, end), service, scope.EnvironmentId, scope.VersionId), ct);
        return Results.Ok(result);
    })
    .WithName("ProjectLatency")
    .Produces<LatencyPercentiles>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status401Unauthorized)
    .Produces(StatusCodes.Status403Forbidden);

// Span volume + error time series over the window, bucketed (TOBS-25). Drives the overview error-rate chart
// and request/error sparklines. Narrowed by the filter bar's environment and version, which the rollup is keyed by
// (TOBS-161). ViewTraces.
api.MapGet("/projects/{projectId:guid}/series", async (
        Guid projectId, long start, long end, Guid? service, int? buckets, Guid? environment, Guid? version,
        HttpContext http, IAllowedIdentityStore allow, IObservabilityStore store, IScopeCatalog catalog, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewTraces, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Window(start, end).Buckets(buckets);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        var series = await store.GetSpanSeriesAsync(
            new SpanQuery(projectId, new TimeWindow(start, end), service, scope.EnvironmentId, scope.VersionId), buckets ?? 48, ct);
        return Results.Ok(series);
    })
    .WithName("ProjectSeries")
    .Produces<IReadOnlyList<SeriesBucket>>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Per-Issue occurrence series + session counts over the window (TOBS-25). Drives per-issue sparklines and
// session counts on the Issues list and Overview. Narrowed by the filter bar's environment and version: the occurrences
// and sessions there (TOBS-161). ViewErrors.
api.MapGet("/projects/{projectId:guid}/issues/series", async (
        Guid projectId, long start, long end, int? buckets, Guid? environment, Guid? version,
        HttpContext http, IAllowedIdentityStore allow, IObservabilityStore store, IScopeCatalog catalog, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Window(start, end).Buckets(buckets);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        var series = await store.GetIssueSeriesAsync(
            projectId, new TimeWindow(start, end), buckets ?? 24, scope.EnvironmentId, scope.VersionId, ct);
        return Results.Ok(series);
    })
    .WithName("IssueSeries")
    .Produces<IReadOnlyList<IssueSeries>>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Distinct sessions that hit any Issue over the window (TOBS-140): the Overview's "sessions hit an error". Not the sum
// of the per-Issue session counts above, which counts a session once per Issue it hit. Sessions is null when the
// storage tier cannot answer. Narrowed by the filter bar's environment and version (TOBS-161). ViewErrors.
api.MapGet("/projects/{projectId:guid}/issues/sessions", async (
        Guid projectId, long start, long end, Guid? environment, Guid? version,
        HttpContext http, IAllowedIdentityStore allow, IObservabilityStore store, IScopeCatalog catalog, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Window(start, end);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        return Results.Ok(new IssueSessionCount(await store.GetIssueSessionCountAsync(
            projectId, new TimeWindow(start, end), scope.EnvironmentId, scope.VersionId, ct)));
    })
    .WithName("IssueSessionCount")
    .Produces<IssueSessionCount>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Top operations by frequency with error counts over the window (read interface, ADR 0006). Narrowed by the filter
// bar's environment and version (TOBS-161).
api.MapGet("/projects/{projectId:guid}/operations", async (
        Guid projectId,
        long start,
        long end,
        Guid? service,
        int? limit,
        Guid? environment,
        Guid? version,
        HttpContext http,
        IAllowedIdentityStore allow,
        IObservabilityStore store,
        IScopeCatalog catalog,
        CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewTraces, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Window(start, end).Positive("limit", limit);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;

        var result = await store.GetTopOperationsAsync(
            new SpanQuery(projectId, new TimeWindow(start, end), service, scope.EnvironmentId, scope.VersionId), limit ?? 10, ct);
        return Results.Ok(result);
    })
    .WithName("ProjectOperations")
    .Produces<IReadOnlyList<OperationStat>>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status401Unauthorized)
    .Produces(StatusCodes.Status403Forbidden);

// Top operations with p95 latency and a per-operation call-volume series over the window (TOBS-25). Drives the
// Overview operations table's p95 column and per-op calls sparkline. Narrowed by the filter bar's environment and
// version (TOBS-161). ViewTraces.
api.MapGet("/projects/{projectId:guid}/operations/series", async (
        Guid projectId, long start, long end, Guid? service, int? buckets, int? limit, Guid? environment, Guid? version,
        HttpContext http, IAllowedIdentityStore allow, IObservabilityStore store, IScopeCatalog catalog, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewTraces, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Window(start, end).Buckets(buckets).Positive("limit", limit);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        var result = await store.GetOperationSeriesAsync(
            new SpanQuery(projectId, new TimeWindow(start, end), service, scope.EnvironmentId, scope.VersionId),
            buckets ?? 24, limit ?? 10, ct);
        return Results.Ok(result);
    })
    .WithName("ProjectOperationSeries")
    .Produces<IReadOnlyList<OperationSeries>>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Latest value per (metric name, service) over the window (TOBS-43). Drives the live gauge value and
// per-service up/down tiles. Narrowed by the filter bar's environment and version (TOBS-141). ViewTraces.
api.MapGet("/projects/{projectId:guid}/metrics", async (
        Guid projectId, long start, long end, Guid? environment, Guid? version,
        HttpContext http, IAllowedIdentityStore allow, IObservabilityStore store, IScopeCatalog catalog, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewTraces, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Window(start, end);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        var latest = await store.GetLatestMetricsAsync(
            projectId, new TimeWindow(start, end), scope.EnvironmentId, scope.VersionId, ct);
        return Results.Ok(latest);
    })
    .WithName("ProjectMetrics")
    .Produces<IReadOnlyList<MetricLatest>>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Dense per-bucket last value of a named gauge over the window (TOBS-43). Drives the gauge sparkline. Narrowed by
// the filter bar's environment and version (TOBS-141).
api.MapGet("/projects/{projectId:guid}/metrics/series", async (
        Guid projectId, long start, long end, string name, Guid? service, int? buckets, Guid? environment, Guid? version,
        HttpContext http, IAllowedIdentityStore allow, IObservabilityStore store, IScopeCatalog catalog, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewTraces, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Window(start, end).Buckets(buckets);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        var series = await store.GetMetricSeriesAsync(
            projectId, name, new TimeWindow(start, end), buckets ?? 48, service, scope.EnvironmentId, scope.VersionId, ct);
        return Results.Ok(series);
    })
    .WithName("ProjectMetricSeries")
    .Produces<IReadOnlyList<MetricBucket>>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// The correlation walk: all spans and logs sharing a trace id within a project (read interface, ADR 0006). A trace
// with nothing stored under it is a 404 (TOBS-146), not an empty trace the UI would draw as a healthy one.
api.MapGet("/projects/{projectId:guid}/traces/{traceId}", async (
        Guid projectId,
        string traceId,
        HttpContext http,
        IAllowedIdentityStore allow,
        IObservabilityStore store,
        CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewTraces, ct);
        if (denied is not null)
            return denied;

        var result = await store.GetTraceAsync(projectId, traceId, ct);
        if (result.Spans.Count == 0 && result.Logs.Count == 0)
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "trace not found");
        return Results.Ok(result);
    })
    .WithName("ProjectTrace")
    .Produces<TraceView>()
    .Produces(StatusCodes.Status401Unauthorized)
    .Produces(StatusCodes.Status403Forbidden);

// Session list: the metadata index that answers "which session is worth replaying?" (ADR 0010). ViewReplay. The
// filter bar's environment and version (TOBS-141) keep the sessions whose capture stamped that environment name and
// version string (a session carries the labels, not the entities). A limit above the most one read returns
// (TOBS-176) is refused, not silently served at the cap.
api.MapGet("/projects/{projectId:guid}/sessions", async (
        Guid projectId,
        int? limit,
        Guid? environment,
        Guid? version,
        HttpContext http,
        IAllowedIdentityStore allow,
        IReplaySessionStore sessions,
        IObservabilityStore store,
        IScopeCatalog catalog,
        CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewReplay, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Between("limit", limit, 1, IReplaySessionStore.MaxListLimit);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;

        return Results.Ok(await SessionViews.ListAsync(
            projectId, limit ?? 50, sessions, store, await SessionViews.FilterForAsync(scope, projectId, catalog, ct), ct));
    })
    .WithName("ListReplaySessions")
    .Produces<IReadOnlyList<SessionListItem>>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status401Unauthorized)
    .Produces(StatusCodes.Status403Forbidden);

// One session's metadata + its correlated server errors (TOBS-30): header pills, issue/trace links and the
// timeline's server-error marks. ViewReplay.
api.MapGet("/projects/{projectId:guid}/sessions/{sessionId}", async (
        Guid projectId,
        string sessionId,
        HttpContext http,
        IAllowedIdentityStore allow,
        IReplaySessionStore sessions,
        IObservabilityStore store,
        IIssueStore issues,
        CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewReplay, ct);
        if (denied is not null)
            return denied;

        var view = await SessionViews.DetailAsync(projectId, sessionId, sessions, store, issues, ct);
        return view is null ? Results.NotFound() : Results.Ok(view);
    })
    .WithName("ReplaySessionDetail")
    .Produces<SessionDetailView>()
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status401Unauthorized)
    .Produces(StatusCodes.Status403Forbidden);

// Replay payload: merge the session's stored chunks into one rrweb-events array for the player (ADR 0010). A session
// id that is not a UUID (the only ids the front door accepts) or one with nothing stored is a 404 (TOBS-146), as the
// session detail is.
api.MapGet("/projects/{projectId:guid}/sessions/{sessionId}/events", async (
        Guid projectId,
        string sessionId,
        HttpContext http,
        IAllowedIdentityStore allow,
        IReplayBlobStore blobs,
        CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewReplay, ct);
        if (denied is not null)
            return denied;
        if (!Guid.TryParse(sessionId, out _))
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "session not found");

        var chunks = await blobs.ReadChunksAsync(projectId, sessionId, ct);
        if (chunks.Count == 0)
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "session not found");
        using var ms = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartArray();
            foreach (var chunk in chunks)
            {
                using var doc = JsonDocument.Parse(chunk);
                foreach (var element in doc.RootElement.EnumerateArray())
                    element.WriteTo(writer);
            }
            writer.WriteEndArray();
        }
        return Results.Bytes(ms.ToArray(), "application/json");
    })
    .WithName("ReplaySessionEvents")
    .Produces(StatusCodes.Status200OK, contentType: "application/json")
    .ProducesProblem(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status401Unauthorized)
    .Produces(StatusCodes.Status403Forbidden);

// Issues: the error-grouping surface (ADR 0015). ViewErrors. `q` is the list's query grammar (TOBS-32:
// is:/service:/version:/area:/env:/id: + ISS-n + free text, see IssueQueryParser; area: matches triage tags, falling back to the
// service namespace for untagged issues, TOBS-72), evaluated in the store so it reaches every issue; `sort` is last|first|events. A malformed query is a 400 naming the bad term, never half-applied.
// `environment` and `version` are the filter bar's scope by id (TOBS-141): an issue with an occurrence in that environment,
// affected by that version. They AND with the query's env: and version: terms. In an Environment scope an issue's count
// is its events there, and sort=events ranks by those (TOBS-161).
api.MapGet("/projects/{projectId:guid}/issues", async (
        Guid projectId, string? status, Guid? service, int? limit, string? q, string? sort, Guid? environment, Guid? version,
        HttpContext http, IAllowedIdentityStore allow, IIssueStore issues, IDocumentStore docs, IObservabilityStore store,
        IScopeCatalog catalog, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Status(status, out var st).Positive("limit", limit);
        var terms = IssueQueryParser.Parse(q);
        if (!terms.IsValid)
            check.Errors("q", terms.Errors);
        if (!IssueQueryParser.TryParseSort(sort, out var order))
            check.Error("sort", "sort must be one of: last, first, events");
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        var catalogTerms = await IssueQueryResolver.LoadCatalogAsync(docs, projectId, terms, ct);
        var scoped = await IssueQueryResolver.ScopeWithCountsAsync(
            IssueQueryResolver.Resolve(
                projectId, terms, catalogTerms.Services, catalogTerms.Versions, st, service, order, limit ?? 100, catalogTerms.Areas),
            IssueQueryResolver.EnvironmentIds(terms, catalogTerms.Environments), scope, store, ct);
        // With the version strings (TOBS-147), so the list shows 1.3.0 rather than the version's sequence number.
        return Results.Ok(await IssueListItems.WithVersionsAsync(
            projectId, await IssueQueryResolver.QueryAsync(scoped, issues, ct), docs, ct, scoped.Counts));
    })
    .WithName("ListIssues")
    .Produces<IReadOnlyList<IssueListItem>>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

api.MapOverviewEndpoints();

// One Issue, addressed by its id or by its short number in the project (TOBS-65): /issues/ISS-1042 resolves within
// the project in the path, so a pasted short link works. Anything that is neither is a 404, never a 400, as an
// unknown id would be.
api.MapGet("/projects/{projectId:guid}/issues/{issueId}", async (
        Guid projectId, string issueId,
        HttpContext http, IAllowedIdentityStore allow, IIssueStore issues, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        var issue = Guid.TryParse(issueId, out var id) ? await issues.GetAsync(projectId, id, ct)
            : IssueShortId.TryParse(issueId, out var shortId) ? await issues.GetByShortIdAsync(projectId, shortId, ct)
            : null;
        return issue is null ? Results.NotFound() : Results.Ok(issue);
    })
    .WithName("GetIssue")
    .Produces<Issue>()
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// Resolve an Issue by its grouping fingerprint (TOBS-28): lets the trace view link an error span's
// exception to its Issue (spans carry the fingerprint, not the issue id). Fingerprint is a query param so
// any hash/base64 content passes without route-encoding surprises. ViewErrors.
api.MapGet("/projects/{projectId:guid}/issues/by-fingerprint", async (
        Guid projectId, string fingerprint,
        HttpContext http, IAllowedIdentityStore allow, IIssueStore issues, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        if (string.IsNullOrWhiteSpace(fingerprint))
            return ReadQuery.Check().Error("fingerprint", "fingerprint is required").Problem!;
        var issue = await issues.GetByFingerprintAsync(projectId, fingerprint, ct);
        return issue is null ? Results.NotFound() : Results.Ok(issue);
    })
    .WithName("GetIssueByFingerprint")
    .Produces<Issue>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// Issue counts by status (the Issues tab badges + Overview open-issue tile). ViewErrors. `environment` and `version`
// scope the counts to the Issues the scoped list shows (TOBS-141).
api.MapGet("/projects/{projectId:guid}/issues/counts", async (
        Guid projectId, Guid? environment, Guid? version,
        HttpContext http, IAllowedIdentityStore allow, IIssueStore issues, IObservabilityStore store, IScopeCatalog catalog,
        CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check();
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        var c = scope == ReadScope.All
            ? await issues.CountByStatusAsync(projectId, ct)
            : await issues.CountByStatusAsync(
                await IssueQueryResolver.ScopeAsync(new IssueFilter(projectId), null, scope, store, ct), ct);
        int N(IssueStatus s) => c.GetValueOrDefault(s);
        return Results.Ok(new IssueCounts(
            N(IssueStatus.Unresolved), N(IssueStatus.Regressed), N(IssueStatus.Resolved), N(IssueStatus.Ignored), c.Values.Sum()));
    })
    .WithName("IssueCounts")
    .Produces<IssueCounts>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Correlation walk (ADR 0014): from an Issue to its latest occurrence's trace, logs-on-trace and session
// replay. The product centerpiece; the occurrence is linked by the fingerprint stamped at ingest.
api.MapGet("/projects/{projectId:guid}/issues/{issueId:guid}/correlation", async (
        Guid projectId, Guid issueId,
        HttpContext http, IAllowedIdentityStore allow,
        IIssueStore issues, IObservabilityStore store, IReplaySessionStore replays, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        var issue = await issues.GetAsync(projectId, issueId, ct);
        if (issue is null)
            return Results.NotFound();

        var occ = await store.GetLatestOccurrenceAsync(projectId, issue.Fingerprint, ct);
        var view = await CorrelationBuilder.BuildAsync(
            projectId, occ, issue.Id, issue.ErrorType ?? issue.Title, issue.ShortId, store, replays, ct);
        return Results.Ok(view);
    })
    .WithName("IssueCorrelation")
    .Produces<CorrelationView>()
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// Stack trace of an Issue's latest occurrence (TOBS-27). Parses the captured exception.stacktrace into frames and
// de-minifies browser frames against the source maps uploaded for that occurrence's release (ADR 0017).
api.MapGet("/projects/{projectId:guid}/issues/{issueId:guid}/stacktrace", async (
        Guid projectId, Guid issueId, HttpContext http, IAllowedIdentityStore allow,
        IIssueStore issues, IObservabilityStore store, IDocumentStore docs, ISymbolicator symbolicator, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        var issue = await issues.GetAsync(projectId, issueId, ct);
        if (issue is null)
            return Results.NotFound();
        var ex = await store.GetLatestExceptionAsync(projectId, issue.Fingerprint, ct);
        ReleaseScope? release = null;
        if (!string.IsNullOrEmpty(ex?.Stacktrace))
        {
            await using var session = docs.QuerySession();
            release = await StackTraceSymbolication.ResolveReleaseAsync(projectId, issue, ex, session, ct);
        }
        return Results.Ok(await StackTraceSymbolication.BuildAsync(
            ex?.Type ?? issue.ErrorType, ex?.Message ?? issue.Title, ex?.Stacktrace, release, symbolicator, ct));
    })
    .WithName("IssueStackTrace")
    .Produces<StackTraceView>()
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// Source-map upload for one generated file of a release (ADR 0017). The body is the map JSON itself; uploading
// the same file again replaces it. Editor+ (EditCapturePolicy is the Editor-tier verb today),
// or a mapped CI machine identity for its listed projects (ADR 0019).
api.MapPut("/projects/{projectId:guid}/versions/{versionId:guid}/symbols", async (
        Guid projectId, Guid versionId, [Microsoft.AspNetCore.Mvc.FromQuery] string file,
        HttpContext http, IAllowedIdentityStore allow, SymbolUploadClients uploadClients, ISymbolUploadTargets targets,
        ISymbolArtifactStore artifacts, SymbolLimits limits, CancellationToken ct) =>
    {
        // Humans: the Editor capability, unchanged. CI machine identities (ADR 0019): only a mapped client id, and
        // only for a project its mapping lists. SaveAsync then refuses a version outside the route's project.
        var denied = await HttpAuthorization.RequireSymbolUploadAsync(http, allow, uploadClients, targets, projectId, ct);
        if (denied is not null)
            return denied;
        // The body is read here, after the caller is admitted, against the upload cap (TOBS-80), rather than bound
        // as a JSON parameter: binding would buffer it before any check and keep a parsed copy besides the text.
        var (map, error) = await SymbolUpload.ReadBodyAsync(http.Request, limits.MaxUploadBytes, ct);
        if (error is not null)
            return error;
        var version = await targets.FindVersionAsync(versionId, ct);
        return await SymbolUpload.SaveAsync(projectId, version, file, map!, artifacts, SymbolUpload.Uploader(http.User), ct);
    })
    // The only endpoint that admits machine identities; every other /api route refuses them at admission.
    .AllowSymbolUploadClients()
    .WithName("UploadSourceMap")
    .Accepts<JsonElement>("application/json")
    .Produces<SymbolArtifactView>()
    .ProducesProblem(StatusCodes.Status400BadRequest)
    .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
    .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// Delete the map stored for one generated file of a release (TOBS-70). Same gating as upload (Editor+).
api.MapDelete("/projects/{projectId:guid}/versions/{versionId:guid}/symbols", async (
        Guid projectId, Guid versionId, [Microsoft.AspNetCore.Mvc.FromQuery] string file,
        HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, ISymbolArtifactStore artifacts, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.EditCapturePolicy, ct);
        if (denied is not null)
            return denied;
        ServiceVersion? version;
        await using (var session = docs.QuerySession())
            version = await session.LoadAsync<ServiceVersion>(versionId, ct);
        return await SymbolUpload.DeleteAsync(projectId, version, file, artifacts, ct);
    })
    .WithName("DeleteSourceMap")
    .Produces(StatusCodes.Status204NoContent)
    .ProducesProblem(StatusCodes.Status400BadRequest)
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// The Symbols settings page (TOBS-70): every release of the project with the maps uploaded for it. Viewing is for
// any admitted user (every role holds ViewErrors, the capability the stack-trace panel that links here uses).
api.MapGet("/projects/{projectId:guid}/symbols", async (
        Guid projectId, HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs, ISymbolArtifactStore artifacts, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        IReadOnlyList<ServiceVersion> versions;
        IReadOnlyList<Service> services;
        await using (var session = docs.QuerySession())
        {
            versions = await session.Query<ServiceVersion>().Where(v => v.ProjectId == projectId).ToListAsync(ct);
            services = await session.Query<Service>().Where(s => s.ProjectId == projectId).ToListAsync(ct);
        }
        return Results.Ok(await SymbolsSettings.OverviewAsync(projectId, versions, services, artifacts, ct));
    })
    .WithName("ListSymbols")
    .Produces<SymbolsOverview>()
    .Produces(StatusCodes.Status403Forbidden);

// Scripts a release's captured stack traces reference that have no map (TOBS-70), read through the store
// abstraction; Known=false when the configured tier cannot answer.
api.MapGet("/projects/{projectId:guid}/versions/{versionId:guid}/symbols/missing", async (
        Guid projectId, Guid versionId, HttpContext http, IAllowedIdentityStore allow, IDocumentStore docs,
        IObservabilityStore store, ISymbolArtifactStore artifacts, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        ServiceVersion? version;
        await using (var session = docs.QuerySession())
            version = await session.LoadAsync<ServiceVersion>(versionId, ct);
        var view = await SymbolsSettings.MissingAsync(projectId, version, store, artifacts, ct);
        return view is null ? Results.NotFound() : Results.Ok(view);
    })
    .WithName("MissingSymbols")
    .Produces<MissingScriptsView>()
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// Correlation anchored on a trace (the trace page's reverse link back to the issue + session). ViewTraces. A trace
// with no error occurrence and nothing stored under it is a 404 (TOBS-153), as the trace read is, not an empty walk.
api.MapGet("/projects/{projectId:guid}/traces/{traceId}/correlation", async (
        Guid projectId, string traceId,
        HttpContext http, IAllowedIdentityStore allow,
        IIssueStore issues, IObservabilityStore store, IReplaySessionStore replays, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewTraces, ct);
        if (denied is not null)
            return denied;
        var occ = await store.GetLatestOccurrenceByTraceAsync(projectId, traceId, ct);
        var (issueId, errorType, issueShortId) = await ResolveIssue(issues, projectId, occ, ct);
        // With no error occurrence the walk still anchors on the trace, with no error step (TOBS-147).
        var view = await CorrelationBuilder.BuildAsync(
            projectId, occ ?? CorrelationBuilder.Anchor(traceId: traceId), issueId, errorType, issueShortId, store, replays, ct,
            hasError: occ is not null);
        if (occ is null && view.Trace is null && view.Logs is null)
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "trace not found");
        return Results.Ok(view);
    })
    .WithName("TraceCorrelation")
    .Produces<CorrelationView>()
    .ProducesProblem(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// Correlation anchored on a session (the replay page's reverse link back to the issue + trace). ViewReplay. A session
// with no error occurrence and no recording is a 404 (TOBS-153), as the session detail is, not an empty walk.
api.MapGet("/projects/{projectId:guid}/sessions/{sessionId}/correlation", async (
        Guid projectId, string sessionId,
        HttpContext http, IAllowedIdentityStore allow,
        IIssueStore issues, IObservabilityStore store, IReplaySessionStore replays, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewReplay, ct);
        if (denied is not null)
            return denied;
        var occ = await store.GetLatestOccurrenceBySessionAsync(projectId, sessionId, ct);
        var (issueId, errorType, issueShortId) = await ResolveIssue(issues, projectId, occ, ct);
        // Even with no error occurrence, the walk still anchors on the session so the replay card renders, with no
        // error step (TOBS-147).
        var view = await CorrelationBuilder.BuildAsync(
            projectId, occ ?? CorrelationBuilder.Anchor(sessionId: sessionId), issueId, errorType, issueShortId, store, replays, ct,
            hasError: occ is not null);
        if (occ is null && view.Replay is not { Available: true })
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "session not found");
        return Results.Ok(view);
    })
    .WithName("SessionCorrelation")
    .Produces<CorrelationView>()
    .ProducesProblem(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// The occurrence's Issue, with its short number (TOBS-98) so the walk's Error card can show and link ISS-n.
static async Task<(Guid? IssueId, string? ErrorType, long? IssueShortId)> ResolveIssue(
    IIssueStore issues, Guid projectId, IssueOccurrence? occ, CancellationToken ct)
{
    if (occ?.Fingerprint is not { } fp)
        return (null, null, null);
    var issue = await issues.GetByFingerprintAsync(projectId, fp, ct);
    return issue is null ? (null, null, null) : (issue.Id, issue.ErrorType ?? issue.Title, issue.ShortId);
}

// Issue triage (resolve / reopen / ignore). Editor+ (EditCapturePolicy is the Editor-tier verb today). Machine
// identities are refused here like on every route except the source-map upload (ADR 0019).
api.MapPost("/projects/{projectId:guid}/issues/{issueId:guid}/status", async (
        Guid projectId, Guid issueId, IssueStatusRequest body,
        HttpContext http, IAllowedIdentityStore allow, IIssueStore issues, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.EditCapturePolicy, ct);
        if (denied is not null)
            return denied;
        // A status by name only, parsed as the list's ?status= filter parses it (TOBS-130): a number such as "7" is
        // refused rather than stored as a status no view lists.
        if (!ReadQuery.TryParseIssueStatus(body.Status, out var st))
            return ReadQuery.Check().Error("status", "status must be one of: unresolved, resolved, ignored").Problem!;
        // Regressed is derived: only the evaluator sets it, when a resolved Issue recurs in a later version.
        if (st == IssueStatus.Regressed)
            return ReadQuery.Check().Error("status", "status 'regressed' is set by the evaluator and cannot be set directly").Problem!;
        var ok = await issues.SetStatusAsync(projectId, issueId, st, body.ResolvedInVersionSequence, ct);
        return ok ? Results.NoContent() : Results.NotFound();
    })
    .WithName("SetIssueStatus")
    .Produces(StatusCodes.Status204NoContent)
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status404NotFound)
    .Produces(StatusCodes.Status403Forbidden);

// Logs explorer (read interface, ADR 0006; TOBS-38). ViewLogs. Optional filters narrow the window scan:
// service/environment/version entity refs (environment and version must be the project's, TOBS-141), minimum
// severity, logger category, free-text body search, and the trace/session correlation keys. Newest first, `limit` per
// page (default 200, at most 1000). A full page carries `nextCursor`, the opaque (time, id) of its last row (TOBS-150):
// sent back as `cursor` it loads the rows strictly older than that row, so rows sharing the boundary's nanosecond are
// neither skipped nor repeated.
api.MapGet("/projects/{projectId:guid}/logs", async (
        Guid projectId, long start, long end, Guid? service, int? minSeverity, int? limit,
        string? category, string? q, Guid? environment, Guid? version, string? traceId, string? sessionId, string? cursor,
        HttpContext http, IAllowedIdentityStore allow, IObservabilityStore store, IScopeCatalog catalog, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewLogs, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Window(start, end).Positive("limit", limit).Severity(minSeverity)
            .LogPageCursor(cursor, out var before);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        var size = Math.Min(limit ?? 200, LogCursors.MaxPage);
        var logs = await store.GetLogsAsync(
            new LogQuery(projectId, new TimeWindow(start, end), service, minSeverity, size,
                Category: category, Search: q, EnvironmentId: scope.EnvironmentId, VersionId: scope.VersionId,
                TraceId: traceId, SessionId: sessionId, Before: before), ct);
        var next = logs.Count >= size ? LogCursors.Page(LogKey.Of(logs[^1])) : null;
        return Results.Ok(new LogPageView(logs, next));
    })
    .WithName("ProjectLogs")
    .Produces<LogPageView>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Live tail (TOBS-38, TOBS-150). ViewLogs. Pull-based: the client polls with `cursor` = the previous poll's cursor
// (none on the first) and gets the logs RECEIVED since, oldest received first, plus the next cursor. Received order,
// not event time, so a row that arrives late with an old timestamp still shows. The cursor trails "now" by a short
// settle window (LogTail), so a row that becomes readable a moment late is served too; the client drops repeats by
// id. A cursor more than LogTail.MaxBehind (15 minutes) old resumes at that bound instead (TOBS-174): a tail is live,
// and the rows received before it are the explorer's to page through. No persistent connection (SSE/WebSocket) -- a
// plain polled GET survives the air-gap / CF-Access front door and reconnects for free. The same narrowing filters as /logs apply so a tail can follow one service/category/search, and
// the filter bar's environment and version (TOBS-141).
api.MapGet("/projects/{projectId:guid}/logs/tail", async (
        Guid projectId, string? cursor, Guid? service, int? minSeverity, int? limit,
        string? category, string? q, Guid? environment, Guid? version,
        HttpContext http, IAllowedIdentityStore allow, IObservabilityStore store, IScopeCatalog catalog, TimeProvider clock,
        CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewLogs, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Positive("limit", limit).Severity(minSeverity).LogTailCursor(cursor, out var after);
        var scope = await ReadScope.ResolveAsync(catalog, projectId, environment, version, check, ct);
        if (check.Problem is { } invalid)
            return invalid;
        var now = clock.GetUtcNow();
        var from = LogTail.Resume(after, now);
        var size = Math.Min(limit ?? 200, LogCursors.MaxPage);
        var page = await store.TailLogsAsync(
            new LogTailQuery(projectId, from, service, minSeverity, size, Category: category, Search: q,
                EnvironmentId: scope.EnvironmentId, VersionId: scope.VersionId), ct);
        return Results.Ok(new LogTailView(page.Logs, LogCursors.Tail(LogTail.Next(from, page, size, now))));
    })
    .WithName("ProjectLogsTail")
    .Produces<LogTailView>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// Alerts (ADR 0016). ViewErrors. Built-in rules fire on new/regressed issues today; spike/threshold/heartbeat rules
// are future work. History (TOBS-99) is the project's recorded alerts with each channel's outcome, newest first:
// limit (default 50, at most 200) per page, cursor = the previous page's nextCursor, before = only alerts fired
// before this instant.
api.MapGet("/projects/{projectId:guid}/alerts", async (
        Guid projectId, int? limit, string? cursor, DateTimeOffset? before,
        HttpContext http, IAllowedIdentityStore allow, IAlertHistoryReader history, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        var check = ReadQuery.Check().Positive("limit", limit);
        if (!AlertHistoryViews.ValidCursor(cursor))
            check.Error("cursor", "cursor is not one this endpoint returned");
        if (check.Problem is { } invalid)
            return invalid;
        var rules = new[]
        {
            new AlertRuleView("new-issue", "New issue", true),
            new AlertRuleView("regressed-issue", "Regressed issue", true),
        };
        var page = await history.ProjectAsync(projectId, AlertHistoryViews.Limit(limit), cursor, before, ct);
        return Results.Ok(new AlertsView(rules, page.History, page.NextCursor));
    })
    .WithName("ProjectAlerts")
    .Produces<AlertsView>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status403Forbidden);

// The latest alert recorded for one Issue (TOBS-99), for the issue detail's "Last alert". ViewErrors. Latest is null
// when none was recorded (or it aged out of the alert history's retention).
api.MapGet("/projects/{projectId:guid}/issues/{issueId:guid}/last-alert", async (
        Guid projectId, Guid issueId, HttpContext http, IAllowedIdentityStore allow, IAlertHistoryReader history, CancellationToken ct) =>
    {
        var denied = await HttpAuthorization.RequireAsync(http, allow, Capability.ViewErrors, ct);
        if (denied is not null)
            return denied;
        return Results.Ok(new IssueLastAlertView(issueId, await history.LatestForIssueAsync(projectId, issueId, ct)));
    })
    .WithName("IssueLastAlert")
    .Produces<IssueLastAlertView>()
    .Produces(StatusCodes.Status403Forbidden);

// Issue triage (assign, Area tags) and the issue-detail side reads (TOBS-26).
api.MapIssueTriage();

// The operator's manual capture trigger (TOBS-230): ask for a session to be recorded (ADR 0011), and the requests' state.
api.MapReplayCaptureRequests();

// An unmatched API, ingest or OpenAPI GET is a JSON 404 problem (TOBS-146), never the SPA's index.html with a 200: a
// client calling a route that does not exist (or an id that fails a route constraint) must see that it does not. These
// outrank the SPA fallback below by their literal prefix. GET and HEAD only, like the SPA fallback, so a real endpoint
// refusing the method or content type still answers 405 or 415; other unmatched methods are answered by
// UnmatchedPaths' middleware above. Because they accept GET and HEAD, the router picks them over its own 405 for a
// path real endpoints own only for other methods, so they answer that 405 with Allow themselves (TOBS-162).
// Anonymous on purpose, like the router's 405: an unauthenticated caller learns a 404, or which methods a path takes,
// which the anonymous OpenAPI document already lists.
foreach (var prefix in UnmatchedPaths.Prefixes)
{
    app.MapFallback(prefix + "/{**path}", UnmatchedPaths.Fallback)
        .WithMetadata(new HttpMethodMetadata([HttpMethods.Get, HttpMethods.Head]))
        .AllowAnonymous()
        .ExcludeFromDescription();
}

// Client-side routes (deep links into the SPA) fall back to index.html. API/ingest/openapi paths are answered
// above, so this only catches the SPA's own paths; it is a no-op when wwwroot is absent.
app.MapFallbackToFile("index.html");

await app.RunAsync();


/// <summary>Exposed so the test host (WebApplicationFactory) can boot the real pipeline.</summary>
public partial class Program;
