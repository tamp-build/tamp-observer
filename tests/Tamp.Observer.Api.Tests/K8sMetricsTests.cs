using Tamp.Observer.Api;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// K8sMetrics feeds the health page's per-component CPU, memory, restarts and readiness (TOBS-33). The parsing
/// is where it can be wrong without anyone noticing: a unit slip turns 256Mi into 256 bytes or a 3m CPU reading
/// into 3 cores, and the page still renders a perfectly plausible number. These pin the Kubernetes quantity
/// rules and the pod/metrics merge, which are pure functions over JSON.
/// </summary>
public sealed class K8sMetricsTests
{
    // ---- CPU quantities ----

    [Theory]
    // plain cores, integer and decimal
    [InlineData("0", 0L)]
    [InlineData("1", 1000L)]
    [InlineData("2", 2000L)]
    [InlineData("+2", 2000L)]
    [InlineData("0.5", 500L)]
    [InlineData(".5", 500L)]
    [InlineData("1.25", 1250L)]
    // milli
    [InlineData("3m", 3L)]
    [InlineData("250m", 250L)]
    [InlineData("1500m", 1500L)]
    // micro and nano (metrics.k8s.io reports usage in nanocores)
    [InlineData("1500u", 2L)]
    [InlineData("2000u", 2L)]
    [InlineData("1000000n", 1L)]
    [InlineData("5000000n", 5L)]
    [InlineData("1500000000n", 1500L)]
    // decimal SI
    [InlineData("1k", 1_000_000L)]
    [InlineData("2K", 2_000_000L)]
    [InlineData("1M", 1_000_000_000L)]
    // exponent forms, either case, signed
    [InlineData("1e3", 1_000_000L)]
    [InlineData("1E3", 1_000_000L)]
    [InlineData("5E-1", 500L)]
    [InlineData("5e-1", 500L)]
    [InlineData("12e+1", 120_000L)]
    [InlineData("1.5e0", 1500L)]
    [InlineData("0e40", 0L)]
    // fractional millicores round up, as Kubernetes' Quantity.MilliValue() does
    [InlineData("123456n", 1L)]
    [InlineData("1n", 1L)]
    [InlineData("0.0001", 1L)]
    [InlineData("1e-12", 1L)]
    [InlineData("1e-40", 1L)]
    [InlineData("1500500n", 2L)]
    public void Cpu_quantities_convert_to_whole_millicores_for_every_form_in_the_grammar(string quantity, long expected)
    {
        Assert.Equal(expected, K8sMetrics.Millicores(quantity));
    }

