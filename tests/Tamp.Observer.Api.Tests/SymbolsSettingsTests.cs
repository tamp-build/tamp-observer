using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The Symbols settings page (TOBS-70): per-release map listing, the scripts captured stacks reference with no
/// map, map delete, the recorded uploader, and the role gates on the new routes.
/// </summary>
public sealed class SymbolsSettingsTests
{
    private static readonly Guid P = Guid.NewGuid(), S = Guid.NewGuid();
    private const string Map = """{"version":3,"file":"app.min.js","sources":["app.js"],"names":[],"mappings":"AAAA"}""";

    private static ServiceVersion Version(Guid project, long sequence, Guid? service = null) => new()
    {
        Id = Guid.NewGuid(), ProjectId = project, ServiceId = service ?? S, VersionString = "1." + sequence, Sequence = sequence,
    };

    private static SymbolArtifact Artifact(ServiceVersion v, string file, string? by = "dev@example.test") => new()
    {
        ProjectId = v.ProjectId, ServiceId = v.ServiceId, VersionId = v.Id, Kind = SymbolKind.JavaScriptSourceMap,
        GeneratedFile = file, Content = Map, Bytes = Map.Length, UploadedAtUtc = DateTimeOffset.UnixEpoch, UploadedBy = by,
    };

    private static int Status(IResult r) => ((IStatusCodeHttpResult)r).StatusCode ?? 0;

    // ---- missing-script derivation ----

    [Fact]
    public void Missing_scripts_are_browser_frames_without_a_map_counted_per_stack()
    {
        string[] stacks =
        [
            // vendor.js appears twice in one stack but counts once for it.
            "TypeError: x\n    at a (https://h/assets/app.min.js?v=3:1:10)\n    at b (https://h/vendor.js:2:5)\n    at c (https://h/vendor.js:9:1)",
            "Error\n    at d (https://h/vendor.js:4:4)\n    at e (https://cdn.example.test/chunk-7.js:1:99)",
            // Not browser scripts: node internals, a local path, and a .NET frame.
            "Error\n    at f (node:internal/process:1:1)\n    at g (/srv/app/server.js:3:3)\n   at Ns.Type.M() in C:\\src\\T.cs:line 4",
        ];

        var missing = SymbolsSettings.MissingScripts(stacks, ["app.min.js"]);

        // chunk-7.js is served from an origin no mapped script comes from, so it is third-party (TOBS-80).
        Assert.Equal([new MissingScriptView("vendor.js", 2)], missing);
    }

    [Fact]
    public void Missing_scripts_learn_the_app_origins_across_every_scanned_stack()
    {
        string[] stacks =
        [
            "TypeError: x\n    at a (https://static.example.com/app.min.js:1:10)",
            // No mapped frame in this stack, but its chunk comes from the origin the mapped bundle is served from.
            "Error\n    at b (https://static.example.com/chunk-9.js:1:1)\n    at c (https://tags.example.net/analytics.js:1:5)",
        ];

        var missing = SymbolsSettings.MissingScripts(stacks, ["app.min.js"]);

        Assert.Equal([new MissingScriptView("chunk-9.js", 1)], missing);
    }

    [Fact]
    public void Missing_scripts_list_every_browser_script_while_the_release_has_no_maps()
    {
        string[] stacks = ["Error\n    at a (https://app.example.com/app.min.js:1:1)\n    at b (https://tags.example.net/analytics.js:1:5)"];

        var missing = SymbolsSettings.MissingScripts(stacks, []);

        Assert.Equal([new MissingScriptView("analytics.js", 1), new MissingScriptView("app.min.js", 1)], missing);
    }

    [Fact]
    public void Missing_scripts_handle_gecko_frames_and_empty_input()
    {
        Assert.Empty(SymbolsSettings.MissingScripts([], []));
        Assert.Empty(SymbolsSettings.MissingScripts(["", "no frames here"], []));
        var missing = SymbolsSettings.MissingScripts(["render@https://h/app.js:1:2\n@https://h/app.js:3:4"], []);
        Assert.Equal([new MissingScriptView("app.js", 1)], missing);
    }

