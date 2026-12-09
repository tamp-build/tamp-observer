using System.Security.Cryptography.X509Certificates;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tamp.Observer.Api;

// Per-component runtime metrics from the in-cluster Kubernetes API (README 7.8, TOBS-33). Reads pod status
// (restarts, start time, readiness) from the core API and CPU/memory from the metrics.k8s.io API, keyed by pod.
// Best-effort by design: outside a cluster, without the RBAC to list pods, or with no metrics-server, every call
// fails fast and returns empty, so the health page falls back to the static component list rather than erroring.

public sealed record PodMetrics(
    string Pod, double? CpuMillicores, long? MemoryBytes, int Restarts, DateTimeOffset? StartedAt, bool Ready, bool Running);

public static partial class K8sMetrics
{
    private const string SaDir = "/var/run/secrets/kubernetes.io/serviceaccount";

    public static Task<IReadOnlyList<PodMetrics>> TryReadAsync(CancellationToken ct) =>
        TryReadAsync(SaDir, Environment.GetEnvironmentVariable, ct);

    // The service-account directory and environment lookup are parameters so tests can stand in for a cluster.
    internal static async Task<IReadOnlyList<PodMetrics>> TryReadAsync(
        string saDir, Func<string, string?> env, CancellationToken ct)
    {
        try
        {
            if (!File.Exists($"{saDir}/token"))
                return []; // not running in a cluster: skip without a slow timeout.

            var token = (await File.ReadAllTextAsync($"{saDir}/token", ct)).Trim();
            var ca = X509Certificate2.CreateFromPem(await File.ReadAllTextAsync($"{saDir}/ca.crt", ct));
            var ns = env("OBSERVER_POD_NAMESPACE");
            if (string.IsNullOrWhiteSpace(ns) && File.Exists($"{saDir}/namespace"))
                ns = (await File.ReadAllTextAsync($"{saDir}/namespace", ct)).Trim();
            if (string.IsNullOrWhiteSpace(ns))
                return [];

            var host = env("KUBERNETES_SERVICE_HOST") ?? "kubernetes.default.svc";
            var port = env("KUBERNETES_SERVICE_PORT") ?? "443";

            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                {
                    if (cert is null) return false;
                    using var chain = new X509Chain();
                    chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                    chain.ChainPolicy.CustomTrustStore.Add(ca);
                    chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    return chain.Build(cert);
                },
            };
            using var http = new HttpClient(handler) { BaseAddress = new Uri($"https://{host}:{port}"), Timeout = TimeSpan.FromSeconds(5) };
            http.DefaultRequestHeaders.Authorization = new("Bearer", token);

            var podsJson = await http.GetStringAsync($"/api/v1/namespaces/{ns}/pods", ct);
            string? metricsJson = null;
            try { metricsJson = await http.GetStringAsync($"/apis/metrics.k8s.io/v1beta1/namespaces/{ns}/pods", ct); }
            catch { /* metrics-server absent or no RBAC: status-only is still useful. */ }

            return Merge(podsJson, metricsJson);
        }
        catch
        {
            return [];
        }
    }

    internal static IReadOnlyList<PodMetrics> Merge(string podsJson, string? metricsJson)
    {
        // CPU (millicores) and memory (bytes) per pod, summed across containers.
        var cpu = new Dictionary<string, double>(StringComparer.Ordinal);
        var mem = new Dictionary<string, long?>(StringComparer.Ordinal);
        if (metricsJson is not null)
        {
            using var m = JsonDocument.Parse(metricsJson);
            foreach (var item in Items(m))
            {
                var name = item.GetProperty("metadata").GetProperty("name").GetString() ?? "";
                double c = 0;
                long? b = 0; // one unparseable container makes the pod's memory unknown, not under-counted
                if (item.TryGetProperty("containers", out var containers))
                    foreach (var container in containers.EnumerateArray())
                        if (container.TryGetProperty("usage", out var usage))
                        {
                            c += Millicores(usage.TryGetProperty("cpu", out var cv) ? cv.GetString() : null);
                            var bytes = MemoryBytes(usage.TryGetProperty("memory", out var mv) ? mv.GetString() : null);
                            b = b is { } sum && bytes is { } add ? sum + add : null;
                        }
                cpu[name] = c;
                mem[name] = b;
            }
        }

        var result = new List<PodMetrics>();
        using var p = JsonDocument.Parse(podsJson);
        foreach (var item in Items(p))
        {
            var name = item.GetProperty("metadata").GetProperty("name").GetString() ?? "";
            var status = item.TryGetProperty("status", out var st) ? st : default;
            var phase = status.ValueKind == JsonValueKind.Object && status.TryGetProperty("phase", out var ph) ? ph.GetString() : null;

            var restarts = 0;
            var ready = false;
            if (status.ValueKind == JsonValueKind.Object && status.TryGetProperty("containerStatuses", out var cs) && cs.ValueKind == JsonValueKind.Array)
            {
                ready = cs.GetArrayLength() > 0;
                foreach (var c in cs.EnumerateArray())
                {
                    if (c.TryGetProperty("restartCount", out var rc)) restarts += rc.GetInt32();
                    if (!(c.TryGetProperty("ready", out var rd) && rd.GetBoolean())) ready = false;
                }
            }

            DateTimeOffset? started = null;
            if (status.ValueKind == JsonValueKind.Object && status.TryGetProperty("startTime", out var stt)
                && stt.GetString() is { } s && DateTimeOffset.TryParse(s, out var dt))
                started = dt;

            result.Add(new PodMetrics(
                name,
                cpu.TryGetValue(name, out var cc) ? cc : null,
                mem.TryGetValue(name, out var bb) ? bb : null,
                restarts, started, ready, phase == "Running"));
        }
        return result;
    }

    private static IEnumerable<JsonElement> Items(JsonDocument doc) =>
        doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray()
            : [];

    // Kubernetes CPU quantity -> millicores. e.g. "3m" = 3, "123456n" = 0.123, "1" = 1000.
    internal static double Millicores(string? q)
    {
        if (string.IsNullOrWhiteSpace(q)) return 0;
        if (q.EndsWith('n')) return Num(q) / 1_000_000.0;
        if (q.EndsWith('u')) return Num(q) / 1_000.0;
        if (q.EndsWith('m')) return Num(q);
        return Num(q) * 1000.0; // whole cores
    }

    // Kubernetes resource.Quantity grammar: <signedNumber><suffix>, where the suffix is a binary SI unit
    // (Ki Mi Gi Ti Pi Ei), a decimal SI unit (m, none, k M G T P E) or a decimal exponent (e/E <signedNumber>).
    // "1E" is exa while "1E3" is an exponent, so the exponent alternative is tried before the single letters.
    // Uppercase K is not in the grammar but is accepted as kilo, as this parser always has.
    [GeneratedRegex(@"^(?<num>[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+))(?<suffix>Ki|Mi|Gi|Ti|Pi|Ei|[eE][+-]?[0-9]+|[mkKMGTPE])?$")]
    private static partial Regex Quantity();

    // Kubernetes memory quantity -> bytes, or null when the quantity is missing or not a valid quantity, so the
    // health page shows an unknown rather than a confident wrong number. Fractional bytes round up, matching
    // Kubernetes' own Quantity.Value() (e.g. "129m" is 0.129 bytes and reads as 1).
    internal static long? MemoryBytes(string? q)
    {
        if (string.IsNullOrWhiteSpace(q)) return null;
        var m = Quantity().Match(q.Trim());
        if (!m.Success) return null;
        try
        {
            var value = decimal.Parse(m.Groups["num"].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
            var suffix = m.Groups["suffix"].Value;
            value = suffix switch
            {
                "" => value,
                "Ki" => value * (1L << 10),
                "Mi" => value * (1L << 20),
                "Gi" => value * (1L << 30),
                "Ti" => value * (1L << 40),
                "Pi" => value * (1L << 50),
                "Ei" => value * (1L << 60),
                "m" => value / 1000m,
                "k" or "K" => value * 1e3m,
                "M" => value * 1e6m,
                "G" => value * 1e9m,
                "T" => value * 1e12m,
                "P" => value * 1e15m,
                "E" => value * 1e18m,
                _ => ScaleByPowerOfTen(value, int.Parse(suffix[1..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)),
            };
            var bytes = decimal.Ceiling(value);
            return bytes is >= long.MinValue and <= long.MaxValue ? (long)bytes : null;
        }
        catch (OverflowException)
        {
            return null; // e.g. "1e40": a valid quantity, but not a byte count this can represent.
        }
    }

    private static decimal ScaleByPowerOfTen(decimal value, int exponent)
    {
        if (value == 0) return 0;
        if (exponent >= 0)
        {
            if (exponent > 60) throw new OverflowException(); // far past long.MaxValue whatever the mantissa
            for (var i = 0; i < exponent; i++) value *= 10;   // throws OverflowException past decimal's range
            return value;
        }
        // Below 10^-28 a decimal mantissa can never reach one byte, so the true value is a sliver either side of
        // zero; return one that rounds up the way that sliver would (1 byte if positive, 0 if negative).
        if (exponent < -28) return value > 0 ? 1 : 0;
        for (var i = 0; i < -exponent; i++) value /= 10;
        return value;
    }

    private static double Num(string q)
    {
        var span = q.AsSpan();
        var end = 0;
        while (end < span.Length && (char.IsDigit(span[end]) || span[end] == '.' || span[end] == '-' || span[end] == '+')) end++;
        return double.TryParse(span[..end], System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
    }
}
