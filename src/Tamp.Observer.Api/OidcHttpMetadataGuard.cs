using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Api;

/// <summary>
/// <c>OBSERVER_OIDC_ALLOW_HTTP=1</c> lets the API fetch the IdP's discovery document and signing keys over plain
/// HTTP, so anyone on the path could substitute the keys tokens are checked against. That is a development
/// convenience (the bundled Dex serves HTTP), and an instance whose enforcement mode is enforcing, or whose mode is
/// locked, has declared it is not a development box (ADR 0002). The API therefore refuses to start with it there
/// (TOBS-129).
/// </summary>
public static class OidcHttpMetadata
{
    public const string AllowHttpKey = "OBSERVER_OIDC_ALLOW_HTTP";

    /// <summary>Whether the raw setting turns plain-HTTP metadata on. Only the exact value "1" does.</summary>
    public static bool Allowed(string? raw) => raw == "1";

    /// <summary>Null when <paramref name="instance"/> may run with plain-HTTP metadata; otherwise the startup error.</summary>
    public static string? Refusal(InstanceSettings instance)
    {
        if (!InstancePosture.RefusesDevelopmentLoosening(instance))
            return null;
        return $"{AllowHttpKey}=1 is refused: the instance enforcement mode is {InstancePosture.Describe(instance)}, and an enforcing or locked " +
               "instance must fetch its identity provider's metadata and signing keys over HTTPS. Remove " +
               $"{AllowHttpKey} (Helm: api.oidc.allowHttp=false) and serve the identity provider over HTTPS.";
    }
}

/// <summary>Reads the installation's enforcement posture (ADR 0002). A seam so a test host can supply one.</summary>
public interface IInstanceSettingsSource
{
    Task<InstanceSettings> LoadAsync(CancellationToken ct);
}

/// <summary>The posture as stored in Postgres; a fresh installation has none and is advisory and unlocked.</summary>
public sealed class MartenInstanceSettingsSource(IDocumentStore docs) : IInstanceSettingsSource
{
    public async Task<InstanceSettings> LoadAsync(CancellationToken ct)
    {
        await using var session = docs.QuerySession();
        return await session.LoadAsync<InstanceSettings>(InstanceSettings.SingletonId, ct) ?? new InstanceSettings();
    }
}

/// <summary>The stored posture as the startup guards for development-only settings read it (ADR 0002).</summary>
public static class InstancePosture
{
    /// <summary>Whether <paramref name="instance"/> has declared it is not a development box: its enforcement mode
    /// is enforcing, or its mode is locked.</summary>
    public static bool RefusesDevelopmentLoosening(InstanceSettings instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.EnforcementMode == EnforcementMode.Enforcing || instance.Locked;
    }

    /// <summary>The posture as a refusal names it, for example "Enforcing" or "Advisory (locked)".</summary>
    public static string Describe(InstanceSettings instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return instance.Locked ? $"{instance.EnforcementMode} (locked)" : instance.EnforcementMode.ToString();
    }
}

/// <summary>
/// A startup check for one development-only setting, registered only when that setting is on: before the API serves
/// anything it reads the stored posture and stops the host if the instance is enforcing or locked. It fails closed:
/// a posture that cannot be read cannot be shown to be advisory, so that stops the host too. The posture is read at
/// startup only; switching an instance to enforcing or locked takes effect here on the API's next restart.
/// </summary>
public abstract class DevelopmentSettingGuard(IInstanceSettingsSource source, ILogger logger) : IHostedService
{
    /// <summary>The setting as an operator wrote it, for example "OBSERVER_OIDC_ALLOW_HTTP=1".</summary>
    protected abstract string Setting { get; }

    /// <summary>The variable to remove when the posture cannot be read.</summary>
    protected abstract string Key { get; }

    /// <summary>Null when <paramref name="instance"/> may run with the setting; otherwise the startup error.</summary>
    protected abstract string? Refusal(InstanceSettings instance);

    /// <summary>What the setting loosens, logged as a warning when it is accepted.</summary>
    protected abstract string Loosening { get; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        InstanceSettings instance;
        try
        {
            instance = await source.LoadAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"{Setting} is set, and the instance enforcement mode could not be read to confirm it is advisory " +
                $"and unlocked, so the API will not start. Check OBSERVER_DB, or remove {Key}.", ex);
        }

        if (Refusal(instance) is { } refusal)
        {
            logger.LogCritical("{Refusal}", refusal);
            throw new InvalidOperationException(refusal);
        }

        logger.LogWarning("{Setting}: {Loosening}. Development only; the instance is advisory and unlocked.",
            Setting, Loosening);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Registered only when <c>OBSERVER_OIDC_ALLOW_HTTP=1</c> (TOBS-129); see <see cref="DevelopmentSettingGuard"/>.</summary>
public sealed class OidcHttpMetadataGuard(IInstanceSettingsSource source, ILogger<OidcHttpMetadataGuard> logger)
    : DevelopmentSettingGuard(source, logger)
{
    protected override string Setting => $"{OidcHttpMetadata.AllowHttpKey}=1";
    protected override string Key => OidcHttpMetadata.AllowHttpKey;
    protected override string? Refusal(InstanceSettings instance) => OidcHttpMetadata.Refusal(instance);
    protected override string Loosening => "identity provider metadata and signing keys may be fetched over plain HTTP";
}

/// <summary>Registered only when <c>OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED</c> is turned off (TOBS-226); see
/// <see cref="DevelopmentSettingGuard"/>.</summary>
public sealed class EmailVerificationOptOutGuard(IInstanceSettingsSource source, ILogger<EmailVerificationOptOutGuard> logger)
    : DevelopmentSettingGuard(source, logger)
{
    protected override string Setting => $"{EmailVerification.RequireKey}=false";
    protected override string Key => EmailVerification.RequireKey;
    protected override string? Refusal(InstanceSettings instance) => EmailVerification.OptOutRefusal(instance);
    protected override string Loosening => "a token with no email_verified claim may be admitted on its email";
}