    [Fact]
    public async Task Missing_reports_the_unmapped_scripts_of_the_release()
    {
        var v = Version(P, 5);
        var other = Version(P, 4);
        var artifacts = new InMemorySymbolArtifactStore();
        artifacts.Items.Add(Artifact(v, "app.min.js"));
        artifacts.Items.Add(Artifact(other, "vendor.js")); // a map for another release does not cover this one
        var store = new FakeObservabilityStore
        {
            Stacktraces = ["Error\n    at a (https://h/app.min.js:1:1)\n    at b (https://h/vendor.js:1:1)"],
        };

        var view = await SymbolsSettings.MissingAsync(P, v, store, artifacts);

        Assert.NotNull(view);
        Assert.True(view!.Known);
        Assert.Equal(1, view.StacksScanned);
        Assert.Equal(v.Id, view.VersionId);
        Assert.Equal([new MissingScriptView("vendor.js", 1)], view.Scripts);
        Assert.Equal(2, view.BrowserScripts);
        Assert.Equal((v.Id, SymbolsSettings.StackScanLimit), store.LastStacktraceQuery);
    }

    [Fact]
    public async Task A_server_only_release_has_no_browser_scripts_rather_than_every_script_mapped()
    {
        // TOBS-147: the page said "Every browser script in 1 recent stack trace has a source map" for a .NET stack.
        var store = new FakeObservabilityStore
        {
            Stacktraces = ["System.InvalidOperationException: boom\n   at Payments.ChargeService.Charge() in /src/Payments/ChargeService.cs:line 84"],
        };

        var view = await SymbolsSettings.MissingAsync(P, Version(P, 2), store, new InMemorySymbolArtifactStore());

        Assert.Equal((true, 1, 0), (view!.Known, view.StacksScanned, view.BrowserScripts));
        Assert.Empty(view.Scripts);
    }

    [Fact]
    public void Referenced_scripts_count_mapped_and_unmapped_app_scripts()
    {
        string[] stacks = ["Error\n    at a (https://h/app.min.js:1:1)\n    at b (https://h/vendor.js:1:1)", "Error\n    at a (https://h/app.min.js:2:2)"];

        var referenced = SymbolsSettings.ReferencedScripts(stacks, ["app.min.js"]);

        Assert.Equal(2, referenced["app.min.js"]);
        Assert.Equal(1, referenced["vendor.js"]);
        Assert.Empty(SymbolsSettings.ReferencedScripts(["   at Ns.Type.M() in C:\\src\\T.cs:line 4"], []));
    }

    [Fact]
    public async Task Missing_is_honest_when_the_store_tier_cannot_answer()
    {
        var view = await SymbolsSettings.MissingAsync(P, Version(P, 1), new FakeObservabilityStore { Stacktraces = null }, new InMemorySymbolArtifactStore());

        Assert.NotNull(view);
        Assert.False(view!.Known);
        Assert.Equal(0, view.StacksScanned);
        Assert.Empty(view.Scripts);
    }

    [Fact]
    public async Task Missing_for_an_unknown_or_foreign_version_is_null()
    {
        var store = new FakeObservabilityStore { Stacktraces = [] };
        Assert.Null(await SymbolsSettings.MissingAsync(P, null, store, new InMemorySymbolArtifactStore()));
        Assert.Null(await SymbolsSettings.MissingAsync(P, Version(Guid.NewGuid(), 1), store, new InMemorySymbolArtifactStore()));
        Assert.Null(store.LastStacktraceQuery);
    }

    // ---- overview ----

    [Fact]
    public async Task Overview_lists_every_release_newest_first_with_its_maps()
    {
        var web = Guid.NewGuid();
        var old = Version(P, 1, web);
        var current = Version(P, 2, web);
        var foreign = Version(Guid.NewGuid(), 9);
        var artifacts = new InMemorySymbolArtifactStore();
        artifacts.Items.Add(Artifact(current, "vendor.js", by: null));
        artifacts.Items.Add(Artifact(current, "app.min.js"));
        Service[] services = [new() { Id = web, ProjectId = P, ServiceName = "web" }];

        var overview = await SymbolsSettings.OverviewAsync(P, [old, current, foreign], services, artifacts);

        Assert.Equal([current.Id, old.Id], overview.Versions.Select(v => v.VersionId));
        var top = overview.Versions[0];
        Assert.Equal(("web", "1.2", 2L), (top.ServiceName, top.Version, top.Sequence));
        Assert.Equal(["app.min.js", "vendor.js"], top.Maps.Select(m => m.GeneratedFile));
        Assert.Equal(("dev@example.test", Map.Length), (top.Maps[0].UploadedBy, top.Maps[0].Bytes));
        Assert.Null(top.Maps[1].UploadedBy);
        Assert.Empty(overview.Versions[1].Maps);
    }

    [Fact]
    public async Task Overview_leaves_the_service_name_empty_when_unknown()
    {
        var overview = await SymbolsSettings.OverviewAsync(P, [Version(P, 1)], [], new InMemorySymbolArtifactStore());

        Assert.Null(Assert.Single(overview.Versions).ServiceName);
    }

