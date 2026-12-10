using Tamp.Observer.Tests.Shared;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Symbolication;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// Proves symbol artifacts persist and symbolicate end to end over Marten (ADR 0017): a stored source map
/// resolves a minified frame to the original source. Artifacts stored before their fields had columns of their own
/// (TOBS-228) are still found, listed, replaced and deleted after the schema is applied.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SymbolArtifactStoreTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Map = """{"version":3,"file":"app.min.js","sources":["app.js"],"names":["greet"],"mappings":"AAAAA"}""";

    private string _conn = null!;
    private Marten.IDocumentStore _store = null!;
    private MartenSymbolArtifactStore _artifacts = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        _artifacts = new MartenSymbolArtifactStore(_store);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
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

    [Fact]
    public async Task An_artifact_stored_before_the_field_columns_existed_is_still_served_after_the_schema_apply()
    {
        var p = Guid.NewGuid();
        var s = Guid.NewGuid();
        var v = Guid.NewGuid();
        // The table as every release before TOBS-228 made it: the fields only inside the document.
        using (var before = Marten.DocumentStore.For(options =>
        {
            options.Connection(_conn);
            options.DatabaseSchemaName = ObserverStoreConfiguration.SchemaName;
            options.Schema.For<SymbolArtifact>().UniqueIndex(
                Marten.Schema.UniqueIndexType.Computed, "uq_symbol_artifact", x => x.ProjectId, x => x.ServiceId, x => x.VersionId, x => x.GeneratedFile);
        }))
        {
            await new MartenSymbolArtifactStore(before).SaveAsync(new SymbolArtifact
            {
                ProjectId = p,
                ServiceId = s,
                VersionId = v,
                Kind = SymbolKind.JavaScriptSourceMap,
                GeneratedFile = "app.min.js",
                Content = Map,
                UploadedBy = "dev@example.test",
            });
        }

        await ObserverSchema.ApplyAsync(_store, _conn);

        var listed = Assert.Single(await _artifacts.ListAsync(p, v));
        Assert.Equal(("app.min.js", s, v, "dev@example.test", System.Text.Encoding.UTF8.GetByteCount(Map)),
            (listed.GeneratedFile, listed.ServiceId, listed.VersionId, listed.UploadedBy, listed.Bytes));
        Assert.NotEqual(default, listed.UploadedAtUtc);
        Assert.Equal("greet", (await new SourceMapSymbolicator(_artifacts).SymbolicateAsync(p, s, v, new MinifiedFrame("app.min.js", 1, 1)))!.Name);

        // A re-upload replaces it rather than adding a second row, and a delete finds it.
        var replacement = new SymbolArtifact
        {
            ProjectId = p, ServiceId = s, VersionId = v, Kind = SymbolKind.JavaScriptSourceMap, GeneratedFile = "app.min.js", Content = Map,
        };
        await _artifacts.SaveAsync(replacement);
        Assert.Equal(listed.Id, replacement.Id);
        Assert.True(await _artifacts.DeleteAsync(p, s, v, "app.min.js"));
        Assert.Empty(await _artifacts.ListAsync(p));
    }
}