    [Fact]
    public void E_alone_is_exa_but_E_followed_by_a_number_is_an_exponent_for_cpu_too()
    {
        Assert.Equal(9_000_000_000_000_000_000L, K8sMetrics.Millicores("9P")); // 9e18 millicores, just under long.MaxValue
        Assert.Null(K8sMetrics.Millicores("1E")); // 1 exa-core is 10^21 millicores: valid, but not representable
        Assert.Equal(3_000_000L, K8sMetrics.Millicores("3E3"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("garbage")]
    [InlineData("m")]            // no number
    [InlineData("12Q")]          // unknown suffix
    [InlineData("1 m")]          // space inside the quantity
    [InlineData("1.2.3")]
    [InlineData("1e")]           // exponent with no digits
    [InlineData("0x10")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e40")]         // valid quantity, but past long.MaxValue millicores
    [InlineData("1e99999999999")]
    [InlineData("1e2147483647")]
    [InlineData("9223372036854775808m")]
    public void Missing_unparseable_or_unrepresentable_cpu_is_unknown_not_zero(string? quantity)
    {
        // Null is shown as unknown; zero would claim the pod uses no CPU.
        Assert.Null(K8sMetrics.Millicores(quantity));
    }

    // ---- memory quantities ----

    [Theory]
    // no suffix: plain bytes
    [InlineData("1024", 1024L)]
    [InlineData("+1024", 1024L)]
    [InlineData("0", 0L)]
    // binary SI
    [InlineData("1Ki", 1024L)]
    [InlineData("256Mi", 256L * 1024 * 1024)]
    [InlineData("2Gi", 2L * 1024 * 1024 * 1024)]
    [InlineData("1Ti", 1L << 40)]
    [InlineData("1Pi", 1L << 50)]
    [InlineData("1Ei", 1L << 60)]
    [InlineData("1.5Gi", 1610612736L)]
    [InlineData(".5Ki", 512L)]
    // decimal SI (k is the grammar's kilo; K is accepted as well)
    [InlineData("1k", 1000L)]
    [InlineData("1K", 1000L)]
    [InlineData("5M", 5_000_000L)]
    [InlineData("3G", 3_000_000_000L)]
    [InlineData("1T", 1_000_000_000_000L)]
    [InlineData("2P", 2_000_000_000_000_000L)]
    [InlineData("1E", 1_000_000_000_000_000_000L)]
    // decimal exponent, either case, signed
    [InlineData("1e3", 1000L)]
    [InlineData("1E3", 1000L)]
    [InlineData("12e+6", 12_000_000L)]
    [InlineData("1.5e9", 1_500_000_000L)]
    [InlineData("5e-1", 1L)]
    [InlineData("0e40", 0L)]
    // milli: fractional bytes round up, as Kubernetes' Quantity.Value() does
    [InlineData("129m", 1L)]
    [InlineData("1500m", 2L)]
    [InlineData("2000m", 2L)]
    public void Memory_quantities_convert_to_bytes_for_every_suffix_in_the_grammar(string quantity, long expected)
    {
        Assert.Equal(expected, K8sMetrics.MemoryBytes(quantity));
    }

    [Fact]
    public void Binary_and_decimal_suffixes_are_not_confused()
    {
        // Mi vs M is a ~5% difference: small enough to look right on a dashboard, which is why it is pinned.
        Assert.NotEqual(K8sMetrics.MemoryBytes("100M"), K8sMetrics.MemoryBytes("100Mi"));
        Assert.Equal(100L * 1024 * 1024, K8sMetrics.MemoryBytes("100Mi"));
    }

    [Fact]
    public void Milli_is_a_thousandth_of_a_byte_not_a_megabyte_or_a_byte()
    {
        // The bug this replaces read "129m" as 129 bytes. 129,000m is 129 bytes.
        Assert.Equal(129L, K8sMetrics.MemoryBytes("129000m"));
        Assert.Equal(1L, K8sMetrics.MemoryBytes("129m"));
    }

    [Fact]
    public void E_alone_is_exa_but_E_followed_by_a_number_is_an_exponent()
    {
        Assert.Equal(3_000_000_000_000_000_000L, K8sMetrics.MemoryBytes("3E"));
        Assert.Equal(3_000L, K8sMetrics.MemoryBytes("3E3"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Mi")]          // no number
    [InlineData("garbage")]
    [InlineData("12Q")]         // unknown suffix
    [InlineData("12 Mi")]       // space inside the quantity
    [InlineData("1KiB")]        // not a Kubernetes suffix
    [InlineData("1.2.3")]
    [InlineData("1e")]          // exponent with no digits
    [InlineData("8Ei")]         // valid quantity, but past long.MaxValue bytes
    [InlineData("1e40")]
    [InlineData("1e99999999999")]
    public void Missing_unparseable_or_unrepresentable_memory_is_unknown_not_zero(string? quantity)
    {
        // Null is shown as unknown; zero would claim the pod uses no memory.
        Assert.Null(K8sMetrics.MemoryBytes(quantity));
    }

    // ---- merge ----

    private const string Pods = """
        {
          "items": [
            {
              "metadata": { "name": "api-0" },
              "status": {
                "phase": "Running",
                "startTime": "2026-12-01T10:00:00Z",
                "containerStatuses": [
                  { "name": "api", "ready": true, "restartCount": 2 },
                  { "name": "sidecar", "ready": true, "restartCount": 1 }
                ]
              }
            },
            {
              "metadata": { "name": "worker-0" },
              "status": {
                "phase": "Running",
                "containerStatuses": [
                  { "name": "worker", "ready": false, "restartCount": 0 }
                ]
              }
            },
            {
              "metadata": { "name": "pending-0" },
              "status": { "phase": "Pending" }
            },
            {
              "metadata": { "name": "bare-0" }
            }
          ]
        }
        """;

    private const string Metrics = """
        {
          "items": [
            {
              "metadata": { "name": "api-0" },
              "containers": [
                { "name": "api", "usage": { "cpu": "120m", "memory": "200Mi" } },
                { "name": "sidecar", "usage": { "cpu": "5000000n", "memory": "56Mi" } }
              ]
            },
            {
              "metadata": { "name": "worker-0" },
              "containers": [ { "name": "worker" } ]
            }
          ]
        }
        """;

    [Fact]
    public void Cpu_and_memory_are_summed_across_a_pods_containers()
    {
        var api = K8sMetrics.Merge(Pods, Metrics).Single(p => p.Pod == "api-0");

        Assert.Equal(125, api.CpuMillicores); // 120m + 5,000,000n (5m)
        Assert.Equal(256L * 1024 * 1024, api.MemoryBytes);         // 200Mi + 56Mi
    }

    [Fact]
    public void Restarts_are_summed_and_ready_needs_every_container_ready()
    {
        var pods = K8sMetrics.Merge(Pods, Metrics);
        var api = pods.Single(p => p.Pod == "api-0");
        var worker = pods.Single(p => p.Pod == "worker-0");

        Assert.Equal(3, api.Restarts);
        Assert.True(api.Ready);
        Assert.True(api.Running);
        Assert.False(worker.Ready); // one unready container makes the pod unready
        Assert.True(worker.Running);
    }

    [Fact]
    public void A_pod_with_no_container_statuses_is_not_ready_and_only_Running_phase_counts_as_running()
    {
        var pods = K8sMetrics.Merge(Pods, Metrics);
        var pending = pods.Single(p => p.Pod == "pending-0");
        var bare = pods.Single(p => p.Pod == "bare-0");

        Assert.False(pending.Ready);
        Assert.False(pending.Running);
        Assert.Equal(0, pending.Restarts);
        Assert.False(bare.Ready);
        Assert.False(bare.Running);
        Assert.Null(bare.StartedAt);
    }

    [Fact]
    public void Start_time_is_parsed_when_present()
    {
        var api = K8sMetrics.Merge(Pods, Metrics).Single(p => p.Pod == "api-0");

        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), api.StartedAt);
    }

    [Fact]
    public void A_pod_absent_from_metrics_reports_null_usage_not_zero()
    {
        // Null means "unknown" and the page shows a dash; zero would claim the pod is idle.
        var pending = K8sMetrics.Merge(Pods, Metrics).Single(p => p.Pod == "pending-0");

        Assert.Null(pending.CpuMillicores);
        Assert.Null(pending.MemoryBytes);
    }

    [Fact]
    public void A_pod_in_metrics_with_no_usage_reports_zero()
    {
        var worker = K8sMetrics.Merge(Pods, Metrics).Single(p => p.Pod == "worker-0");

        Assert.Equal(0, worker.CpuMillicores);
        Assert.Equal(0, worker.MemoryBytes);
    }

    [Fact]
    public void One_unparseable_container_cpu_makes_the_pods_cpu_unknown_rather_than_under_counted()
    {
        const string metrics = """
            { "items": [ { "metadata": { "name": "api-0" },
                           "containers": [ { "usage": { "cpu": "10m", "memory": "64Mi" } },
                                           { "usage": { "cpu": "lots", "memory": "5Mi" } } ] } ] }
            """;

        var api = K8sMetrics.Merge(Pods, metrics).Single(p => p.Pod == "api-0");

        Assert.Null(api.CpuMillicores);
        Assert.Equal(69L * 1024 * 1024, api.MemoryBytes); // memory is unaffected
    }

    [Fact]
    public void A_container_with_no_cpu_usage_field_makes_the_pods_cpu_unknown()
    {
        const string metrics = """
            { "items": [ { "metadata": { "name": "api-0" },
                           "containers": [ { "usage": { "cpu": "10m", "memory": "64Mi" } },
                                           { "usage": { "memory": "5Mi" } } ] } ] }
            """;

        Assert.Null(K8sMetrics.Merge(Pods, metrics).Single(p => p.Pod == "api-0").CpuMillicores);
    }

    [Fact]
    public void One_unparseable_container_memory_makes_the_pods_memory_unknown_rather_than_under_counted()
    {
        // Summing only the readable containers would report a confident, too-small number.
        const string metrics = """
            { "items": [ { "metadata": { "name": "api-0" },
                           "containers": [ { "usage": { "cpu": "10m", "memory": "64Mi" } },
                                           { "usage": { "cpu": "5m", "memory": "lots" } } ] } ] }
            """;

        var api = K8sMetrics.Merge(Pods, metrics).Single(p => p.Pod == "api-0");

        Assert.Null(api.MemoryBytes);
        Assert.Equal(15, api.CpuMillicores); // CPU is unaffected
    }

    [Fact]
    public void Without_a_metrics_server_every_pod_is_status_only()
    {
        var pods = K8sMetrics.Merge(Pods, metricsJson: null);

        Assert.Equal(4, pods.Count);
        Assert.All(pods, p => Assert.Null(p.CpuMillicores));
        Assert.All(pods, p => Assert.Null(p.MemoryBytes));
        Assert.Equal(3, pods.Single(p => p.Pod == "api-0").Restarts); // status still flows
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "items": null }""")]
    [InlineData("""{ "items": {} }""")]
    public void A_list_without_an_items_array_yields_no_pods(string podsJson)
    {
        Assert.Empty(K8sMetrics.Merge(podsJson, podsJson));
    }

    // ---- the not-in-a-cluster fast paths ----

    [Fact]
    public async Task Outside_a_cluster_it_returns_empty_without_trying_the_network()
    {
        using var dir = new TempDir();

        var pods = await K8sMetrics.TryReadAsync(dir.Path, _ => null, CancellationToken.None);

        Assert.Empty(pods);
    }

    [Fact]
    public async Task The_public_entry_point_returns_empty_on_a_machine_with_no_service_account()
    {
        // Test machines and CI runners are not pods; the health page must fall back, not throw.
        Assert.Empty(await K8sMetrics.TryReadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task No_namespace_from_the_environment_or_the_service_account_returns_empty()
    {
        using var dir = new TempDir();
        using var cert = FakeApiServer.CreateCert();
        dir.Write("token", "t");
        dir.Write("ca.crt", cert.ExportCertificatePem());

        var pods = await K8sMetrics.TryReadAsync(dir.Path, _ => null, CancellationToken.None);

        Assert.Empty(pods);
    }

    [Fact]
    public async Task An_unreadable_ca_certificate_is_swallowed_and_returns_empty()
    {
        using var dir = new TempDir();
        dir.Write("token", "t");
        dir.Write("ca.crt", "not a pem");

        var pods = await K8sMetrics.TryReadAsync(dir.Path, _ => "ns", CancellationToken.None);

        Assert.Empty(pods);
    }
}

/// <summary>A throwaway directory standing in for the service-account mount.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("k8s-sa-").FullName;

    public void Write(string name, string content) => File.WriteAllText(System.IO.Path.Combine(Path, name), content);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch (IOException) { /* best effort */ }
    }
}
