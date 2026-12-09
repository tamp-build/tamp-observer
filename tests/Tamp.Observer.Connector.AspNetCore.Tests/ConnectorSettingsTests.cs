using OpenTelemetry.Exporter;
using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// The configuration contract: explicit options win, the standard OTel environment fills what is unset, the
/// connector is off without an endpoint or a project key, and the exporter gets the right endpoint per signal.
/// </summary>
public sealed class ConnectorSettingsTests
{
    private static ConnectorSettings Resolve(Action<TampObserverConnectorOptions> configure, params (string, string)[] env)
    {
        var options = new TampObserverConnectorOptions();
        configure(options);
        return ConnectorSettings.Resolve(options, TestConfig.From(env));
    }

    [Fact]
    public void Environment_fills_every_unset_option()
    {
        var s = Resolve(_ => { },
            ("OTEL_EXPORTER_OTLP_ENDPOINT", "https://collector.example:4318"),
            ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"),
            ("OTEL_EXPORTER_OTLP_HEADERS", "Authorization=Bearer%20env-token,X-Tenant=acme"),
            ("OTEL_SERVICE_NAME", "orders"),
            ("OTEL_RESOURCE_ATTRIBUTES",
                "tamp.project.key=proj-1,service.namespace=backend,service.version=2.3.4,deployment.environment=staging,service.instance.id=pod-7"));

        Assert.True(s.Enabled);
        Assert.Equal(new Uri("https://collector.example:4318"), s.Endpoint);
        Assert.Equal(OtlpExportProtocol.HttpProtobuf, s.Protocol);
        Assert.Equal("proj-1", s.ProjectKey);
        Assert.Equal("orders", s.ServiceName);
        Assert.Equal("backend", s.ServiceNamespace);
        Assert.Equal("2.3.4", s.ServiceVersion);
        Assert.Equal("staging", s.DeploymentEnvironment);
        Assert.Equal("pod-7", s.ServiceInstanceId);
        Assert.Equal(["Authorization", "X-Tenant"], s.Headers.Select(h => h.Key));
        Assert.Equal("Bearer env-token", s.Headers[0].Value.Reveal());
    }

    [Fact]
    public void Explicit_options_win_over_the_environment()
    {
        var s = Resolve(o =>
            {
                o.CollectorEndpoint = "http://explicit:4317";
                o.Protocol = OtlpExportProtocol.Grpc;
                o.ProjectKey = "explicit-key";
                o.ServiceName = "explicit-svc";
                o.ServiceNamespace = "explicit-ns";
                o.ServiceVersion = "9.9.9";
                o.DeploymentEnvironment = "prod";
                o.ServiceInstanceId = "explicit-pod";
            },
            ("OTEL_EXPORTER_OTLP_ENDPOINT", "https://env:4318"),
            ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf"),
            ("OTEL_SERVICE_NAME", "env-svc"),
            ("OTEL_RESOURCE_ATTRIBUTES",
                "tamp.project.key=env-key,service.namespace=env-ns,service.version=1.0.0,deployment.environment=dev,service.instance.id=env-pod"));

        Assert.Equal(new Uri("http://explicit:4317"), s.Endpoint);
        Assert.Equal(OtlpExportProtocol.Grpc, s.Protocol);
        Assert.Equal("explicit-key", s.ProjectKey);
        Assert.Equal("explicit-svc", s.ServiceName);
        Assert.Equal("explicit-ns", s.ServiceNamespace);
        Assert.Equal("9.9.9", s.ServiceVersion);
        Assert.Equal("prod", s.DeploymentEnvironment);
        Assert.Equal("explicit-pod", s.ServiceInstanceId);
    }

    [Fact]
    public void Service_name_falls_back_through_OTEL_SERVICE_NAME_then_resource_attributes_then_default()
    {
        Assert.Equal("from-env",
            Resolve(_ => { }, ("OTEL_SERVICE_NAME", "from-env"), ("OTEL_RESOURCE_ATTRIBUTES", "service.name=from-attrs")).ServiceName);
        Assert.Equal("from-attrs",
            Resolve(_ => { }, ("OTEL_RESOURCE_ATTRIBUTES", "service.name=from-attrs")).ServiceName);
        Assert.Equal("unknown-service", Resolve(_ => { }).ServiceName);
    }

    [Fact]
    public void Deployment_environment_name_is_accepted_from_resource_attributes()
    {
        var s = Resolve(_ => { }, ("OTEL_RESOURCE_ATTRIBUTES", "deployment.environment.name=qa"));
        Assert.Equal("qa", s.DeploymentEnvironment);
    }

    [Fact]
    public void Resource_attribute_values_are_percent_decoded_and_malformed_entries_skipped()
    {
        var s = Resolve(_ => { }, ("OTEL_RESOURCE_ATTRIBUTES", "junk, tamp.project.key = my%20key ,=novalue"));
        Assert.Equal("my key", s.ProjectKey);
    }

    [Fact]
    public void Protocol_defaults_to_grpc_and_rejects_unsupported_values()
    {
        Assert.Equal(OtlpExportProtocol.Grpc, Resolve(_ => { }).Protocol);
        Assert.Equal(OtlpExportProtocol.Grpc, Resolve(_ => { }, ("OTEL_EXPORTER_OTLP_PROTOCOL", "GRPC")).Protocol);
        var ex = Assert.Throws<InvalidOperationException>(() => Resolve(_ => { }, ("OTEL_EXPORTER_OTLP_PROTOCOL", "http/json")));
        Assert.Contains("http/json", ex.Message);
    }

