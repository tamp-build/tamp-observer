using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// A loopback Kestrel host that answers every request with a fixed status, standing in for a webhook receiver or
/// a collector's OTLP/HTTP receiver so a send can be observed without leaving the machine. Every request's path,
/// <c>Authorization</c> header and body is recorded.
/// </summary>
internal sealed class StubHttpEndpoint : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<StubRequest> _received = new();

    private StubHttpEndpoint(int status, TimeSpan delay)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.Run(async ctx =>
        {
            // Read the whole body first so the reply never races the request.
            using var reader = new StreamReader(ctx.Request.Body);
            var body = await reader.ReadToEndAsync();
            var authorization = ctx.Request.Headers.Authorization.ToString();
            _received.Enqueue(new StubRequest(ctx.Request.Path, authorization.Length == 0 ? null : authorization, body));
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, ctx.RequestAborted).ContinueWith(_ => { }, TaskScheduler.Default);
            ctx.Response.StatusCode = status;
        });
    }

    /// <summary>Start a stub that answers with <paramref name="status"/>, after <paramref name="delay"/> when given (a
    /// receiver slower than the caller's timeout).</summary>
    public static async Task<StubHttpEndpoint> StartAsync(int status, TimeSpan delay = default)
    {
        var stub = new StubHttpEndpoint(status, delay);
        await stub._app.StartAsync();
        return stub;
    }

    public string BaseUrl => _app.Urls.First().TrimEnd('/');

    public string Url => BaseUrl + "/hook";

    public IReadOnlyList<StubRequest> Received => _received.ToArray();

    public string? LastPath => _received.LastOrDefault()?.Path;

    public int Requests => _received.Count;

    /// <summary>The first request to <paramref name="path"/>, waiting up to <paramref name="timeout"/> for it.</summary>
    public async Task<StubRequest> WaitForAsync(string path, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (_received.FirstOrDefault(r => r.Path == path) is { } hit)
                return hit;
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException(
                    $"no request to {path} within {timeout}; got [{string.Join(", ", _received.Select(r => r.Path))}]");
            await Task.Delay(50);
        }
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();
}

/// <summary>One request the stub received: its path, its <c>Authorization</c> header (null when absent) and its body.</summary>
internal sealed record StubRequest(string Path, string? Authorization, string Body);
