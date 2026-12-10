using System.Text.Json;
using Xunit;

namespace Tamp.Observer.Connector.Blazor.Tests;

/// <summary>
/// Options and the environment fallback (ADR 0018): explicit options win, the environment fills the rest, and with
/// no project key or no ingest endpoint the connector is off.
/// </summary>
public sealed class SettingsTests
{
    private static BlazorConnectorSettings Resolve(Action<TampObserverBlazorOptions>? configure = null, params (string, string)[] env)
    {
        var options = new TampObserverBlazorOptions();
        configure?.Invoke(options);
        return BlazorConnectorSettings.Resolve(options, TestConfig.From(env));
    }

    [Fact]
    public void Explicit_options_become_the_client_config()
    {
        var settings = Resolve(o =>
        {
            o.ProjectKey = " shop ";
            o.IngestEndpoint = "https://observer.example/";
            o.ServiceVersion = "2.1.0";
            o.DeploymentEnvironment = "staging";
            o.CaptureReplay = false;
        });

        Assert.True(settings.Enabled);
        Assert.Null(settings.DisabledReason);
        Assert.Equal(new BrowserClientConfig("shop", "https://observer.example", "staging", "2.1.0", false, true), settings.Client);
        Assert.True(settings.CaptureErrors);
    }

    [Fact]
    public void The_environment_fills_what_the_options_leave_unset()
    {
        var settings = Resolve(null,
            ("TAMP_OBSERVER_INGEST_ENDPOINT", "https://observer.example/base/"),
            ("OTEL_RESOURCE_ATTRIBUTES", "tamp.project.key=env-key,service.version=9.9.9,deployment.environment.name=prod"));

        Assert.Equal(new BrowserClientConfig("env-key", "https://observer.example/base", "prod", "9.9.9", true, true), settings.Client);
    }

    [Fact]
    public void Options_win_over_the_environment()
    {
        var settings = Resolve(
            o =>
            {
                o.ProjectKey = "code-key";
                o.IngestEndpoint = "/observer";
                o.DeploymentEnvironment = "code-env";
            },
            ("TAMP_OBSERVER_INGEST_ENDPOINT", "https://env.example"),
            ("OTEL_RESOURCE_ATTRIBUTES", "tamp.project.key=env-key,deployment.environment=env-env,deployment.environment.name=other"));

        Assert.Equal("code-key", settings.Client!.ProjectKey);
        Assert.Equal("/observer", settings.Client.Endpoint);
        Assert.Equal("code-env", settings.Client.Environment);
    }

    [Fact]
    public void Deployment_environment_prefers_the_older_key_as_the_ASP_NET_Core_connector_does()
    {
        var settings = Resolve(
            o => o.IngestEndpoint = "/",
            ("OTEL_RESOURCE_ATTRIBUTES", "tamp.project.key=k,deployment.environment=a,deployment.environment.name=b"));

        Assert.Equal("a", settings.Client!.Environment);
        Assert.Equal("", settings.Client.Endpoint);
    }

    [Fact]
    public void The_service_name_option_becomes_the_client_config()
    {
        var settings = Resolve(
            o =>
            {
                o.ProjectKey = "k";
                o.IngestEndpoint = "/observer";
                o.ServiceName = " shop-web ";
            },
            ("OTEL_SERVICE_NAME", "env-service"));

        Assert.Equal("shop-web", settings.Client!.ServiceName);
    }

    [Fact]
    public void The_service_name_falls_back_as_the_ASP_NET_Core_connector_does()
    {
        // OTEL_SERVICE_NAME first, then service.name in OTEL_RESOURCE_ATTRIBUTES: by default the browser's errors land
        // under the same service as the server's.
        var both = Resolve(o => o.IngestEndpoint = "/",
            ("OTEL_SERVICE_NAME", "from-env"),
            ("OTEL_RESOURCE_ATTRIBUTES", "tamp.project.key=k,service.name=from-resource"));
        var resourceOnly = Resolve(o => o.IngestEndpoint = "/",
            ("OTEL_RESOURCE_ATTRIBUTES", "tamp.project.key=k,service.name=from-resource"));
        var none = Resolve(o => o.IngestEndpoint = "/", ("OTEL_RESOURCE_ATTRIBUTES", "tamp.project.key=k"));

        Assert.Equal("from-env", both.Client!.ServiceName);
        Assert.Equal("from-resource", resourceOnly.Client!.ServiceName);
        Assert.Null(none.Client!.ServiceName);
    }

    [Fact]
    public void No_project_key_turns_the_connector_off()
    {
        var settings = Resolve(o => o.IngestEndpoint = "https://observer.example");

        Assert.False(settings.Enabled);
        Assert.Contains("project key", settings.DisabledReason);
        Assert.Null(settings.Client);
        Assert.False(settings.CaptureErrors);
        Assert.Equal("", settings.ClientJson());
    }

    [Fact]
    public void No_ingest_endpoint_turns_the_connector_off()
    {
        var settings = Resolve(o => o.ProjectKey = "k");

        Assert.False(settings.Enabled);
        Assert.Contains("TAMP_OBSERVER_INGEST_ENDPOINT", settings.DisabledReason);
    }

