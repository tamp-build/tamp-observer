using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenTelemetry.Trace;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.ClickHouse;
using Tamp.Observer.Storage.DuckDb;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The API's floor configuration is environment variables only (Program.cs), read when the host boots. These
/// boot the real host under specific variables and assert what the wiring did with them: the storage-tier dial
/// and its refusal of a misconfiguration, the OIDC settings handed to the bearer scheme and the SPA, and the
/// self-telemetry project the SPA reports under. Environment variables are process-wide, so this collection
/// never runs alongside another.
/// </summary>
[Collection(EnvironmentCollection.Name)]
public sealed class StartupConfigTests
{
    [Fact]
    public void An_unknown_store_tier_refuses_to_boot()
    {
        using var env = new EnvScope(("OBSERVER_STORE", "flatfile"));
        using var app = new BareFactory();

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        Assert.Contains("OBSERVER_STORE 'flatfile'", Flatten(ex));
        Assert.Contains("postgres, duckdb, clickhouse", Flatten(ex));
    }

    [Theory]
    [InlineData(" ClickHouse ")]
    [InlineData("CLICKHOUSE")]
    public async Task The_store_tier_is_trimmed_and_matched_like_the_chart_reads_it(string value)
    {
        // TOBS-209: the chart trims and lower-cases api.store before it sets OBSERVER_STORE, and the API reads the
        // variable the same way, so a value the chart accepts is one the API accepts.
        using var env = new EnvScope(("OBSERVER_STORE", value), ("OBSERVER_CLICKHOUSE", "Host=127.0.0.1;Port=1"));
        using var app = new BareFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "admin");

        var health = await client.GetFromJsonAsync<StorageHealth>("/api/health/storage");

        Assert.IsType<ClickHouseObservabilityStore>(app.Services.GetRequiredService<IObservabilityStore>());
        Assert.Equal(new StorageHealth("postgres", "clickhouse", true), health);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t ")]
    public void The_clickhouse_tier_with_a_blank_connection_string_refuses_to_boot(string blank)
    {
        // TOBS-209: set but blank used to pass the check and fail on the first ClickHouse read instead.
        using var env = new EnvScope(("OBSERVER_STORE", "clickhouse"), ("OBSERVER_CLICKHOUSE", blank));
        using var app = new BareFactory();

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        Assert.Contains("OBSERVER_STORE=clickhouse requires OBSERVER_CLICKHOUSE", Flatten(ex));
    }

    [Fact]
    public async Task A_blank_clickhouse_connection_string_is_not_reported_as_configured()
    {
        using var env = new EnvScope(("OBSERVER_STORE", "duckdb"), ("OBSERVER_CLICKHOUSE", "  "));
        using var app = new BareFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "admin");

        var health = await client.GetFromJsonAsync<StorageHealth>("/api/health/storage");

