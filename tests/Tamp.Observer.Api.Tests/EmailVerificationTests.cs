using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-129: an email is only trusted for admission when the IdP says it is verified. End to end through the real
/// JwtBearer scheme with signed test tokens, against an admission list that admits every email as Admin, so any 403
/// here is the verification check and nothing else.
/// </summary>
public sealed class EmailVerificationTests
{
    private const string AdminEmail = "admin@example.test";

    private static JwtApiFactory Factory(string? requireSetting = null, FakeSymbolUploadTargets? targets = null) =>
        new(SymbolUploadClients.Parse("observer-ci=web-frontend", "tamp-observer"), targets ?? new FakeSymbolUploadTargets(),
            new RecordingSymbolArtifactStore(), humansAllowlisted: true, humanRole: Role.Admin,
            settings: requireSetting is null
                ? null
                : new Dictionary<string, string> { [EmailVerification.RequireKey] = requireSetting },
            // Advisory and unlocked, so the opt-out is accepted at startup (TOBS-226).
            instance: new InstanceSettings());

    private static async Task<HttpStatusCode> Me(WebApplicationFactory<Program> app, string token)
    {
        using var client = app.CreateClient();
        client.Bearer(token);
        return (await client.GetAsync("/api/me")).StatusCode;
    }

    public static TheoryData<object?, HttpStatusCode> DefaultPolicy => new()
    {
        { true, HttpStatusCode.OK },
        { "true", HttpStatusCode.OK },
        { "True", HttpStatusCode.OK },
        { false, HttpStatusCode.Forbidden },
        { "false", HttpStatusCode.Forbidden },
        { "FALSE", HttpStatusCode.Forbidden },
        { "yes", HttpStatusCode.Forbidden },
        { "", HttpStatusCode.Forbidden },
        { null, HttpStatusCode.Forbidden }, // absent
    };

    [Theory]
    [MemberData(nameof(DefaultPolicy))]
    public async Task By_default_only_a_verified_email_is_admitted(object? emailVerified, HttpStatusCode expected)
    {
        using var app = Factory();

        Assert.Equal(expected, await Me(app, TestTokens.HumanWithEmailVerified(AdminEmail, emailVerified)));
    }

    public static TheoryData<object?, HttpStatusCode> OptedOut => new()
    {
        { null, HttpStatusCode.OK }, // absent: admitted on the email, as before TOBS-129
        { true, HttpStatusCode.OK },
        { "true", HttpStatusCode.OK },
        { false, HttpStatusCode.Forbidden }, // the opt-out never admits an email the IdP says is unverified
        { "false", HttpStatusCode.Forbidden },
    };

    [Theory]
    [MemberData(nameof(OptedOut))]
    public async Task With_the_opt_out_an_absent_claim_is_admitted_but_a_false_one_never_is(
        object? emailVerified, HttpStatusCode expected)
    {
        using var app = Factory(requireSetting: "false");

        Assert.Equal(expected, await Me(app, TestTokens.HumanWithEmailVerified(AdminEmail, emailVerified)));
    }

    [Fact]
    public async Task An_unverified_admin_email_gets_nothing_from_any_admin_endpoint()
    {
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.HumanWithEmailVerified(AdminEmail, false));

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/channels")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/projects")).StatusCode);
    }

    [Fact]
    public async Task A_verified_admin_is_admitted_with_its_role()
    {
        using var app = Factory();
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Human(AdminEmail));

        var me = await client.GetFromJsonAsync<MeResponse>("/api/me");

        Assert.NotNull(me);
        Assert.Equal(AdminEmail, me.Email);
        Assert.Equal("Admin", me.Role);
    }

    [Fact]
    public async Task The_refusal_is_logged_with_a_reason_and_without_the_email()
    {
        var logs = new CapturingLoggerProvider();
        using var app = Factory().WithWebHostBuilder(b => b.ConfigureLogging(l => l.AddProvider(logs)));

        Assert.Equal(HttpStatusCode.Forbidden, await Me(app, TestTokens.HumanWithEmailVerified(AdminEmail, false)));
        Assert.Equal(HttpStatusCode.Forbidden, await Me(app, TestTokens.HumanWithEmailVerified(AdminEmail, null)));

        var refusals = logs.Messages.Where(m => m.StartsWith("Admission refused", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, refusals.Count);
        Assert.Contains(refusals, m => m.Contains("email_verified claim is not true", StringComparison.Ordinal));
        Assert.Contains(refusals, m => m.Contains(EmailVerification.RequireKey, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(AdminEmail, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Machine_identities_carry_no_email_and_are_unaffected()
    {
        // A client-credentials token has neither email nor email_verified (as Dex issues it). The default policy,
        // which refuses an absent claim on an email-bearing token, does not apply to it.
        var targets = new FakeSymbolUploadTargets();
        var project = Guid.NewGuid();
        targets.Projects[project] = "web-frontend";
        var version = targets.AddVersion(project);
        using var app = Factory(targets: targets);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine("observer-ci"));

        var upload = await client.PutAsync($"/api/projects/{project}/versions/{version.Id}/symbols?file=app.min.js",
            new StringContent(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "app.min.js.map")),
                Encoding.UTF8, "application/json"));
        var me = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, me.StatusCode); // still only the upload endpoint, as before
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("true", true)]
    [InlineData("1", true)]
    [InlineData("flase", true)] // a typo keeps the requirement: the setting fails closed
    [InlineData("false", false)]
    [InlineData(" FALSE ", false)]
    [InlineData("0", false)]
    [InlineData("off", false)]
    [InlineData("no", false)]
    public void The_requirement_is_off_only_when_explicitly_turned_off(string? raw, bool required)
    {
        Assert.Equal(required, EmailVerification.From(_ => raw).RequireClaim);
    }

    [Fact]
    public void State_reads_boolean_and_string_claims_alike()
    {
        static ClaimsPrincipal With(params Claim[] claims) => new(new ClaimsIdentity(claims, "Bearer"));

        Assert.Equal(EmailVerificationState.Verified,
            EmailVerification.StateOf(With(new Claim("email_verified", "true", ClaimValueTypes.Boolean))));
        Assert.Equal(EmailVerificationState.Verified, EmailVerification.StateOf(With(new Claim("email_verified", "true"))));
        Assert.Equal(EmailVerificationState.Unverified,
            EmailVerification.StateOf(With(new Claim("email_verified", "false", ClaimValueTypes.Boolean))));
        Assert.Equal(EmailVerificationState.Unverified, EmailVerification.StateOf(With(new Claim("email_verified", "false"))));
        // Two claims that disagree are not a verification.
        Assert.Equal(EmailVerificationState.Unverified, EmailVerification.StateOf(
            With(new Claim("email_verified", "true"), new Claim("email_verified", "false"))));
        Assert.Equal(EmailVerificationState.Unstated, EmailVerification.StateOf(With(new Claim("email", "a@b.test"))));
    }

    /// <summary>Keeps every formatted log message, for asserting what a refusal says.</summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(Messages);

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) => messages.Enqueue(formatter(state, exception));
        }
    }
}
