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
    [InlineData("3m", 3)]
    [InlineData("250m", 250)]
    [InlineData("123456n", 0.123456)]
    [InlineData("1500u", 1.5)]
    [InlineData("1", 1000)]
    [InlineData("2", 2000)]
    [InlineData("0.5", 500)]
    public void Cpu_quantities_convert_to_millicores(string quantity, double expected)
    {
        Assert.Equal(expected, K8sMetrics.Millicores(quantity), precision: 9);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("garbage")]
    public void Missing_or_unparseable_cpu_reads_as_zero_rather_than_throwing(string? quantity)
    {
        Assert.Equal(0, K8sMetrics.Millicores(quantity));
    }

    // ---- memory quantities ----

    [Theory]
    [InlineData("1024", 1024L)]
    [InlineData("1Ki", 1024L)]
    [InlineData("256Mi", 256L * 1024 * 1024)]
    [InlineData("2Gi", 2L * 1024 * 1024 * 1024)]
    [InlineData("1Ti", 1024L * 1024 * 1024 * 1024)]
    [InlineData("1K", 1000L)]
    [InlineData("5M", 5_000_000L)]
    [InlineData("3G", 3_000_000_000L)]
    [InlineData("1T", 1_000_000_000_000L)]
    [InlineData("1.5Gi", 1610612736L)]
    public void Memory_quantities_convert_to_bytes_honouring_binary_and_decimal_suffixes(string quantity, long expected)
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

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Mi")]
    public void Missing_or_unparseable_memory_reads_as_zero(string? quantity)
    {
        Assert.Equal(0, K8sMetrics.MemoryBytes(quantity));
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

        Assert.Equal(125, api.CpuMillicores!.Value, precision: 9); // 120m + 5,000,000n (5m)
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