    [Fact]
    public void Missing_endpoint_disables_without_throwing()
    {
        var s = Resolve(o => o.ProjectKey = "k");
        Assert.False(s.Enabled);
        Assert.Contains("endpoint", s.DisabledReason);
    }

    [Fact]
    public void Missing_project_key_disables_without_throwing()
    {
        var s = Resolve(o => o.CollectorEndpoint = "http://localhost:4317");
        Assert.False(s.Enabled);
        Assert.Contains("project key", s.DisabledReason);
    }

    [Fact]
    public void An_endpoint_that_is_not_an_http_url_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => Resolve(o =>
        {
            o.ProjectKey = "k";
            o.CollectorEndpoint = "collector:4317";
        }));
    }

    [Fact]
    public void Explicit_headers_merge_over_environment_headers_by_name()
    {
        var s = Resolve(o =>
            {
                o.Headers["x-tenant"] = new ConnectorSecret("explicit-tenant");
                o.Headers["X-Extra"] = new ConnectorSecret("extra");
            },
            ("OTEL_EXPORTER_OTLP_HEADERS", "X-Tenant=env-tenant,X-Env-Only=env"));

        var headers = s.Headers.ToDictionary(h => h.Key, h => h.Value.Reveal(), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(3, headers.Count);
        Assert.Equal("explicit-tenant", headers["X-Tenant"]);
        Assert.Equal("env", headers["X-Env-Only"]);
        Assert.Equal("extra", headers["X-Extra"]);
    }

    [Fact]
    public void Authorization_option_wins_over_every_other_authorization_source()
    {
        var s = Resolve(o =>
            {
                o.Headers["authorization"] = new ConnectorSecret("Basic from-headers");
                o.Authorization = new ConnectorSecret("Bearer from-option");
            },
            ("OTEL_EXPORTER_OTLP_HEADERS", "Authorization=Bearer%20from-env"));

        var auth = Assert.Single(s.Headers);
        Assert.Equal("Authorization", auth.Key);
        Assert.Equal("Bearer from-option", auth.Value.Reveal());
    }

    [Fact]
    public void A_header_value_with_a_comma_is_rejected_without_echoing_the_value()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            Resolve(o => o.Headers["X-Key"] = new ConnectorSecret("sec,ret")));
        Assert.Contains("X-Key", ex.Message);
        Assert.DoesNotContain("sec,ret", ex.Message);
    }

    [Fact]
    public void Grpc_uses_the_endpoint_as_is_for_every_signal()
    {
        var s = Resolve(o =>
        {
            o.ProjectKey = "k";
            o.CollectorEndpoint = "http://collector:4317";
        });

        foreach (var signal in Enum.GetValues<OtlpSignal>())
            Assert.Equal(new Uri("http://collector:4317"), s.SignalEndpoint(signal));
    }

    [Theory]
    [InlineData("https://collector:4318")]
    [InlineData("https://collector:4318/")]
    public void Http_protobuf_appends_the_signal_path(string endpoint)
    {
        var s = Resolve(o =>
        {
            o.ProjectKey = "k";
            o.CollectorEndpoint = endpoint;
            o.Protocol = OtlpExportProtocol.HttpProtobuf;
        });

        Assert.Equal(new Uri("https://collector:4318/v1/traces"), s.SignalEndpoint(OtlpSignal.Traces));
        Assert.Equal(new Uri("https://collector:4318/v1/metrics"), s.SignalEndpoint(OtlpSignal.Metrics));
        Assert.Equal(new Uri("https://collector:4318/v1/logs"), s.SignalEndpoint(OtlpSignal.Logs));
    }

    [Fact]
    public void Http_protobuf_keeps_a_base_path_on_the_endpoint()
    {
        var s = Resolve(o =>
        {
            o.ProjectKey = "k";
            o.CollectorEndpoint = "https://gateway.example/otlp";
            o.Protocol = OtlpExportProtocol.HttpProtobuf;
        });

        Assert.Equal(new Uri("https://gateway.example/otlp/v1/traces"), s.SignalEndpoint(OtlpSignal.Traces));
    }

    [Fact]
    public void ApplyTo_sets_protocol_endpoint_and_headers_on_every_signal_exporter()
    {
        var s = Resolve(o =>
        {
            o.ProjectKey = "k";
            o.CollectorEndpoint = "https://collector:4318";
            o.Protocol = OtlpExportProtocol.HttpProtobuf;
            o.Authorization = new ConnectorSecret("Bearer abc==");
        });

        foreach (var (signal, path) in new[] { (OtlpSignal.Traces, "/v1/traces"), (OtlpSignal.Metrics, "/v1/metrics"), (OtlpSignal.Logs, "/v1/logs") })
        {
            var exporter = new OtlpExporterOptions();
            s.ApplyTo(exporter, signal);
            Assert.Equal(OtlpExportProtocol.HttpProtobuf, exporter.Protocol);
            Assert.Equal(path, exporter.Endpoint.AbsolutePath);
            Assert.Equal("Authorization=Bearer%20abc%3D%3D", exporter.Headers);
        }
    }

    [Fact]
    public void ApplyTo_clears_headers_when_none_are_configured_so_the_exporter_does_not_reread_the_environment()
    {
        var s = Resolve(o =>
        {
            o.ProjectKey = "k";
            o.CollectorEndpoint = "http://collector:4317";
        });
        var exporter = new OtlpExporterOptions { Headers = "Leaked=from-env" };
        s.ApplyTo(exporter, OtlpSignal.Traces);
        Assert.Equal("", exporter.Headers);
    }
}