    // ---- upload records the uploader; delete ----

    [Fact]
    public async Task Upload_records_who_uploaded_and_the_size()
    {
        var artifacts = new InMemorySymbolArtifactStore();
        var v = Version(P, 3);

        var result = await SymbolUpload.SaveAsync(P, v, "app.min.js", Map, artifacts, " ci-bot ");

        var view = (SymbolArtifactView)((IValueHttpResult)result).Value!;
        Assert.Equal("ci-bot", view.UploadedBy);
        var saved = Assert.Single(artifacts.Items);
        Assert.Equal(("ci-bot", Encoding.UTF8.GetByteCount(Map)), (saved.UploadedBy, saved.Bytes));
    }

    [Fact]
    public async Task Re_upload_replaces_the_map_for_the_file()
    {
        var artifacts = new InMemorySymbolArtifactStore();
        var v = Version(P, 3);
        await SymbolUpload.SaveAsync(P, v, "app.min.js", Map, artifacts, "a@example.test");
        await SymbolUpload.SaveAsync(P, v, "https://h/app.min.js", Map, artifacts, "b@example.test");

        Assert.Equal("b@example.test", Assert.Single(artifacts.Items).UploadedBy);
    }

    [Fact]
    public void Uploader_is_the_email_else_the_subject()
    {
        var withEmail = new ClaimsPrincipal(new ClaimsIdentity([new Claim("email", "dev@example.test"), new Claim("sub", "u1")]));
        var machine = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "ci-pipeline")]));

        Assert.Equal("dev@example.test", SymbolUpload.Uploader(withEmail));
        Assert.Equal("ci-pipeline", SymbolUpload.Uploader(machine));
        Assert.Null(SymbolUpload.Uploader(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    [Fact]
    public async Task Delete_removes_the_map_under_the_normalised_file_key()
    {
        var v = Version(P, 3);
        var artifacts = new InMemorySymbolArtifactStore();
        artifacts.Items.Add(Artifact(v, "app.min.js"));
        artifacts.Items.Add(Artifact(v, "vendor.js"));

        var result = await SymbolUpload.DeleteAsync(P, v, " https://h/assets/app.min.js?v=3 ", artifacts);

        Assert.Equal(StatusCodes.Status204NoContent, Status(result));
        Assert.Equal("vendor.js", Assert.Single(artifacts.Items).GeneratedFile);
    }

    [Fact]
    public async Task Delete_is_not_found_for_an_absent_map_or_a_foreign_version_and_rejects_a_blank_file()
    {
        var v = Version(P, 3);
        var artifacts = new InMemorySymbolArtifactStore();
        artifacts.Items.Add(Artifact(v, "app.min.js"));

        Assert.Equal(StatusCodes.Status404NotFound, Status(await SymbolUpload.DeleteAsync(P, v, "other.js", artifacts)));
        Assert.Equal(StatusCodes.Status404NotFound, Status(await SymbolUpload.DeleteAsync(P, null, "app.min.js", artifacts)));
        Assert.Equal(StatusCodes.Status404NotFound, Status(await SymbolUpload.DeleteAsync(Guid.NewGuid(), v, "app.min.js", artifacts)));
        Assert.Equal(StatusCodes.Status400BadRequest, Status(await SymbolUpload.DeleteAsync(P, v, "  ", artifacts)));
        Assert.Single(artifacts.Items);
    }

    // ---- HTTP gates ----

    [Fact]
    public async Task Delete_endpoint_requires_the_editor_capability()
    {
        using var app = new ApiFactory(role: Role.Viewer);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "viewer-1");

        var response = await client.DeleteAsync($"/api/projects/{P}/versions/{Guid.NewGuid()}/symbols?file=app.min.js");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/symbols")]
    [InlineData("GET", "/versions/{v}/symbols/missing")]
    [InlineData("DELETE", "/versions/{v}/symbols?file=app.min.js")]
    public async Task Symbols_routes_require_authentication(string method, string suffix)
    {
        using var app = new ApiFactory();
        using var client = app.CreateClient();

        var url = $"/api/projects/{P}" + suffix.Replace("{v}", Guid.NewGuid().ToString(), StringComparison.Ordinal);
        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Symbols_routes_refuse_an_identity_that_is_not_admitted()
    {
        using var app = new ApiFactory(allowlisted: false);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "stranger");

        var list = await client.GetAsync($"/api/projects/{P}/symbols");
        var missing = await client.GetAsync($"/api/projects/{P}/versions/{Guid.NewGuid()}/symbols/missing");

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
    }
}
