using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Symbolication;
using Xunit;
using Xunit.Abstractions;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// ADR 0017 at production size (TOBS-228): a source map just under the upload cap goes through the real upload
/// endpoint into Postgres, and a minified stack is symbolicated against it again and again through the real
/// stack-trace endpoint. It measures what the ADR claims are fine: the upload, the first symbolication after it (a
/// cache hit: the upload's own parse is kept, TOBS-231), the cached ones, an uncached view, eight concurrent uncached
/// views (one shared load, TOBS-231), the API process memory around them and the stored row's size. The budgets are
/// an order of magnitude above what was measured, so the test fails on a regression of that size (the map reloaded,
/// re-parsed or decompressed in Postgres on every view, a parse per concurrent viewer, memory kept per request, a row
/// stored twice), not on a slow runner.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class SymbolicationScaleTests(PostgresApiFixture fx, ITestOutputHelper output)
{
    private const long MiB = 1024 * 1024;

    /// <summary>Just under the default 20 MiB cap, so the map is as large as a default server accepts.</summary>
    private const long TargetMapBytes = 19 * MiB + MiB / 2;

    private const int CachedViews = 50;

    private const int ConcurrentViews = 8;

    private SourceMapCache Cache => fx.Services.GetRequiredService<SourceMapCache>();

    [Fact]
    public async Task A_map_near_the_upload_cap_uploads_symbolicates_and_is_then_served_from_the_cache()
    {
        var map = SyntheticBundleMap.Build(TargetMapBytes);
        Assert.InRange(map.Utf8.Length, 18 * MiB, SymbolLimits.Default.MaxUploadBytes);
        var (project, version, issue) = await SeedAsync(map.Probes);
        using var editor = fx.As(PostgresApiFixture.EditorEmail);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);
        var before = Memory.Take();

        // Upload through the real endpoint: body read under the cap, full v3 validation, Marten store, and the
        // validation's parse kept in the cache once stored (TOBS-231).
        var cacheBytes = Cache.SizeBytes;
        var clock = Stopwatch.StartNew();
        SymbolArtifactView stored;
        using (var body = new ByteArrayContent(map.Utf8))
        {
            body.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            var response = await editor.PutAsync($"/api/projects/{project}/versions/{version}/symbols?file=app.min.js", body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            stored = (await response.Content.ReadFromJsonAsync<SymbolArtifactView>())!;
            Assert.Equal(map.Utf8.Length, stored.Bytes);
        }
        var upload = clock.Elapsed;
        var charged = Cache.SizeBytes - cacheBytes;
        Assert.True(Cache.Contains(SourceMapCacheKey.For(stored.Id, stored.UploadedAtUtc)));
        var afterUpload = Memory.Take();
        var row = await RowSizeAsync(project);

        // First view after the upload: a cache hit, nothing loaded or decoded.
        var (misses, hits, loads) = (Cache.Misses, Cache.Hits, Cache.Loads);
        clock.Restart();
        var first = await StackAsync(viewer, project, issue);
        var firstView = clock.Elapsed;
        Assert.Equal((misses, hits + 1, loads), (Cache.Misses, Cache.Hits, Cache.Loads));
        AssertSymbolicated(first, map.Probes);
        var afterFirst = Memory.Take();

        // Cached views: no load, no decode; only the release's artifact listing and the lookups.
        var cached = new List<TimeSpan>(CachedViews);
        StackTraceView last = first;
        for (var i = 0; i < CachedViews; i++)
        {
            clock.Restart();
            last = await StackAsync(viewer, project, issue);
            cached.Add(clock.Elapsed);
        }
        Assert.Equal((misses, hits + 1 + CachedViews, loads), (Cache.Misses, Cache.Hits, Cache.Loads));
        AssertSymbolicated(last, map.Probes);
        var afterCached = Memory.Take();
        cached.Sort();
        var median = cached[cached.Count / 2];
        var p95 = cached[(int)(cached.Count * 0.95)];
        var perCachedView = (afterCached.Allocated - afterFirst.Allocated) / CachedViews;

        // An uncached view (the parse evicted, or the process restarted since the upload): one load and one decode.
        Cache.Invalidate(stored.Id);
        clock.Restart();
        AssertSymbolicated(await StackAsync(viewer, project, issue), map.Probes);
        var uncachedView = clock.Elapsed;
        Assert.Equal(loads + 1, Cache.Loads);
        var afterUncached = Memory.Take();
        var oneLoad = afterUncached.Allocated - afterCached.Allocated;

        // Concurrent uncached views of the same map share that one load and decode (TOBS-231). Before, each viewer
        // loaded and decoded the map itself, so eight cost eight times one.
        Cache.Invalidate(stored.Id);
        var viewers = Enumerable.Range(0, ConcurrentViews).Select(_ => fx.As(PostgresApiFixture.ViewerEmail)).ToList();
        clock.Restart();
        var together = await Task.WhenAll(viewers.Select(v => StackAsync(v, project, issue)));
        var concurrentViews = clock.Elapsed;
        viewers.ForEach(v => v.Dispose());
        Assert.All(together, view => AssertSymbolicated(view, map.Probes));
        Assert.Equal(loads + 2, Cache.Loads);
        Assert.True(Cache.Contains(SourceMapCacheKey.For(stored.Id, stored.UploadedAtUtc)));
        var afterConcurrent = Memory.Take();
        var concurrentAllocated = afterConcurrent.Allocated - afterUncached.Allocated;

        var report = new StringBuilder()
            .AppendLine(FormattableString.Invariant(
                $"map: {map.Utf8.Length / (double)MiB:F2} MiB ({map.Utf8.Length} bytes), {map.Sources} sources, {map.Segments} mapped segments on one generated line, {map.Names} names, sourcesContent {map.ContentBytes / (double)MiB:F2} MiB, mappings {map.MappingBytes / (double)MiB:F2} MiB"))
            .AppendLine(FormattableString.Invariant(
                $"row: pg_column_size {row.Stored / (double)MiB:F2} MiB, jsonb text {row.Text / (double)MiB:F2} MiB"))
            .AppendLine(FormattableString.Invariant(
                $"upload: {upload.TotalMilliseconds:F0} ms, allocated {(afterUpload.Allocated - before.Allocated) / (double)MiB:F0} MiB"))
            .AppendLine(FormattableString.Invariant(
                $"upload cached its parse: cache charged {charged / (double)MiB:F1} MiB"))
            .AppendLine(FormattableString.Invariant(
                $"first view after upload (cache hit): {firstView.TotalMilliseconds:F0} ms, allocated {(afterFirst.Allocated - afterUpload.Allocated) / (double)MiB:F1} MiB"))
            .AppendLine(FormattableString.Invariant(
                $"cached views x{CachedViews}: median {median.TotalMilliseconds:F1} ms, p95 {p95.TotalMilliseconds:F1} ms, max {cached[^1].TotalMilliseconds:F1} ms, allocated {perCachedView / 1024.0:F0} KiB a view"))
            .AppendLine(FormattableString.Invariant(
                $"uncached view: {uncachedView.TotalMilliseconds:F0} ms, allocated {oneLoad / (double)MiB:F0} MiB"))
            .AppendLine(FormattableString.Invariant(
                $"{ConcurrentViews} concurrent uncached views: {concurrentViews.TotalMilliseconds:F0} ms, allocated {concurrentAllocated / (double)MiB:F0} MiB ({concurrentAllocated / (double)oneLoad:F2}x one uncached view), loads {Cache.Loads - loads - 1}"))
            .AppendLine($"memory before: {before}")
            .AppendLine($"memory after upload: {afterUpload}")
            .AppendLine($"memory after first view: {afterFirst}")
            .AppendLine($"memory after {CachedViews} cached views: {afterCached}")
            .AppendLine($"memory after an uncached view: {afterUncached}")
            .AppendLine($"memory after {ConcurrentViews} concurrent uncached views: {afterConcurrent}")
            .ToString();
        output.WriteLine(report);

        // Stored once, compressed (TOAST): never larger than the document's text.
        Assert.InRange(row.Stored, 1, row.Text);
        Assert.True(upload < TimeSpan.FromSeconds(15), report);
        // The first view after the upload reads no map: a load would allocate hundreds of MiB.
        Assert.True(firstView < TimeSpan.FromSeconds(10), report);
        Assert.True(afterFirst.Allocated - afterUpload.Allocated < 16 * MiB, report);
        Assert.True(uncachedView < TimeSpan.FromSeconds(10), report);
        // Eight concurrent uncached views cost about one load, not eight: generous room for the eight listings,
        // requests and responses on top of the one decode.
        Assert.True(concurrentAllocated < 3 * oneLoad, report);
        Assert.True(concurrentViews < TimeSpan.FromSeconds(20), report);
        // A cached view reads no map: before TOBS-228 the release listing alone took about 290 ms here.
        Assert.True(median < TimeSpan.FromMilliseconds(50), report);
        // The parse is held by the cache, within its budget.
        Assert.InRange(charged, 1, Cache.CapacityBytes);
        // A cached view loads and keeps nothing: a map load would allocate tens of MiB, and fifty views retain no more
        // than noise. (The managed heap right after an upload or a first view also holds pooled buffers the runtime
        // trims later, so it is not compared with the baseline.)
        Assert.True(perCachedView < 4 * MiB, report);
        Assert.True(afterCached.Managed - afterFirst.Managed < 16 * MiB, report);
    }

    private static void AssertSymbolicated(StackTraceView view, IReadOnlyList<SyntheticBundleMap.Probe> probes)
    {
        Assert.True(view.Symbolicated);
        Assert.Equal(probes.Count, view.Frames.Count);
        for (var i = 0; i < probes.Count; i++)
        {
            var frame = view.Frames[i];
            Assert.True(frame.Symbolicated, $"frame {i} at column {probes[i].Column}");
            Assert.Equal((probes[i].Source, probes[i].Line, probes[i].OriginalColumn), (frame.File, frame.Line, frame.Column));
            Assert.NotNull(frame.Context);
        }
    }

    private async Task<(Guid Project, Guid Version, Guid Issue)> SeedAsync(IReadOnlyList<SyntheticBundleMap.Probe> probes)
    {
        var project = await fx.NewProjectAsync();
        var serviceId = Guid.NewGuid();
        var version = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = serviceId, VersionString = "9.0.0", Sequence = 1 };
        var fingerprint = Guid.NewGuid().ToString("N");
        var stack = new StringBuilder("TypeError: cannot read properties of undefined");
        foreach (var p in probes)
            stack.Append(FormattableString.Invariant($"\n    at f (https://app.example.test/assets/app.min.js:1:{p.Column})"));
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
                ["exception.message"] = "cannot read properties of undefined",
                ["exception.stacktrace"] = stack.ToString(),
            },
        };
        await fx.StoreAsync(new Service { Id = serviceId, ProjectId = project.Id, ServiceName = "web" }, version, issue, span);
        return (project.Id, version.Id, issue.Id);
    }

    private static async Task<StackTraceView> StackAsync(HttpClient client, Guid project, Guid issue) =>
        (await client.GetFromJsonAsync<StackTraceView>($"/api/projects/{project}/issues/{issue}/stacktrace"))!;

    /// <summary>The artifact row as Postgres holds it: the stored (TOAST-compressed) size and the jsonb's text size.</summary>
    private async Task<(long Stored, long Text)> RowSizeAsync(Guid project)
    {
        await using var connection = new NpgsqlConnection(fx.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"select pg_column_size(data), octet_length(data::text) from {ObserverStoreConfiguration.SchemaName}.mt_doc_symbolartifact "
            + "where data->>'ProjectId' = @project",
            connection);
        command.Parameters.AddWithValue("project", project.ToString());
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    /// <summary>Process memory after a full collection: what is retained (managed heap) and what the OS sees.</summary>
    private readonly record struct Memory(long Managed, long WorkingSet, long Allocated)
    {
        public static Memory Take()
        {
            var allocated = GC.GetTotalAllocatedBytes(precise: true);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            var managed = GC.GetTotalMemory(forceFullCollection: true);
            using var process = Process.GetCurrentProcess();
            return new Memory(managed, process.WorkingSet64, allocated);
        }

        public override string ToString() => FormattableString.Invariant(
            $"managed {Managed / (double)MiB:F1} MiB, working set {WorkingSet / (double)MiB:F1} MiB, allocated so far {Allocated / (double)MiB:F1} MiB");
    }
}

