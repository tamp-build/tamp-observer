using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Tamp.Observer.Domain;
using Tamp.Observer.Symbolication;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The issue stack-trace endpoint against a real database (TOBS-80): a map uploaded through the API is parsed once,
/// by the upload, and every view is then served from the cache (TOBS-231), a re-upload of the same file is picked up
/// at once (the cache key is the stored artifact's id and upload time, read back from Postgres), a delete is
/// honoured and drops the parse, and a third-party script in the stack is never reported as missing a map.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class SymbolicationEndpointTests(PostgresApiFixture fx)
{
    private static readonly string FixtureMap =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "app.min.js.map"));

    private const string Stack =
        "TypeError: quantity is not a number: x\n"
        + "    at u (https://app.example.test/assets/app.min.js:1:555)\n"
        + "    at c (https://app.example.test/assets/app.min.js:1:631)\n"
        + "    at Object.q (https://app.example.test/assets/app.min.js:1:688)\n"
        + "    at https://cdn.example.net/lib/widget.min.js:1:200";

    private SourceMapCache Cache => fx.Services.GetRequiredService<SourceMapCache>();

    private async Task<(Guid Project, Guid Version, Guid Issue)> SeedAsync()
    {
        var project = await fx.NewProjectAsync();
        var serviceId = Guid.NewGuid();
        var version = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = serviceId, VersionString = "2.0.0", Sequence = 1 };
        var fingerprint = Guid.NewGuid().ToString("N");
        var issue = new Issue
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = serviceId, Fingerprint = fingerprint, Title = "TypeError",
            ErrorType = "TypeError", FirstSeenAtUtc = DateTimeOffset.UtcNow, LastSeenAtUtc = DateTimeOffset.UtcNow,
            FirstSeenVersionSequence = 1, LastSeenVersionSequence = 1,
        };
        var span = new IngestedSpan
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = serviceId, VersionId = version.Id,
            TraceId = Guid.NewGuid().ToString("N"), SpanId = Guid.NewGuid().ToString("N")[..16], Name = "click",
            StartUnixNano = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000, StatusCode = 2,
            Fingerprint = fingerprint, ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
            Attributes = new()
            {
                ["exception.type"] = "TypeError",
                ["exception.message"] = "quantity is not a number: x",
                ["exception.stacktrace"] = Stack,
            },
        };
        await fx.StoreAsync(new Service { Id = serviceId, ProjectId = project.Id, ServiceName = "web" }, version, issue, span);
        return (project.Id, version.Id, issue.Id);
    }

    private static async Task<SymbolArtifactView> UploadAsync(HttpClient editor, Guid project, Guid version, string map)
    {
        using var body = new StringContent(map, Encoding.UTF8, "application/json");
        var response = await editor.PutAsync($"/api/projects/{project}/versions/{version}/symbols?file=app.min.js", body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SymbolArtifactView>())!;
    }

    private static async Task<StackTraceView> StackAsync(HttpClient client, Guid project, Guid issue) =>
        (await client.GetFromJsonAsync<StackTraceView>($"/api/projects/{project}/issues/{issue}/stacktrace"))!;

    [Fact]
    public async Task A_map_is_parsed_once_served_from_the_cache_and_replaced_on_re_upload()
    {
        var (project, version, issue) = await SeedAsync();
        using var editor = fx.As(PostgresApiFixture.EditorEmail);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        var uploaded = await UploadAsync(editor, project, version, FixtureMap);
        // The upload's own parse is cached under the revision Postgres stored, so the first view loads nothing.
        Assert.True(Cache.Contains(SourceMapCacheKey.For(uploaded.Id, uploaded.UploadedAtUtc)));

        var (misses, hits, loads) = (Cache.Misses, Cache.Hits, Cache.Loads);
        var first = await StackAsync(viewer, project, issue);
        Assert.Equal((misses, hits + 1), (Cache.Misses, Cache.Hits));
        var second = await StackAsync(viewer, project, issue);
        Assert.Equal((misses, hits + 2), (Cache.Misses, Cache.Hits));

        foreach (var view in new[] { first, second })
        {
            Assert.True(view.Symbolicated);
            Assert.Equal(("checkout.js", 5), (view.Frames[0].File, view.Frames[0].Line));
            // The CDN script is third-party: not symbolicated, and not reported as a missing map either.
            Assert.False(view.Frames[3].Symbolicated);
            Assert.Empty(view.MissingArtifacts);
        }
        Assert.True(Cache.Contains(SourceMapCacheKey.For(uploaded.Id, uploaded.UploadedAtUtc)));

        // Re-upload the same file with different content: same artifact, new upload time, new parse.
        var replaced = await UploadAsync(editor, project, version, FixtureMap.Replace("checkout.js", "checkout-v2.js", StringComparison.Ordinal));
        Assert.Equal(uploaded.Id, replaced.Id);
        var afterReplace = await StackAsync(viewer, project, issue);

        Assert.Equal("checkout-v2.js", afterReplace.Frames[0].File);
        Assert.Equal((misses, loads), (Cache.Misses, Cache.Loads));
        Assert.False(Cache.Contains(SourceMapCacheKey.For(uploaded.Id, uploaded.UploadedAtUtc)));
        Assert.True(Cache.Contains(SourceMapCacheKey.For(replaced.Id, replaced.UploadedAtUtc)));
    }

    [Fact]
    public async Task A_deleted_map_is_no_longer_applied_and_its_parse_is_dropped()
    {
        var (project, version, issue) = await SeedAsync();
        using var editor = fx.As(PostgresApiFixture.EditorEmail);
        var uploaded = await UploadAsync(editor, project, version, FixtureMap);
        Assert.True((await StackAsync(editor, project, issue)).Symbolicated);
        Assert.True(Cache.Contains(SourceMapCacheKey.For(uploaded.Id, uploaded.UploadedAtUtc)));

        var deleted = await editor.DeleteAsync($"/api/projects/{project}/versions/{version}/symbols?file=app.min.js");
        var after = await StackAsync(editor, project, issue);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.False(Cache.Contains(SourceMapCacheKey.For(uploaded.Id, uploaded.UploadedAtUtc)));
        Assert.False(after.Symbolicated);
        // With no map left the release has nothing to learn the app's origin from, so every script counts again.
        Assert.Equal(["app.min.js", "widget.min.js"], after.MissingArtifacts);
    }

    [Fact]
    public async Task An_upload_over_the_cap_is_refused_and_nothing_is_stored()
    {
        var (project, version, _) = await SeedAsync();
        await using var capped = fx.Boot((SymbolLimits.MaxUploadKey, "1"));
        using var editor = PostgresApiFixture.As(capped, PostgresApiFixture.EditorEmail);
        var oversize = FixtureMap + new string(' ', 1024 * 1024);

        using var body = new StringContent(oversize, Encoding.UTF8, "application/json");
        var response = await editor.PutAsync($"/api/projects/{project}/versions/{version}/symbols?file=app.min.js", body);
        var listed = await editor.GetFromJsonAsync<SymbolsOverview>($"/api/projects/{project}/symbols");

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(Assert.Single(listed!.Versions).Maps);
    }
}
