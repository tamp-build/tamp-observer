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
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.EnforcementMode != EnforcementMode.Enforcing && !instance.Locked)
            return null;
        var posture = instance.Locked ? $"{instance.EnforcementMode} (locked)" : instance.EnforcementMode.ToString();
        return $"{AllowHttpKey}=1 is refused: the instance enforcement mode is {posture}, and an enforcing or locked " +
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

/// <summary>
/// Registered only when <c>OBSERVER_OIDC_ALLOW_HTTP=1</c>: before the API serves anything it reads the stored
/// posture and stops the host if the instance is enforcing or locked. It fails closed: a posture that cannot be read
/// cannot be shown to be advisory, so that stops the host too. The posture is read at startup only; switching an
/// instance to enforcing or locked takes effect here on the API's next restart.
/// </summary>
public sealed class OidcHttpMetadataGuard(IInstanceSettingsSource source, ILogger<OidcHttpMetadataGuard> logger)
    : IHostedService
{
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
                $"{OidcHttpMetadata.AllowHttpKey}=1 is set, and the instance enforcement mode could not be read to " +
                "confirm it is advisory and unlocked, so the API will not start. Check OBSERVER_DB, or remove " +
                $"{OidcHttpMetadata.AllowHttpKey}.", ex);
        }

        if (OidcHttpMetadata.Refusal(instance) is { } refusal)
        {
            logger.LogCritical("{Refusal}", refusal);
            throw new InvalidOperationException(refusal);
        }

        logger.LogWarning(
            "{Key}=1: identity provider metadata and signing keys may be fetched over plain HTTP. Development only; " +
            "the instance is advisory and unlocked.", OidcHttpMetadata.AllowHttpKey);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