    [Fact]
    public void Blank_values_count_as_unset()
    {
        var settings = Resolve(o =>
        {
            o.ProjectKey = "  ";
            o.IngestEndpoint = "https://observer.example";
        });

        Assert.False(settings.Enabled);
    }

    [Theory]
    [InlineData("https://observer.example", "https://observer.example")]
    [InlineData("https://observer.example/", "https://observer.example")]
    [InlineData("http://observer.example:8088/api/", "http://observer.example:8088/api")]
    [InlineData("/", "")]
    [InlineData("/observer/", "/observer")]
    [InlineData("/a/b", "/a/b")]
    public void Endpoints_are_normalized(string text, string expected)
    {
        Assert.Equal(expected, BlazorConnectorSettings.NormalizeEndpoint(text));
    }

    [Theory]
    [InlineData("observer.example")]
    [InlineData("//observer.example")]
    [InlineData("ftp://observer.example")]
    [InlineData("https://observer.example/?x=1")]
    [InlineData("https://observer.example/#frag")]
    [InlineData("https://user:pw@observer.example")]
    [InlineData("/observer?x=1")]
    public void A_malformed_endpoint_fails_at_startup(string text)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Resolve(o =>
        {
            o.ProjectKey = "k";
            o.IngestEndpoint = text;
        }));
        Assert.Contains("ingest endpoint", ex.Message);
    }

    [Fact]
    public void The_client_json_is_camel_case_and_cannot_break_out_of_a_script_element()
    {
        var settings = Resolve(o =>
        {
            o.ProjectKey = "</script><script>alert(1)</script>";
            o.IngestEndpoint = "/observer";
            o.ServiceVersion = "1 & 2";
            o.ServiceName = "shop-web";
        });

        var json = settings.ClientJson();
        Assert.DoesNotContain("<", json);
        Assert.DoesNotContain(">", json);
        Assert.DoesNotContain("&", json);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("</script><script>alert(1)</script>", root.GetProperty("projectKey").GetString());
        Assert.Equal("/observer", root.GetProperty("endpoint").GetString());
        Assert.Equal("1 & 2", root.GetProperty("version").GetString());
        Assert.Equal("shop-web", root.GetProperty("serviceName").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("environment").ValueKind);
        Assert.True(root.GetProperty("replay").GetBoolean());
        Assert.True(root.GetProperty("errors").GetBoolean());
        Assert.Equal("default", root.GetProperty("maskingLevel").GetString());
        Assert.Equal("callback", root.GetProperty("replayConsent").GetString());
    }

    /// <summary>ADR 0011 section 4: consent is the app's to give; the browser is told only how to ask for it.</summary>
    [Theory]
    [InlineData(ReplayConsentMode.Callback, "callback")]
    [InlineData(ReplayConsentMode.PreApproved, "preapproved")]
    [InlineData((ReplayConsentMode)7, "callback")]
    public void The_replay_consent_mode_reaches_the_browser_config(ReplayConsentMode mode, string expected)
    {
        var settings = Resolve(o =>
        {
            o.ProjectKey = "shop";
            o.IngestEndpoint = "/observer";
            o.ReplayConsent = mode;
        });

        Assert.Equal(expected, settings.Client!.ReplayConsent);
        using var doc = JsonDocument.Parse(settings.ClientJson());
        Assert.Equal(expected, doc.RootElement.GetProperty("replayConsent").GetString());
    }

    [Theory]
    [InlineData(ReplayMaskingLevel.Inputs, "inputs")]
    [InlineData(ReplayMaskingLevel.Default, "default")]
    [InlineData(ReplayMaskingLevel.Strict, "strict")]
    public void The_masking_level_reaches_the_browser_config(ReplayMaskingLevel level, string expected)
    {
        var settings = Resolve(o =>
        {
            o.ProjectKey = "shop";
            o.IngestEndpoint = "/observer";
            o.MaskingLevel = level;
        });

        Assert.Equal(expected, settings.Client!.MaskingLevel);
        using var doc = JsonDocument.Parse(settings.ClientJson());
        Assert.Equal(expected, doc.RootElement.GetProperty("maskingLevel").GetString());
    }

    [Fact]
    public void A_masking_level_outside_the_enum_fails_closed_to_strict()
    {
        var settings = Resolve(o =>
        {
            o.ProjectKey = "shop";
            o.IngestEndpoint = "/observer";
            o.MaskingLevel = (ReplayMaskingLevel)7;
        });

        Assert.Equal("strict", settings.Client!.MaskingLevel);
    }

    [Fact]
    public void Capture_defaults_to_on()
    {
        var options = new TampObserverBlazorOptions();

        Assert.True(options.CaptureReplay);
        Assert.True(options.CaptureErrors);
        Assert.Equal(ReplayMaskingLevel.Default, options.MaskingLevel);
        // Consent is never assumed: the default asks the app, and with no handler nothing is sent.
        Assert.Equal(ReplayConsentMode.Callback, options.ReplayConsent);
    }
}
