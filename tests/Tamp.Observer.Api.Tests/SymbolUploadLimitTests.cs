using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The source-map upload cap (TOBS-80): the setting, the body reader, and the 413 on the one upload route for both
/// callers it admits (a human Editor and a CI machine identity, ADR 0019).
/// </summary>
public sealed class SymbolUploadLimitTests
{
    private const long Mb = 1024 * 1024;
    private static readonly string FixtureMap =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "app.min.js.map"));

    // ---- the setting ----

    [Fact]
    public void Limits_default_when_unset()
    {
        var limits = SymbolLimits.From(_ => null);

        Assert.Equal(20 * Mb, limits.MaxUploadBytes);
        Assert.Equal(128 * Mb, limits.CacheBytes);
        Assert.Equal(SymbolLimits.Default, limits);
    }

    [Theory]
    [InlineData("5", "0", 5, 0)]
    [InlineData(" 256 ", "16384", 256, 16384)]
    [InlineData("0", "-1", 20, 128)]      // an upload cap of zero, a negative cache: defaults
    [InlineData("257", "16385", 20, 128)] // past the ceilings: defaults
    [InlineData("ten", "1.5", 20, 128)]   // not whole megabytes: defaults
    public void Limits_are_read_in_megabytes_and_fall_back_on_anything_invalid(string upload, string cache, int uploadMb, int cacheMb)
    {
        var settings = new Dictionary<string, string> { [SymbolLimits.MaxUploadKey] = upload, [SymbolLimits.CacheKey] = cache };

        var limits = SymbolLimits.From(settings.GetValueOrDefault);

        Assert.Equal((uploadMb * Mb, cacheMb * Mb), (limits.MaxUploadBytes, limits.CacheBytes));
    }

    // ---- the body reader ----

    private static HttpRequest Request(Stream body, long? contentLength, string contentType = "application/json")
    {
        var http = new DefaultHttpContext();
        http.Request.Body = body;
        http.Request.ContentLength = contentLength;
        http.Request.ContentType = contentType;
        return http.Request;
    }

    private static int Status(IResult? r) => ((IStatusCodeHttpResult)r!).StatusCode ?? 0;

    /// <summary>Fails if read: proves a declared oversize body is refused before anything is buffered.</summary>
    private sealed class UnreadableStream : MemoryStream
    {
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => throw new InvalidOperationException("read");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => throw new InvalidOperationException("read");
    }

    [Fact]
    public async Task A_declared_length_over_the_cap_is_refused_without_reading()
    {
        var (body, error) = await SymbolUpload.ReadBodyAsync(Request(new UnreadableStream(), 101), 100);

        Assert.Null(body);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, Status(error));
    }

    [Fact]
    public async Task An_undeclared_body_is_refused_as_soon_as_it_passes_the_cap()
    {
        var (body, error) = await SymbolUpload.ReadBodyAsync(Request(new MemoryStream(new byte[101]), null), 100);

        Assert.Null(body);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, Status(error));
    }

    [Fact]
    public async Task A_body_at_the_cap_is_read_as_text_without_a_byte_order_mark()
    {
        var bytes = Encoding.UTF8.Preamble.ToArray().Concat(Encoding.UTF8.GetBytes("""{"version":3}""")).ToArray();

        var (body, error) = await SymbolUpload.ReadBodyAsync(Request(new MemoryStream(bytes), null), bytes.Length);

        Assert.Null(error);
        Assert.Equal("""{"version":3}""", body);
    }

    [Fact]
    public async Task A_body_that_is_not_json_is_unsupported()
    {
        var (_, error) = await SymbolUpload.ReadBodyAsync(Request(new MemoryStream([1]), 1, "text/plain"), 100);

        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, Status(error));
    }

    // ---- the route ----

    private const string CiClient = "observer-ci";
    private readonly Guid _project = Guid.NewGuid();
    private readonly FakeSymbolUploadTargets _targets = new();
    private readonly RecordingSymbolArtifactStore _artifacts = new();

    public SymbolUploadLimitTests() => _targets.Projects[_project] = "web-frontend";

    private JwtApiFactory Factory(int maxUploadMb) =>
        new(SymbolUploadClients.Parse($"{CiClient}=web-frontend", "tamp-observer"), _targets, _artifacts, maxUploadMb: maxUploadMb);

    /// <summary>A valid map padded with trailing whitespace to <paramref name="bytes"/>.</summary>
    private static string MapOfSize(long bytes) => FixtureMap + new string(' ', (int)(bytes - Encoding.UTF8.GetByteCount(FixtureMap)));

    /// <summary>Content with no declared length, sent chunked, so only the reader's own count can stop it.</summary>
    private sealed class UnsizedContent(string text) : HttpContent
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(text);

        public UnsizedContent(string text, string mediaType) : this(text) =>
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private async Task<HttpResponseMessage> Upload(HttpClient client, Guid version, HttpContent body) =>
        await client.PutAsync($"/api/projects/{_project}/versions/{version}/symbols?file=app.min.js", body);

    [Theory]
    [InlineData("machine")]
    [InlineData("human")]
    public async Task An_upload_over_the_cap_is_refused_with_413_for_every_caller(string caller)
    {
        var version = _targets.AddVersion(_project);
        using var app = Factory(maxUploadMb: 1);
        using var client = app.CreateClient();
        client.Bearer(caller == "machine" ? TestTokens.Machine(CiClient) : TestTokens.Human("editor@example.test"));

        var response = await Upload(client, version.Id, new StringContent(MapOfSize(Mb + 1), Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("Source map too large", problem!.Title);
        Assert.Contains("1 MB", problem.Detail, StringComparison.Ordinal);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task A_chunked_upload_over_the_cap_is_refused_with_413()
    {
        var version = _targets.AddVersion(_project);
        using var app = Factory(maxUploadMb: 1);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient));

        var response = await Upload(client, version.Id, new UnsizedContent(MapOfSize(Mb + 1), "application/json"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }

    [Fact]
    public async Task An_upload_exactly_at_the_cap_is_stored()
    {
        var version = _targets.AddVersion(_project);
        using var app = Factory(maxUploadMb: 1);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient));

        var response = await Upload(client, version.Id, new UnsizedContent(MapOfSize(Mb), "application/json"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((int)Mb, Assert.Single(_artifacts.Saved).Bytes);
    }

    [Fact]
    public async Task An_upload_that_is_not_json_is_refused_with_415()
    {
        var version = _targets.AddVersion(_project);
        using var app = Factory(maxUploadMb: 1);
        using var client = app.CreateClient();
        client.Bearer(TestTokens.Machine(CiClient));

        var response = await Upload(client, version.Id, new StringContent(FixtureMap, Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Empty(_artifacts.Saved);
    }
}
