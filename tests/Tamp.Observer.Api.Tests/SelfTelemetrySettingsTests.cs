using Tamp.Observer.Api;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The project key and environment the API's own telemetry reports under (TOBS-184): a variable compose declares but
/// leaves unset arrives as an empty string, and must take the default exactly as an absent one does.
/// </summary>
public sealed class SelfTelemetrySettingsTests
{
    private static SelfTelemetrySettings Read(string? project, string? environment) =>
        SelfTelemetrySettings.From(name => name switch
        {
            "OBSERVER_SELF_PROJECT" => project,
            "OBSERVER_SELF_ENV" => environment,
            _ => null,
        });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void An_unset_or_blank_value_takes_the_default(string? value)
    {
        Assert.Equal(
            new SelfTelemetrySettings(SelfTelemetrySettings.DefaultProject, SelfTelemetrySettings.DefaultEnvironment),
            Read(value, value));
        Assert.Equal(new SelfTelemetrySettings("tamp-observer", "dev"), Read(value, value));
    }

    [Fact]
    public void A_set_value_is_used_trimmed()
    {
        Assert.Equal(new SelfTelemetrySettings("observer-self", "ci"), Read(" observer-self ", "ci\n"));
    }

    [Fact]
    public void Each_variable_falls_back_on_its_own()
    {
        Assert.Equal(new SelfTelemetrySettings("observer-self", "dev"), Read("observer-self", ""));
        Assert.Equal(new SelfTelemetrySettings("tamp-observer", "ci"), Read(" ", "ci"));
    }

    private static bool Preapproved(string? value) =>
        SelfTelemetrySettings.ReplayPreapproved(name => name == SelfTelemetrySettings.ReplayConsentKey ? value : null);

    /// <summary>ADR 0011 section 4: the UI's own replay needs the deployment's consent, and the default withholds it.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("none")]
    [InlineData(" NONE ")]
    public void The_ui_replay_is_not_preapproved_by_default(string? value)
    {
        Assert.False(Preapproved(value));
    }

    [Theory]
    [InlineData("preapproved")]
    [InlineData(" Preapproved\n")]
    public void The_deployment_can_preapprove_the_ui_replay(string value)
    {
        Assert.True(Preapproved(value));
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("1")]
    [InlineData("granted")]
    public void An_unknown_consent_value_is_refused_rather_than_guessed(string value)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Preapproved(value));
        Assert.Contains(SelfTelemetrySettings.ReplayConsentKey, refused.Message);
    }
}