/// <summary>
/// A deterministic Source Map v3 shaped like a production SPA bundle map: a couple of thousand modules (application
/// code and vendored dependencies) with their full sourcesContent, minified onto one generated line, as esbuild,
/// terser and Vite emit, so every frame lands on the same very long mapping line. Roughly a quarter of a bundle
/// map's bytes are mappings and most of the rest is embedded source; this keeps that split, a few mapped segments per
/// original line, a few generated characters between segments, and names on most segments.
/// </summary>
internal sealed class SyntheticBundleMap
{
    private const string Base64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    private const int ProbeCount = 20;

    /// <summary>A generated position (1-based column on line 1) and the original position it maps to (1-based).</summary>
    public sealed record Probe(int Column, string Source, int Line, int OriginalColumn);

    public required byte[] Utf8 { get; init; }
    public required IReadOnlyList<Probe> Probes { get; init; }
    public int Sources { get; init; }
    public int Segments { get; init; }
    public int Names { get; init; }
    public long ContentBytes { get; init; }
    public long MappingBytes { get; init; }

    public static SyntheticBundleMap Build(long targetBytes)
    {
        var rng = new Random(228);
        var names = Enumerable.Range(0, 24_000).Select(i => Identifier(rng, i)).ToArray();
        var namesBytes = names.Sum(n => n.Length + 3L);
        var sources = new List<string>();
        var contents = new List<string>();
        var mappings = new StringBuilder(8 * 1024 * 1024);
        var candidates = new List<Probe>();
        Probe? lastMapped = null;
        int genCol = 0, prevGen = 0, prevSrc = 0, prevLine = 0, prevCol = 0, prevName = 0, segments = 0;
        long estimate = 64 + namesBytes, contentBytes = 0;

        while (estimate < targetBytes)
        {
            var src = sources.Count;
            var path = src % 3 == 0
                ? $"webpack://app/./src/features/area-{src % 41}/module-{src}.ts"
                : $"webpack://app/./node_modules/pkg-{src % 173}/dist/chunk-{src}.js";
            sources.Add(path);
            estimate += path.Length + 3;
            var text = new StringBuilder();
            var lineCount = rng.Next(60, 520);
            for (var line = 0; line < lineCount; line++)
            {
                var indent = 2 * rng.Next(0, 4);
                var code = new string(' ', indent) + Statement(rng, names);
                text.Append(code).Append('\n');
                var col = indent;
                for (var s = rng.Next(1, 5); s > 0 && col < code.Length; s--)
                {
                    genCol += rng.Next(2, 10);
                    if (mappings.Length > 0)
                        mappings.Append(',');
                    Vlq(mappings, genCol - prevGen);
                    prevGen = genCol;
                    if (rng.Next(25) == 0)
                        continue; // an unmapped range, as a bundler emits for its own glue code
                    Vlq(mappings, src - prevSrc);
                    Vlq(mappings, line - prevLine);
                    Vlq(mappings, col - prevCol);
                    (prevSrc, prevLine, prevCol) = (src, line, col);
                    if (rng.Next(10) < 7)
                    {
                        var n = rng.Next(names.Length);
                        Vlq(mappings, n - prevName);
                        prevName = n;
                    }
                    segments++;
                    lastMapped = new Probe(genCol + 1, Clean(path), line + 1, col + 1);
                    if (segments % 5000 == 0)
                        candidates.Add(lastMapped);
                    col += rng.Next(3, 14);
                }
            }
            var content = text.ToString();
            contents.Add(content);
            contentBytes += content.Length + lineCount + 3;
            estimate = 64 + namesBytes + sources.Sum(p => p.Length + 3L) + contentBytes + mappings.Length;
        }

        // Spread the probes over the whole line, the last mapped segment included (the far end of the longest scan).
        var probes = Enumerable.Range(0, ProbeCount - 1)
            .Select(i => candidates[(int)((long)i * (candidates.Count - 1) / (ProbeCount - 2))])
            .Append(lastMapped!)
            .ToList();

        var buffer = new ArrayBufferWriter<byte>((int)targetBytes + 1024 * 1024);
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteNumber("version", 3);
            json.WriteString("file", "app.min.js");
            json.WriteStartArray("sources");
            foreach (var s in sources)
                json.WriteStringValue(s);
            json.WriteEndArray();
            json.WriteStartArray("sourcesContent");
            foreach (var c in contents)
                json.WriteStringValue(c);
            json.WriteEndArray();
            json.WriteStartArray("names");
            foreach (var n in names)
                json.WriteStringValue(n);
            json.WriteEndArray();
            json.WriteString("mappings", mappings.ToString());
            json.WriteEndObject();
        }

