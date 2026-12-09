using Tamp.Observer.Tests.Shared;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Symbolication;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// Proves symbol artifacts persist and symbolicate end to end over Marten (ADR 0017): a stored source map
/// resolves a minified frame to the original source.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SymbolArtifactStoreTests : IAsyncLifetime
{
    private const string Map = """{"version":3,"file":"app.min.js","sources":["app.js"],"names":["greet"],"mappings":"AAAAA"}""";

    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();
    private Marten.IDocumentStore _store = null!;
    private MartenSymbolArtifactStore _artifacts = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _store = ObserverStore.For(_postgres.GetConnectionString());
        _artifacts = new MartenSymbolArtifactStore(_store);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task Stored_source_map_symbolicates_a_frame()
    {
        var p = Guid.NewGuid();
        var s = Guid.NewGuid();
        var v = Guid.NewGuid();
        await _artifacts.SaveAsync(new SymbolArtifact
        {
            ProjectId = p,
            ServiceId = s,
            VersionId = v,
            Kind = SymbolKind.JavaScriptSourceMap,
            GeneratedFile = "app.min.js",
            Content = Map,
        });

        var symbolicator = new SourceMapSymbolicator(_artifacts);
        var original = await symbolicator.SymbolicateAsync(p, s, v, new MinifiedFrame("app.min.js", 1, 1));

        Assert.NotNull(original);
        Assert.Equal("app.js", original!.Source);
        Assert.Equal("greet", original.Name);
    }

    [Fact]
    public async Task Saving_the_same_release_file_again_replaces_the_artifact()
    {
        var p = Guid.NewGuid();
        var s = Guid.NewGuid();
        var v = Guid.NewGuid();
        SymbolArtifact Upload(string content) => new()
        {
            ProjectId = p,
            ServiceId = s,
            VersionId = v,
            Kind = SymbolKind.JavaScriptSourceMap,
            GeneratedFile = "app.min.js",
            Content = content,
        };

        var first = Upload(Map);
        await _artifacts.SaveAsync(first);
        var second = Upload(Map.Replace("greet", "hello", StringComparison.Ordinal));
        await _artifacts.SaveAsync(second);

        Assert.Equal(first.Id, second.Id);
        var stored = await _artifacts.FindAsync(p, s, v, "app.min.js");
        Assert.Contains("hello", stored!.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_returns_metadata_without_content_scoped_to_project_and_version()
    {
        var p = Guid.NewGuid();
        var s = Guid.NewGuid();
        var v1 = Guid.NewGuid();
        var v2 = Guid.NewGuid();
        SymbolArtifact Upload(Guid project, Guid version, string file, string? by) => new()
        {
            ProjectId = project,
            ServiceId = s,
            VersionId = version,
            Kind = SymbolKind.JavaScriptSourceMap,
            GeneratedFile = file,
            Content = Map,
            UploadedBy = by,
        };
        await _artifacts.SaveAsync(Upload(p, v1, "vendor.js", null));
        await _artifacts.SaveAsync(Upload(p, v1, "app.min.js", "dev@example.test"));
        await _artifacts.SaveAsync(Upload(p, v2, "app.min.js", "ci-bot"));
        await _artifacts.SaveAsync(Upload(Guid.NewGuid(), v1, "app.min.js", "other"));

        var all = await _artifacts.ListAsync(p);
        var one = await _artifacts.ListAsync(p, v1);

        Assert.Equal(3, all.Count);
        Assert.Equal(["app.min.js", "vendor.js"], one.Select(a => a.GeneratedFile));
        Assert.Equal(("dev@example.test", System.Text.Encoding.UTF8.GetByteCount(Map), s, v1),
            (one[0].UploadedBy, one[0].Bytes, one[0].ServiceId, one[0].VersionId));
        Assert.Null(one[1].UploadedBy);
        Assert.NotEqual(default, one[0].UploadedAtUtc);
    }

    [Fact]
    public async Task Delete_removes_only_the_named_release_file()
    {
        var p = Guid.NewGuid();
        var s = Guid.NewGuid();
        var v = Guid.NewGuid();
        foreach (var file in new[] { "app.min.js", "vendor.js" })
        {
            await _artifacts.SaveAsync(new SymbolArtifact
            {
                ProjectId = p,
                ServiceId = s,
                VersionId = v,
                Kind = SymbolKind.JavaScriptSourceMap,
                GeneratedFile = file,
                Content = Map,
            });
        }

        Assert.True(await _artifacts.DeleteAsync(p, s, v, "app.min.js"));
        Assert.False(await _artifacts.DeleteAsync(p, s, v, "app.min.js"));
        Assert.False(await _artifacts.DeleteAsync(Guid.NewGuid(), s, v, "vendor.js"));

        Assert.Null(await _artifacts.FindAsync(p, s, v, "app.min.js"));
        Assert.Equal("vendor.js", Assert.Single(await _artifacts.ListAsync(p, v)).GeneratedFile);
    }
}
