using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.JSInterop;

namespace Tamp.Observer.Connector.Blazor.Tests;

/// <summary>
/// Configuration built only from the given pairs. Tests never read the process environment: CI exports OTEL_* for
/// the build's own telemetry, and that must not leak into connector assertions.
/// </summary>
internal static class TestConfig
{
    public static IConfiguration From(params (string Key, string Value)[] pairs) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(pairs.Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)))
            .Build();

    public static IConfiguration Empty => From();
}

/// <summary>One interop call a fake runtime received; the arguments as JSON (camelCase, as Blazor sends them).</summary>
internal sealed record JsCall(string Identifier, string ArgsJson);

/// <summary>
/// A scripted JS runtime: records every call and answers from <see cref="Respond"/>. In-process (the WebAssembly
/// shape) unless constructed otherwise; the async calls work either way.
/// </summary>
internal class FakeJsRuntime : IJSInProcessRuntime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public List<JsCall> Calls { get; } = [];

    /// <summary>Answers a call (identifier, args) with a value, or throws to simulate a JS failure.</summary>
    public Func<string, object?[]?, object?> Respond { get; set; } = (_, _) => null;

    private object? Record(string identifier, object?[]? args)
    {
        Calls.Add(new JsCall(identifier, JsonSerializer.Serialize(args ?? [], Json)));
        return Respond(identifier, args);
    }

    public TResult Invoke<TResult>(string identifier, params object?[]? args) => (TResult)Record(identifier, args)!;

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
        ValueTask.FromResult((TValue)Record(identifier, args)!);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);
}

/// <summary>A runtime that is only asynchronous, like the server's per-circuit runtime.</summary>
internal sealed class AsyncOnlyJsRuntime(FakeJsRuntime inner) : IJSRuntime
{
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => inner.InvokeAsync<TValue>(identifier, args);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        inner.InvokeAsync<TValue>(identifier, args);
}

/// <summary>A module reference that records calls through the same fake runtime and notes its disposal.</summary>
internal sealed class FakeModule(FakeJsRuntime runtime) : IJSObjectReference
{
    public bool Disposed { get; private set; }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => runtime.InvokeAsync<TValue>("module." + identifier, args);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

/// <summary>The innermost handler: answers 200 and keeps the requests it saw.</summary>
internal sealed class RecordingHandler : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }
}