        return new SyntheticBundleMap
        {
            Utf8 = buffer.WrittenSpan.ToArray(),
            Probes = probes,
            Sources = sources.Count,
            Segments = segments,
            Names = names.Length,
            ContentBytes = contentBytes,
            MappingBytes = mappings.Length,
        };
    }

    // What the stack-trace view shows for a source path (StackTraceSymbolication.CleanSource).
    private static string Clean(string path) => path["webpack://app/./".Length..];

    private static readonly string[] Keywords = ["const", "let", "return", "if", "await", "export function", "yield", "throw new Error"];

    private static string Statement(Random rng, string[] names)
    {
        string N() => names[rng.Next(names.Length)];
        return rng.Next(6) switch
        {
            0 => $"const {N()} = {N()}({N()}, {rng.Next(1000)});",
            1 => $"if ({N()}.{N()} !== {N()}) {{ return {N()}; }}",
            2 => $"{N()}.{N()} = {N()} ?? '{N()}-{rng.Next(100)}';",
            3 => $"{Keywords[rng.Next(Keywords.Length)]} {N()}.{N()}({N()}, () => {N()}({N()}));",
            4 => $"for (const {N()} of {N()}.{N()}) {{ {N()}.push({N()}); }}",
            _ => $"// {N()} {N()} {N()}: keeps {N()} in step with {N()}",
        };
    }

    private static string Identifier(Random rng, int i)
    {
        const string letters = "abcdefghijklmnopqrstuvwxyz";
        var stem = new string(Enumerable.Range(0, rng.Next(3, 9)).Select(_ => letters[rng.Next(letters.Length)]).ToArray());
        return rng.Next(3) == 0 ? $"{stem}{char.ToUpperInvariant(letters[i % 26])}{stem[..2]}" : $"{stem}{i % 97}";
    }

    private static void Vlq(StringBuilder sb, int value)
    {
        var v = value < 0 ? ((-value) << 1) | 1 : value << 1;
        do
        {
            var digit = v & 31;
            v >>= 5;
            if (v > 0)
                digit |= 32;
            sb.Append(Base64[digit]);
        }
        while (v > 0);
    }
}