        Assert.Equal(new StorageHealth("postgres", "duckdb", false), health);
    }

    [Fact]
    public async Task An_evaluator_sink_this_store_cannot_read_is_warned_about_at_startup()
    {
        // TOBS-209: the evaluator last reported writing ClickHouse, and this API reads Postgres through DuckDB.
        var logs = new StartupSchemaIntegrationTests.CapturingLoggerProvider();
        var report = new RetentionStatus { Sink = "clickhouse", LastRunAt = DateTimeOffset.Parse("2026-12-09T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture) };
        using var env = new EnvScope(("OBSERVER_STORE", "duckdb"), ("OBSERVER_CLICKHOUSE", null));
        using var app = new BareFactory(evaluatorReport: report, logs: logs);

        var check = app.Services.GetServices<IHostedService>().OfType<EvaluatorSinkStartupCheck>().Single();
        await check.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));

        var warning = Assert.Single(logs.Entries, e => e.Category == typeof(EvaluatorSinkStartupCheck).FullName);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, warning.Level);
        Assert.Contains("OBSERVER_SINK=clickhouse", warning.Message);
        Assert.Contains("OBSERVER_STORE=duckdb", warning.Message);
        Assert.Contains("invisible", warning.Message);
        Assert.IsType<DuckDbObservabilityStore>(app.Services.GetRequiredService<IObservabilityStore>()); // still serving
    }

    [Fact]
    public void The_clickhouse_tier_without_a_connection_string_refuses_to_boot()
    {
        using var env = new EnvScope(("OBSERVER_STORE", "clickhouse"), ("OBSERVER_CLICKHOUSE", null));
        using var app = new BareFactory();

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        Assert.Contains("OBSERVER_CLICKHOUSE", Flatten(ex));
    }

    [Fact]
    public async Task The_clickhouse_tier_reads_from_clickhouse_and_says_so()
    {
        using var env = new EnvScope(
            ("OBSERVER_STORE", "clickhouse"), ("OBSERVER_CLICKHOUSE", "Host=127.0.0.1;Port=1"));
        using var app = new BareFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "admin");

        var store = app.Services.GetRequiredService<IObservabilityStore>();
        var health = await client.GetFromJsonAsync<StorageHealth>("/api/health/storage");

        Assert.IsType<ClickHouseObservabilityStore>(store);
        Assert.Equal(new StorageHealth("postgres", "clickhouse", true), health);
    }

    [Fact]
    public async Task Storage_health_reports_the_tier_selected_at_startup()
    {
        // The read store is chosen once, at boot. Changing the environment afterwards must not change what the
        // storage health report claims the process is reading from (TOBS-67).
        using var env = new EnvScope(("OBSERVER_STORE", "duckdb"), ("OBSERVER_CLICKHOUSE", null));
        using var app = new BareFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "admin");
        _ = app.Services;

        Environment.SetEnvironmentVariable("OBSERVER_STORE", "clickhouse");
        Environment.SetEnvironmentVariable("OBSERVER_CLICKHOUSE", "Host=127.0.0.1;Port=1");
        var health = await client.GetFromJsonAsync<StorageHealth>("/api/health/storage");

        Assert.IsType<DuckDbObservabilityStore>(app.Services.GetRequiredService<IObservabilityStore>());
        Assert.Equal(new StorageHealth("postgres", "duckdb", false), health);
    }

    [Fact]
    public async Task Health_overview_reports_the_clickhouse_selection_made_at_startup()
    {
        // Same guarantee as the storage report (TOBS-67), for the full overview (TOBS-75). The database is the
        // unreachable test address, so the report degrades instead of touching a developer's local Postgres.
        using var env = new EnvScope(
            ("OBSERVER_STORE", "duckdb"), ("OBSERVER_CLICKHOUSE", null), ("OBSERVER_DB", ApiFactory.UnreachableDb));
        using var app = new BareFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "admin");
        _ = app.Services;

        Environment.SetEnvironmentVariable("OBSERVER_CLICKHOUSE", "Host=127.0.0.1;Port=1");
        var view = await client.GetFromJsonAsync<HealthView>("/api/health/overview");

        Assert.NotNull(view);
        Assert.False(view.Tiers.ClickHouse);
    }

    [Fact]
    public void The_duckdb_tier_reads_through_duckdb()
    {
        using var env = new EnvScope(("OBSERVER_STORE", "duckdb"));
        using var app = new BareFactory();

        Assert.IsType<DuckDbObservabilityStore>(app.Services.GetRequiredService<IObservabilityStore>());
    }

    [Fact]
    public async Task The_store_tier_matches_case_insensitively_and_reports_its_canonical_name()
    {
        // TOBS-137: the API and the evaluator read their tier dials the same way.
        using var env = new EnvScope(("OBSERVER_STORE", "DuckDB"), ("OBSERVER_CLICKHOUSE", null));
        using var app = new BareFactory();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "admin");

        var health = await client.GetFromJsonAsync<StorageHealth>("/api/health/storage");

        Assert.IsType<DuckDbObservabilityStore>(app.Services.GetRequiredService<IObservabilityStore>());
        Assert.Equal(new StorageHealth("postgres", "duckdb", false), health);
    }

    [Fact]
    public void A_blank_store_tier_reads_from_postgres()
    {
        using var env = new EnvScope(("OBSERVER_STORE", " "));
        using var app = new BareFactory();

        Assert.IsType<Storage.Postgres.MartenObservabilityStore>(app.Services.GetRequiredService<IObservabilityStore>());
    }

    [Fact]
    public void The_default_tier_reads_from_postgres()
    {
        using var env = new EnvScope(("OBSERVER_STORE", null));
        using var app = new BareFactory();

        Assert.IsType<Storage.Postgres.MartenObservabilityStore>(app.Services.GetRequiredService<IObservabilityStore>());
    }

    [Fact]
    public async Task Oidc_settings_reach_the_bearer_scheme_and_the_spa()
    {
        using var env = new EnvScope(
            ("OBSERVER_OIDC_AUTHORITY", "http://idp.test/realm"),
            ("OBSERVER_OIDC_AUDIENCE", "observer-api"),
            ("OBSERVER_OIDC_CLIENT_ID", "observer-spa"),
            ("OBSERVER_OIDC_ALLOW_HTTP", "1"));
        using var app = new BareFactory(instance: new InstanceSettings());
        using var client = app.CreateClient();

        var bearer = app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        var config = await client.GetFromJsonAsync<SpaConfig>("/config.json");

        Assert.Equal("http://idp.test/realm", bearer.Authority);
        Assert.Equal("observer-api", bearer.Audience);
        Assert.True(bearer.TokenValidationParameters.ValidateAudience);
        Assert.False(bearer.RequireHttpsMetadata);
        Assert.Equal("http://idp.test/realm", config!.OidcAuthority);
        Assert.Equal("observer-api", config.OidcAudience);
        Assert.Equal("observer-spa", config.OidcClientId);
    }

    [Fact]
    public async Task Without_oidc_settings_the_bearer_scheme_still_demands_https()
    {
        using var env = new EnvScope(
            ("OBSERVER_OIDC_AUTHORITY", null), ("OBSERVER_OIDC_AUDIENCE", null),
            ("OBSERVER_OIDC_CLIENT_ID", null), ("OBSERVER_OIDC_ALLOW_HTTP", null),
            ("OBSERVER_SELF_OTLP", null), ("OBSERVER_SELF_OTLP_HTTP", null), ("OBSERVER_SELF_ENV", null));
        using var app = new BareFactory();
        using var client = app.CreateClient();

        var bearer = app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        var config = await client.GetFromJsonAsync<SpaConfig>("/config.json");

        Assert.Null(bearer.Authority);
        Assert.True(bearer.RequireHttpsMetadata);
        Assert.Equal(new SpaConfig("", "", "tamp-observer", "", "dev"), config);
    }

    [Fact]
    public async Task Self_telemetry_gives_the_spa_a_project_to_report_under()
    {
        // Nothing listens on the collector address; the exporter fails quietly in the background, which is
        // exactly the floor's contract for an unreachable self-telemetry collector.
        using var env = new EnvScope(
            ("OBSERVER_SELF_OTLP", "http://127.0.0.1:1"),
            ("OBSERVER_SELF_OTLP_HTTP", null),
            ("OBSERVER_SELF_PROJECT", "observer-self"),
            ("OBSERVER_SELF_ENV", "ci"));
        using var app = new BareFactory();
        using var client = app.CreateClient();

        var config = await client.GetFromJsonAsync<SpaConfig>("/config.json");

        Assert.Equal("observer-self", config!.ClientProjectKey);
        Assert.Equal("ci", config.Environment);
    }

    [Theory]
    [InlineData("host-token", "Bearer host-token")]
    [InlineData(null, null)]
    [InlineData("", null)]
    public async Task The_browser_relay_carries_the_ingest_token_only_when_one_is_configured(string? token, string? expected)
    {
        await using var collector = await StubHttpEndpoint.StartAsync(200);
        using var env = new EnvScope(
            ("OBSERVER_SELF_OTLP", null),
            ("OBSERVER_SELF_OTLP_HTTP", collector.BaseUrl),
            (CollectorIngestToken.EnvVar, token));
        using var app = new BareFactory();
        using var http = new HttpClient();

        // The relay the host built from its environment; /ingest/client itself needs a database to resolve the
        // project key, which the Postgres integration tests cover end to end.
        var relay = app.Services.GetRequiredService<ClientTelemetryRelay>();
        Assert.True(await relay.SendLogsAsync(http, """{"resourceLogs":[]}""", CancellationToken.None));

        var request = Assert.Single(collector.Received);
        Assert.Equal("/v1/logs", request.Path);
        Assert.Equal(expected, request.Authorization);
    }

    [Theory]
    [InlineData("self-token", "Bearer self-token")]
    [InlineData(null, null)]
    public async Task Self_telemetry_carries_the_ingest_token_only_when_one_is_configured(string? token, string? expected)
    {
        await using var collector = await StubHttpEndpoint.StartAsync(200);
        // http/protobuf so the stub can receive the export; no environment headers, so any Authorization seen came
        // from the ingest token alone (CI sets OTEL_EXPORTER_OTLP_HEADERS for the build's own telemetry).
        using var env = new EnvScope(
            ("OBSERVER_SELF_OTLP", collector.BaseUrl),
            ("OBSERVER_SELF_OTLP_HTTP", null),
            ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"),
            ("OTEL_EXPORTER_OTLP_HEADERS", null),
            (CollectorIngestToken.EnvVar, token));
        using var app = new BareFactory();
        using var client = app.CreateClient();

        // One request is one server span; flush it to the stub rather than waiting out the batch interval.
        (await client.GetAsync("/health")).EnsureSuccessStatusCode();
        Assert.True(app.Services.GetRequiredService<TracerProvider>().ForceFlush(5000));

        var export = await collector.WaitForAsync("/v1/traces", TimeSpan.FromSeconds(10));
        Assert.Equal(expected, export.Authorization);
    }

    public static TheoryData<EnforcementMode, bool> EnforcingOrLocked => new()
    {
        { EnforcementMode.Enforcing, false },
        { EnforcementMode.Enforcing, true },
        { EnforcementMode.Advisory, true },
    };

    [Theory]
    [MemberData(nameof(EnforcingOrLocked))]
    public void Http_idp_metadata_is_refused_at_startup_on_an_enforcing_or_locked_instance(EnforcementMode mode, bool locked)
    {
        // TOBS-129: plain-HTTP discovery and signing keys are a development convenience; an enforcing or locked
        // instance refuses to start with them rather than quietly trusting keys anyone on the path could swap.
        using var env = new EnvScope(("OBSERVER_OIDC_AUTHORITY", "http://idp.test/realm"), ("OBSERVER_OIDC_ALLOW_HTTP", "1"));
        using var app = new BareFactory(instance: new InstanceSettings { EnforcementMode = mode, Locked = locked });

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        var message = Flatten(ex);
        Assert.Contains("OBSERVER_OIDC_ALLOW_HTTP=1 is refused", message);
        Assert.Contains(locked ? $"{mode} (locked)" : mode.ToString(), message);
    }

    [Fact]
    public void Http_idp_metadata_is_allowed_on_an_advisory_unlocked_instance()
    {
        using var env = new EnvScope(("OBSERVER_OIDC_AUTHORITY", "http://idp.test/realm"), ("OBSERVER_OIDC_ALLOW_HTTP", "1"));
        using var app = new BareFactory(instance: new InstanceSettings());

        var bearer = app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.False(bearer.RequireHttpsMetadata);
        Assert.Contains(app.Services.GetServices<IHostedService>(), s => s is OidcHttpMetadataGuard);
    }

    [Fact]
    public void Http_idp_metadata_fails_closed_when_the_posture_cannot_be_read()
    {
        // No posture override: the real Marten source, aimed at a database nothing listens on.
        using var env = new EnvScope(("OBSERVER_OIDC_ALLOW_HTTP", "1"));
        using var app = new BareFactory();

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        Assert.Contains("could not be read", Flatten(ex));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("true")] // only the exact value 1 turns it on, as before
    public void Without_http_idp_metadata_the_posture_is_never_read(string? allowHttp)
    {
        // An enforcing posture that would refuse plain HTTP; with HTTPS required there is nothing to refuse, and no
        // startup read of the database at all.
        using var env = new EnvScope(("OBSERVER_OIDC_ALLOW_HTTP", allowHttp));
        using var app = new BareFactory(instance: new InstanceSettings { EnforcementMode = EnforcementMode.Enforcing, Locked = true });

        var bearer = app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.True(bearer.RequireHttpsMetadata);
        Assert.DoesNotContain(app.Services.GetServices<IHostedService>(), s => s is OidcHttpMetadataGuard);
    }

    [Theory]
    [MemberData(nameof(EnforcingOrLocked))]
    public void The_email_verified_opt_out_is_refused_at_startup_on_an_enforcing_or_locked_instance(EnforcementMode mode, bool locked)
    {
        // TOBS-226: admitting a token with no email_verified claim is a loosening, refused on an enforcing or locked
        // instance exactly as plain-HTTP IdP metadata is.
        using var env = new EnvScope(("OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED", "false"));
        using var app = new BareFactory(instance: new InstanceSettings { EnforcementMode = mode, Locked = locked });

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        var message = Flatten(ex);
        Assert.Contains("OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED=false is refused", message);
        Assert.Contains(locked ? $"{mode} (locked)" : mode.ToString(), message);
    }

    [Theory]
    [InlineData("false")]
    [InlineData(" OFF ")] // every spelling that turns the requirement off is guarded
    [InlineData("0")]
    [InlineData("no")]
    public void The_email_verified_opt_out_is_allowed_on_an_advisory_unlocked_instance(string optOut)
    {
        using var env = new EnvScope(("OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED", optOut));
        using var app = new BareFactory(instance: new InstanceSettings());

        Assert.False(app.Services.GetRequiredService<EmailVerification>().RequireClaim);
        Assert.Contains(app.Services.GetServices<IHostedService>(), s => s is EmailVerificationOptOutGuard);
    }

    [Fact]
    public void The_email_verified_opt_out_fails_closed_when_the_posture_cannot_be_read()
    {
        // No posture override: the real Marten source, aimed at a database nothing listens on.
        using var env = new EnvScope(("OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED", "false"));
        using var app = new BareFactory();

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        var message = Flatten(ex);
        Assert.Contains("OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED=false is set", message);
        Assert.Contains("could not be read", message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    [InlineData("flase")] // a typo keeps the requirement on, so there is nothing to refuse
    public void With_the_email_verified_requirement_on_the_posture_is_never_read(string? requireEmailVerified)
    {
        // An enforcing, locked posture that would refuse the opt-out; with the requirement on there is nothing to
        // refuse, and no startup read of the database at all.
        using var env = new EnvScope(("OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED", requireEmailVerified));
        using var app = new BareFactory(instance: new InstanceSettings { EnforcementMode = EnforcementMode.Enforcing, Locked = true });

        Assert.True(app.Services.GetRequiredService<EmailVerification>().RequireClaim);
        Assert.DoesNotContain(app.Services.GetServices<IHostedService>(), s => s is EmailVerificationOptOutGuard);
    }

    [Fact]
    public void The_credential_scan_is_off_by_default()
    {
        // TOBS-233: the API reads the evaluator's setting, and like the evaluator leaves the scan off when it is unset.
        using var env = new EnvScope((CredentialScan.EnabledKey, null), (CredentialScan.MaxCharsKey, null));
        using var app = new BareFactory();

        var scan = app.Services.GetRequiredService<CredentialScan>();

        Assert.False(scan.Enabled);
        Assert.Equal(CredentialScan.DefaultMaxChars, scan.MaxChars);
    }

    [Theory]
    [InlineData("1")]
    [InlineData(" On ")]
    [InlineData("yes")]
    public void The_credential_scan_reads_the_evaluators_variable(string enabled)
    {
        using var env = new EnvScope((CredentialScan.EnabledKey, enabled), (CredentialScan.MaxCharsKey, "4096"));
        using var app = new BareFactory();

        var scan = app.Services.GetRequiredService<CredentialScan>();

        Assert.True(scan.Enabled);
        Assert.Equal(4096, scan.MaxChars);
    }

    [Theory]
    [InlineData(CredentialScan.EnabledKey, "enabled", "OBSERVER_CREDENTIAL_SCAN_ENABLED must be 1, true, on or yes")]
    [InlineData(CredentialScan.MaxCharsKey, "lots", "OBSERVER_CREDENTIAL_SCAN_MAX_CHARS must be a whole number")]
    public void A_credential_scan_setting_that_does_not_read_refuses_to_boot(string key, string value, string expected)
    {
        // The evaluator refuses these too: a typo must not leave the scan silently off on one host and on on the other.
        using var env = new EnvScope((key, value));
        using var app = new BareFactory();

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        Assert.Contains(expected, Flatten(ex));
    }

    private static string Flatten(Exception ex)
    {
        var messages = new List<string>();
        for (Exception? e = ex; e is not null; e = e.InnerException)
            messages.Add(e.Message);
        return string.Join(" | ", messages);
    }

    [Fact]
    public void A_startup_refusal_is_reported_even_when_the_host_is_gone_before_the_factory_starts_it()
    {
        // TOBS-194: the order a loaded run produced now and then, forced. Program's own start fails and disposes the
        // host before the factory's thread starts it, which surfaced as "Cannot access a disposed object".
        using var env = new EnvScope(("OBSERVER_OIDC_AUTHORITY", "http://idp.test/realm"), ("OBSERVER_OIDC_ALLOW_HTTP", "1"));
        using var app = new BareFactory(
            instance: new InstanceSettings { EnforcementMode = EnforcementMode.Enforcing }, startAfterTheHostIsDisposed: true);

        var ex = Assert.ThrowsAny<Exception>(() => app.Services);

        Assert.IsType<InvalidOperationException>(ex);
        Assert.Contains("OBSERVER_OIDC_ALLOW_HTTP=1 is refused", ex.Message);
    }

    /// <summary>The real host with only the IdP and the admission list swapped, so the storage wiring under
    /// test is exactly what Program.cs built. No endpoint used here touches the database. <paramref name="instance"/>
    /// is the stored enforcement posture the startup checks read (TOBS-129); null leaves the real Marten source, which
    /// cannot reach the unreachable test database. <paramref name="startAfterTheHostIsDisposed"/> holds the factory's
    /// thread back until Program's own start has failed and disposed the host (TOBS-194); only for a host that fails.
    /// <paramref name="evaluatorReport"/> is the evaluator's last retention report the sink check reads (TOBS-209), none
    /// by default, and <paramref name="logs"/> an extra logger provider for a test that reads the host's log.</summary>
    internal sealed class BareFactory(
        InstanceSettings? instance = null, bool startAfterTheHostIsDisposed = false,
        RetentionStatus? evaluatorReport = null, Microsoft.Extensions.Logging.ILoggerProvider? logs = null)
        : WebApplicationFactory<Program>
    {
        protected override IHost CreateHost(IHostBuilder builder) =>
            HostStartupFailure.CreateHost(builder, startAfterTheHostIsDisposed ? StartAfterTheHostIsDisposed : base.CreateHost);

        private static IHost StartAfterTheHostIsDisposed(IHostBuilder builder)
        {
            using var disposed = new ManualResetEventSlim();
            builder.ConfigureServices(services => services.AddSingleton(_ => new DisposalSignal(disposed)));
            var host = builder.Build();
            try
            {
                // Created by the container, so the container disposes it with the host.
                host.Services.GetRequiredService<DisposalSignal>();
                if (!disposed.Wait(TimeSpan.FromSeconds(30)))
                    throw new InvalidOperationException("The host did not fail to start and dispose itself within 30 s.");
            }
            catch (ObjectDisposedException)
            {
                // Already gone before the signal could be created.
            }
            host.Start();
            return host;
        }

        private sealed class DisposalSignal(ManualResetEventSlim disposed) : IDisposable
        {
            public void Dispose() => disposed.Set();
        }

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) =>
            builder.UseSetting(HealthWatchSettings.EnabledKey, "0") // TOBS-131: no background database work
                .UseSetting(ObserverSchemaStartup.EnabledKey, "0") // TOBS-152: no schema apply either
                .UseSetting(ReplayRetentionSettings.EnabledKey, "0")
                .ConfigureTestServices(services =>
            {
                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                services.AddSingleton<IAllowedIdentityStore>(new FakeAllowedIdentityStore(true, Role.Admin));
                services.AddSingleton<IProjectDirectory>(new FakeProjectDirectory());
                services.AddSingleton<Marten.IDocumentStore>(_ => Storage.Postgres.ObserverStore.For(ApiFactory.UnreachableDb));
                if (instance is not null)
                    services.AddSingleton<IInstanceSettingsSource>(new FixedInstanceSettings(instance));
                // The evaluator's last retention report the sink check reads (TOBS-209); none unless a test gives one.
                services.AddSingleton<IRetentionStatusSource>(new FixedRetentionStatus(evaluatorReport));
                if (logs is not null)
                    services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(logs);
            });
    }

    internal sealed class FixedInstanceSettings(InstanceSettings instance) : IInstanceSettingsSource
    {
        public Task<InstanceSettings> LoadAsync(CancellationToken ct) => Task.FromResult(instance);
    }

    internal sealed class FixedRetentionStatus(RetentionStatus? status) : IRetentionStatusSource
    {
        public Task<RetentionStatus?> LoadAsync(CancellationToken ct) => Task.FromResult(status);
    }
}

/// <summary>Sets environment variables for one test and restores their previous values afterwards. A variable
/// listed more than once ends with its last value and is restored to the value it had before the scope, not to one
/// the scope itself set (TOBS-157): restores run in reverse order, so the first-seen original is written last.</summary>
public sealed class EnvScope : IDisposable
{
    private readonly List<(string Name, string? Previous)> _saved = [];

    public EnvScope(params (string Name, string? Value)[] vars)
    {
        foreach (var (name, value) in vars)
        {
            _saved.Add((name, Environment.GetEnvironmentVariable(name)));
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    public void Dispose()
    {
        for (var i = _saved.Count - 1; i >= 0; i--)
            Environment.SetEnvironmentVariable(_saved[i].Name, _saved[i].Previous);
    }
}

/// <summary>Tests that change process environment variables. Run alone, after the parallel collections, so no
/// other host boots while a variable is set.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvironmentCollection
{
    public const string Name = "process-environment";
}
