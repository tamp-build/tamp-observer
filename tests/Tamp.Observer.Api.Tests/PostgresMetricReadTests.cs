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
            // TOBS-155: how the reading was combined, so the panel can say "sum of 3" rather than show one series.
            Assert.Equal("gauge", row.GetProperty("kind").GetString());
            Assert.Equal(1, row.GetProperty("points").GetInt32());
        }

        // One sparkline per name: the reading at the newest instant in each bucket, across services unless one is named.
        // A bucket with no point is null (TOBS-155), never a 0 that reads like a real one. Across services every one
        // live at that instant counts (TOBS-158): the gauge averages worker's 4 with api's latest, 10 and then 25.
        var all = await client.GetFromJsonAsync<List<MetricBucket>>(
            $"/api/projects/{project.Id}/metrics/series?{range}&name=queue.depth&buckets=4");
        var apiOnly = await client.GetFromJsonAsync<List<MetricBucket>>(
            $"/api/projects/{project.Id}/metrics/series?{range}&name=queue.depth&buckets=4&service={api.Id}");

        Assert.Equal([T0, T0 + 1_000, T0 + 2_000, T0 + 3_000], all!.Select(b => b.StartUnixNano));
        Assert.Equal([10.0, null, 7, 14.5], all!.Select(b => b.Value));
        Assert.Equal([10.0, null, null, 25], apiOnly!.Select(b => b.Value));
        using (var raw = JsonDocument.Parse(await client.GetStringAsync(
            $"/api/projects/{project.Id}/metrics/series?{range}&name=queue.depth&buckets=4")))
            Assert.Equal(
                [JsonValueKind.Number, JsonValueKind.Null, JsonValueKind.Number, JsonValueKind.Number],
                raw.RootElement.EnumerateArray().Select(b => b.GetProperty("value").ValueKind));
    }

    /// <summary>
    /// TOBS-149: a gauge whose newest point is NaN or +/-Infinity. JSON has no number for those, and the API's
    /// serializer refuses to write one, so a single such point failed the whole metrics response with a 500. The latest
    /// read now carries it as the string "NaN", "Infinity" or "-Infinity" (finite values stay numbers), and the series
    /// skips it, so the panel's sparkline is drawn from the finite points alone.
    /// </summary>
    [Fact]
    public async Task Non_finite_points_are_named_in_the_latest_read_and_skipped_in_the_series()
    {
        var project = await fx.NewProjectAsync();
        var api = new Service { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceName = "api" };
        await fx.StoreAsync(
            api,
            Point(project.Id, api.Id, "cache.hit_ratio", 0.75, T0 + 100),
            Point(project.Id, api.Id, "cache.hit_ratio", double.NaN, T0 + 200), // newer, same bucket
            Point(project.Id, api.Id, "rate.max", double.PositiveInfinity, T0 + 1_100),
            Point(project.Id, api.Id, "rate.min", double.NegativeInfinity, T0 + 1_200),
            Point(project.Id, api.Id, "up", 1, T0 + 3_000));
        using var client = fx.As(PostgresApiFixture.ViewerEmail);
        var range = $"start={T0}&end={End}";

        var response = await client.GetAsync($"/api/projects/{project.Id}/metrics?{range}");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        using (var raw = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            var values = raw.RootElement.EnumerateArray().ToDictionary(
                r => r.GetProperty("name").GetString()!, r => r.GetProperty("value").GetRawText());
            Assert.Equal("\"NaN\"", values["cache.hit_ratio"]);
            Assert.Equal("\"Infinity\"", values["rate.max"]);
            Assert.Equal("\"-Infinity\"", values["rate.min"]);
            Assert.Equal("1", values["up"]);
        }

        // The typed client reads them back as the doubles they were.
        var latest = await client.GetFromJsonAsync<List<MetricLatest>>($"/api/projects/{project.Id}/metrics?{range}");
        Assert.Equal(
            [("cache.hit_ratio", double.NaN), ("rate.max", double.PositiveInfinity), ("rate.min", double.NegativeInfinity), ("up", 1.0)],
            latest!.Select(m => (m.Name, m.Value)));

        // The NaN is the newest point of its bucket, and is skipped rather than becoming the bucket's value.
        var ratio = await client.GetFromJsonAsync<List<MetricBucket>>(
            $"/api/projects/{project.Id}/metrics/series?{range}&name=cache.hit_ratio&buckets=4");
        Assert.Equal([0.75, null, null, null], ratio!.Select(b => b.Value));
        var max = await client.GetFromJsonAsync<List<MetricBucket>>(
            $"/api/projects/{project.Id}/metrics/series?{range}&name=rate.max&buckets=4");
        Assert.Equal([null, null, null, null], max!.Select(b => b.Value));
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
