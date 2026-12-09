using System.Net.Http.Json;
using System.Text.Json;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-138: the two metric reads the Overview's Metrics panel is built from, against a real database holding metric
/// rows as the evaluator stores them. The panel renders when <c>/metrics</c> returns rows (one per name and service,
/// read as <c>name</c>, <c>serviceId</c> and <c>value</c>) and draws each name's sparkline from <c>/metrics/series</c>
/// (read as <c>value</c> per bucket). Until metrics parsed, both came back empty and the panel never showed.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class PostgresMetricReadTests(PostgresApiFixture fx)
{
    private const long T0 = 1_790_000_000_000_000_000;
    private const long End = T0 + 4_000;

    [Fact]
    public async Task Stored_metric_points_serve_the_overview_metrics_panel()
    {
        var project = await fx.NewProjectAsync();
        var other = await fx.NewProjectAsync();
        var api = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "api" };
        var worker = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "worker" };
        await fx.StoreAsync(
            api, worker,
            Point(project.Id, api.Id, "queue.depth", 10, T0 + 100),
            Point(project.Id, api.Id, "queue.depth", 25, T0 + 3_100),
            Point(project.Id, worker.Id, "queue.depth", 4, T0 + 2_100),
            Point(project.Id, api.Id, "up", 1, T0 + 3_000),
            Point(project.Id, api.Id, "queue.depth", 99, End + 1), // after the window
            Point(other.Id, Guid.NewGuid(), "queue.depth", 77, T0 + 3_500)); // another project
        using var client = fx.As(PostgresApiFixture.ViewerEmail);
        var range = $"start={T0}&end={End}";

        var latest = await client.GetFromJsonAsync<List<MetricLatest>>($"/api/projects/{project.Id}/metrics?{range}");

        Assert.Equal(
            [("queue.depth", api.Id, 25.0, T0 + 3_100), ("queue.depth", worker.Id, 4.0, T0 + 2_100), ("up", api.Id, 1.0, T0 + 3_000)],
            latest!.Select(m => (m.Name, m.ServiceId, m.Value, m.TimeUnixNano)).OrderBy(m => m.Name, StringComparer.Ordinal).ThenByDescending(m => m.Value));

        // The fields the panel reads, by the names the generated client gives them.
        using (var raw = JsonDocument.Parse(await client.GetStringAsync($"/api/projects/{project.Id}/metrics?{range}")))
        {
            var row = raw.RootElement.EnumerateArray().First();
            Assert.Equal(JsonValueKind.String, row.GetProperty("name").ValueKind);
            Assert.Equal(JsonValueKind.String, row.GetProperty("serviceId").ValueKind);
            Assert.Equal(JsonValueKind.Number, row.GetProperty("value").ValueKind);
        }

        // One sparkline per name: the last value in each bucket, across services unless one is named.
        var all = await client.GetFromJsonAsync<List<MetricBucket>>(
            $"/api/projects/{project.Id}/metrics/series?{range}&name=queue.depth&buckets=4");
        var apiOnly = await client.GetFromJsonAsync<List<MetricBucket>>(
            $"/api/projects/{project.Id}/metrics/series?{range}&name=queue.depth&buckets=4&service={api.Id}");

        Assert.Equal([T0, T0 + 1_000, T0 + 2_000, T0 + 3_000], all!.Select(b => b.StartUnixNano));
        Assert.Equal([10.0, 0, 4, 25], all!.Select(b => b.Value));
        Assert.Equal([10.0, 0, 0, 25], apiOnly!.Select(b => b.Value));
    }

    private static IngestedMetric Point(Guid projectId, Guid serviceId, string name, double value, long at) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = projectId,
        ServiceId = serviceId,
        VersionId = Guid.NewGuid(),
        Name = name,
        Value = value,
        TimeUnixNano = at,
        ReceiptId = "receipt-" + Guid.NewGuid().ToString("N"),
        ReceivedAt = DateTimeOffset.UtcNow,
    };
}
