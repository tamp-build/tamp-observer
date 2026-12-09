using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Symbolication;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The issue-detail stack trace (TOBS-27): parsing, de-minification against an uploaded source map (ADR 0017)
/// and the upload gate. Uses the real esbuild fixture from the symbolication tests (linked as Fixtures/).
/// </summary>
public sealed class StackTraceSymbolicationTests
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly Guid P = Guid.NewGuid(), S = Guid.NewGuid(), V = Guid.NewGuid();
    private static readonly ReleaseScope Release = new(P, S, V, "1.4.2");

    private sealed class Artifacts : InMemorySymbolArtifactStore;

    /// <summary>Fails the test if consulted: proves a stack with nothing to de-minify never reaches the store.</summary>
    private sealed class UnusedSymbolicator : ISymbolicator
    {
        public Task<OriginalFrame?> SymbolicateAsync(Guid p, Guid s, Guid v, MinifiedFrame f, CancellationToken ct = default) =>
            throw new InvalidOperationException("not expected");

        public Task<StackSymbolication> SymbolicateStackAsync(Guid p, Guid s, Guid v, IReadOnlyList<MinifiedFrame> f, CancellationToken ct = default) =>
            throw new InvalidOperationException("not expected");
    }

    private static string FixtureStack => File.ReadAllText(Path.Combine(FixtureDir, "stack.txt"));
    private static string FixtureMap => File.ReadAllText(Path.Combine(FixtureDir, "app.min.js.map"));

    private static SourceMapSymbolicator WithFixtureMap()
    {
        var store = new Artifacts();
        store.Items.Add(new SymbolArtifact
        {
            ProjectId = P, ServiceId = S, VersionId = V, Kind = SymbolKind.JavaScriptSourceMap,
            GeneratedFile = "app.min.js", Content = FixtureMap,
        });
        return new SourceMapSymbolicator(store);
    }

    // ---- parsing ----

    [Fact]
    public void Node_internal_frames_are_framework_even_though_the_path_is_shortened()
    {
        var frames = StackTraceParser.Parse("    at Module._compile (node:internal/modules/cjs/loader:1:2)");

        var f = Assert.Single(frames);
        Assert.Equal("Module._compile", f.Function);
        Assert.Equal("loader", f.File);
        Assert.False(f.InApp);
    }

    [Fact]
    public void Node_modules_path_marks_a_frame_framework()
    {
        var f = Assert.Single(StackTraceParser.Parse("    at render (/srv/app/node_modules/lib/index.js:10:5)"));
        Assert.Equal("index.js", f.File);
        Assert.False(f.InApp);
    }

    [Fact]
    public void Scheme_less_script_frame_is_parsed_as_a_script_frame()
    {
        var f = Assert.Single(StackTraceParser.Parse("    at foo (app.js:12:34)"));

        Assert.Equal("foo", f.Function);
        Assert.Equal("app.js", f.File);
        Assert.Equal(12, f.Line);
        Assert.Equal(34, f.Column);
        Assert.True(f.InApp);
    }

    [Fact]
    public void Dotnet_frames_keep_file_and_line_and_classify_on_the_namespace()
    {
        var frames = StackTraceParser.Parse(
            "System.InvalidOperationException: boom\r\n" +
            "   at Shop.Cart.Total() in C:\\src\\Shop\\Cart.cs:line 42\r\n" +
            "   at System.Linq.Enumerable.Sum()");

        Assert.Equal(2, frames.Count);
        Assert.Equal(("Shop.Cart.Total()", "Cart.cs", 42, true), (frames[0].Function, frames[0].File, frames[0].Line, frames[0].InApp));
        Assert.Null(frames[0].Column);
        Assert.False(frames[1].InApp);
        Assert.Null(frames[1].File);
    }

    [Fact]
    public void Gecko_and_webkit_frames_are_parsed()
    {
        var frames = StackTraceParser.Parse(
            "u@https://h.test/assets/app.min.js?v=3:1:555\n@https://h.test/assets/app.min.js:1:688\nnot a frame");

        Assert.Equal(2, frames.Count);
        Assert.Equal(("u", "app.min.js", 1, 555), (frames[0].Function, frames[0].File, frames[0].Line, frames[0].Column));
        Assert.Equal("(anonymous)", frames[1].Function);
    }

    [Fact]
    public void Empty_input_has_no_frames() => Assert.Empty(StackTraceParser.Parse("  "));

    [Theory]
    [InlineData("https://h.test/assets/app.min.js?v=3#x", "app.min.js")]
    [InlineData("assets/app.min.js", "app.min.js")]
    [InlineData("C:\\build\\out\\app.js", "app.js")]
    [InlineData("app.min.js", "app.min.js")]
    [InlineData("https://h.test/", "https://h.test/")]
    public void File_key_is_the_last_segment_without_query(string input, string expected) =>
        Assert.Equal(expected, StackTraceParser.FileKey(input));

    [Theory]
    [InlineData("webpack://app/./src/cart.ts", "src/cart.ts")]
    [InlineData("webpack:///src/cart.ts", "src/cart.ts")]
    [InlineData("../../src/cart.ts", "src/cart.ts")]
    [InlineData("/abs/cart.ts", "abs/cart.ts")]
    [InlineData("checkout.js", "checkout.js")]
    [InlineData("webpack://app", "app")]
    [InlineData("./", "./")]
    public void Clean_source_drops_bundler_prefixes(string input, string expected) =>
        Assert.Equal(expected, StackTraceSymbolication.CleanSource(input));

    // ---- symbolication ----

    [Fact]
    public async Task Fixture_stack_is_de_minified_with_original_names_and_context()
    {
        var view = await StackTraceSymbolication.BuildAsync("TypeError", "quantity is not a number: x", FixtureStack, Release, WithFixtureMap());

        Assert.True(view.Symbolicated);
        Assert.Equal("source map app.min.js", view.Source);
        Assert.Equal(V, view.VersionId);
        Assert.Equal("1.4.2", view.Version);
        Assert.Equal(["vendor.min.js"], view.MissingArtifacts);
        Assert.Equal(4, view.Frames.Count);

        var thrower = view.Frames[0];
        Assert.True(thrower.Symbolicated);
        Assert.Equal("parseQuantity", thrower.Function); // named from the call site in the next frame out
        Assert.Equal(("checkout.js", 5, 11), (thrower.File, thrower.Line, thrower.Column));
        Assert.Equal("app.min.js:1:555", thrower.Generated);
        Assert.NotNull(thrower.Context);
        Assert.Contains("throw new TypeError", thrower.Context!.Lines[thrower.Line!.Value - thrower.Context.StartLine], StringComparison.Ordinal);

        Assert.Equal(("lineTotal", 11), (view.Frames[1].Function, view.Frames[1].Line));
        // The outermost mapped frame has no mapped caller, so it keeps its minified name.
        Assert.Equal(("Object.q", 18), (view.Frames[2].Function, view.Frames[2].Line));

        var vendor = view.Frames[3];
        Assert.False(vendor.Symbolicated);
        Assert.Equal("vendor.min.js", vendor.File);
        Assert.Null(vendor.Generated);
    }

    [Fact]
    public async Task Release_without_any_artifact_reports_every_bundle_missing()
    {
        var view = await StackTraceSymbolication.BuildAsync("TypeError", "x", FixtureStack, Release, new SourceMapSymbolicator(new Artifacts()));

        Assert.False(view.Symbolicated);
        Assert.Equal("raw", view.Source);
        Assert.Equal(["app.min.js", "vendor.min.js"], view.MissingArtifacts);
        Assert.All(view.Frames, f => Assert.False(f.Symbolicated));
    }

    // ---- the app's own scripts (TOBS-80) ----

    private const string CdnFrame = "\n    at https://cdn.example.net/lib/widget.min.js:1:200";

    private static SourceMapSymbolicator WithMaps(params (string File, string Content)[] maps)
    {
        var store = new Artifacts();
        foreach (var (file, content) in maps)
            store.Items.Add(new SymbolArtifact
            {
                Id = Guid.NewGuid(), ProjectId = P, ServiceId = S, VersionId = V, Kind = SymbolKind.JavaScriptSourceMap,
                GeneratedFile = file, Content = content, UploadedAtUtc = DateTimeOffset.UtcNow,
            });
        return new SourceMapSymbolicator(store);
    }

    [Fact]
    public async Task A_third_party_script_is_not_reported_missing_once_the_release_has_maps()
    {
        var view = await StackTraceSymbolication.BuildAsync("TypeError", "x", FixtureStack + CdnFrame, Release, WithFixtureMap());

        // vendor.min.js is served from the same origin as the mapped bundle, so it is the app's and still missing.
        Assert.Equal(["vendor.min.js"], view.MissingArtifacts);
        Assert.Equal(5, view.Frames.Count);
        Assert.False(view.Frames[4].Symbolicated);
    }

    [Fact]
    public async Task A_fully_mapped_app_is_symbolicated_whatever_third_party_frames_it_calls_through()
    {
        var sut = WithMaps(("app.min.js", FixtureMap), ("vendor.min.js", FixtureMap));

        var view = await StackTraceSymbolication.BuildAsync("TypeError", "x", FixtureStack + CdnFrame, Release, sut);

        Assert.True(view.Symbolicated);
        Assert.Empty(view.MissingArtifacts);
    }

    [Fact]
    public async Task The_app_origin_is_wherever_its_mapped_bundles_are_served_from()
    {
        // The app ships from its own CDN host: an unmapped chunk there is missing, the analytics tag is not.
        const string stack = "TypeError: x\n    at u (https://static.example.com/assets/app.min.js:1:555)"
            + "\n    at https://STATIC.example.com:443/assets/chunk-3.js:1:9"
            + "\n    at https://tags.example.net/analytics.js:1:5";

        var view = await StackTraceSymbolication.BuildAsync("TypeError", "x", stack, Release, WithFixtureMap());

        Assert.True(view.Symbolicated);
        Assert.Equal(["chunk-3.js"], view.MissingArtifacts);
    }

    [Fact]
    public async Task A_third_party_file_with_an_uploaded_map_is_still_symbolicated()
    {
        const string stack = "TypeError: x\n    at u (https://cdn.example.net/app.min.js:1:555)";

        var view = await StackTraceSymbolication.BuildAsync("TypeError", "x", stack, Release, WithFixtureMap());

        Assert.True(view.Symbolicated);
        Assert.Empty(view.MissingArtifacts);
    }

    [Fact]
    public async Task A_stack_of_only_third_party_frames_is_not_missing_anything_when_the_release_has_maps()
    {
        const string stack = "Error: blocked\n    at https://tags.example.net/analytics.js:1:5";

        var view = await StackTraceSymbolication.BuildAsync("Error", "blocked", stack, Release, WithFixtureMap());

        Assert.False(view.Symbolicated);
        Assert.Empty(view.MissingArtifacts);
    }

    [Fact]
    public async Task Every_browser_script_counts_while_the_release_has_no_maps()
    {
        var view = await StackTraceSymbolication.BuildAsync("TypeError", "x", FixtureStack + CdnFrame, Release, WithMaps());

        Assert.Equal(["app.min.js", "vendor.min.js", "widget.min.js"], view.MissingArtifacts);
    }

    [Theory]
    [InlineData("https://App.Example.com:443/a.js", "https://app.example.com")]
    [InlineData("http://app.example.com:8080/a.js?v=1", "http://app.example.com:8080")]
    [InlineData("app.js", null)]
    [InlineData("file:///srv/a.js", null)]
    public void Origin_is_the_normalised_scheme_host_and_port(string url, string? expected) =>
        Assert.Equal(expected, StackTraceParser.Origin(url));

    [Fact]
    public async Task Unknown_release_leaves_frames_as_captured()
    {
        var view = await StackTraceSymbolication.BuildAsync("TypeError", "x", FixtureStack, null, new UnusedSymbolicator());

        Assert.False(view.Symbolicated);
        Assert.Null(view.VersionId);
        Assert.Empty(view.MissingArtifacts);
        Assert.Equal("u", view.Frames[0].Function);
    }

    [Fact]
    public async Task Stack_with_no_browser_frames_does_not_consult_symbols()
    {
        const string dotnet = "   at Shop.Cart.Total() in /src/Cart.cs:line 42\n    at foo (app.js:1:2)";
        var view = await StackTraceSymbolication.BuildAsync("E", "m", dotnet, Release, new UnusedSymbolicator());

        Assert.False(view.Symbolicated);
        Assert.Equal("1.4.2", view.Version);
        Assert.Empty(view.MissingArtifacts);
    }

    [Fact]
    public async Task No_stack_has_no_source()
    {
        var view = await StackTraceSymbolication.BuildAsync("E", "m", null, null, new UnusedSymbolicator());
        Assert.Null(view.Source);
        Assert.Empty(view.Frames);
    }

    // ---- release resolution ----

    private static ServiceVersion Version(Guid project, long sequence = 7) => new()
    {
        Id = Guid.NewGuid(), ProjectId = project, ServiceId = S, VersionString = "v" + sequence, Sequence = sequence,
    };

    [Fact]
    public async Task Release_is_the_occurrence_version_when_reported()
    {
        var own = Version(P, 3);
        var latest = Version(P, 9);
        var issue = new Issue { ProjectId = P, ServiceId = S, Fingerprint = "f", Title = "t", LastSeenVersionSequence = 9 };

        var r = await StackTraceSymbolication.ResolveReleaseAsync(P, issue, new ExceptionDetail("E", "m", "s", S, own.Id),
            (id, _) => Task.FromResult<ServiceVersion?>(id == own.Id ? own : null),
            (_, _, _) => Task.FromResult<ServiceVersion?>(latest));

        Assert.Equal(new ReleaseScope(P, S, own.Id, "v3"), r);
    }

    [Fact]
    public async Task Release_falls_back_to_the_issue_last_seen_version()
    {
        var latest = Version(P, 9);
        var issue = new Issue { ProjectId = P, ServiceId = S, Fingerprint = "f", Title = "t", LastSeenVersionSequence = 9 };

        var r = await StackTraceSymbolication.ResolveReleaseAsync(P, issue, new ExceptionDetail("E", "m", "s"),
            (_, _) => throw new InvalidOperationException("no version id to look up"),
            (service, seq, _) => Task.FromResult<ServiceVersion?>(service == S && seq == 9 ? latest : null));

        Assert.Equal(latest.Id, r!.VersionId);
    }

    [Fact]
    public async Task Release_in_another_project_is_ignored()
    {
        var foreign = Version(Guid.NewGuid());
        var issue = new Issue { ProjectId = P, ServiceId = S, Fingerprint = "f", Title = "t" };

        var r = await StackTraceSymbolication.ResolveReleaseAsync(P, issue, new ExceptionDetail("E", "m", "s", S, foreign.Id),
            (_, _) => Task.FromResult<ServiceVersion?>(foreign),
            (_, _, _) => Task.FromResult<ServiceVersion?>(null));

        Assert.Null(r);
    }

    // ---- upload ----

    private static int Status(IResult r) => ((IStatusCodeHttpResult)r).StatusCode ?? 0;

    [Fact]
    public async Task Upload_stores_the_map_under_the_normalised_file_key()
    {
        var store = new Artifacts();
        var version = Version(P);

        var result = await SymbolUpload.SaveAsync(P, version, " assets/app.min.js?v=3 ", FixtureMap, store);

        Assert.Equal(StatusCodes.Status200OK, Status(result));
        var saved = Assert.Single(store.Items);
        Assert.Equal(("app.min.js", version.Id, S, SymbolKind.JavaScriptSourceMap), (saved.GeneratedFile, saved.VersionId, saved.ServiceId, saved.Kind));
        var view = (SymbolArtifactView)((IValueHttpResult)result).Value!;
        Assert.Equal(Encoding.UTF8.GetByteCount(FixtureMap), view.Bytes);
    }

    [Fact]
    public async Task Upload_for_an_unknown_or_foreign_version_is_not_found()
    {
        var store = new Artifacts();
        Assert.Equal(StatusCodes.Status404NotFound, Status(await SymbolUpload.SaveAsync(P, null, "app.min.js", FixtureMap, store)));
        Assert.Equal(StatusCodes.Status404NotFound, Status(await SymbolUpload.SaveAsync(P, Version(Guid.NewGuid()), "app.min.js", FixtureMap, store)));
        Assert.Empty(store.Items);
    }

    [Theory]
    [InlineData("", """{"version":3,"sources":[],"names":[],"mappings":""}""")]
    [InlineData("app.min.js", """{"version":2,"mappings":""}""")]
    [InlineData("app.min.js", """{"not":"a map"}""")]
    public async Task Upload_rejects_a_missing_file_name_or_a_non_source_map(string file, string body)
    {
        var store = new Artifacts();
        Assert.Equal(StatusCodes.Status400BadRequest, Status(await SymbolUpload.SaveAsync(P, Version(P), file, body, store)));
        Assert.Empty(store.Items);
    }

    [Fact]
    public async Task Upload_endpoint_requires_the_editor_capability()
    {
        using var app = new ApiFactory(role: Role.Viewer);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, "viewer-1");

        using var body = new StringContent(FixtureMap, Encoding.UTF8, "application/json");
        var response = await client.PutAsync($"/api/projects/{P}/versions/{V}/symbols?file=app.min.js", body);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
