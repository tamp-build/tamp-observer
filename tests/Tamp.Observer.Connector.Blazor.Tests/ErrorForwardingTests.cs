using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Xunit;

namespace Tamp.Observer.Connector.Blazor.Tests;

/// <summary>
/// WebAssembly .NET exceptions (logged by Blazor, never seen by window.onerror) are forwarded to the browser module's
/// reportError, and the forwarder can never throw into, or loop through, the code that logged.
/// </summary>
public sealed class ErrorForwardingTests
{
    private sealed class OrderFailedException(string message) : InvalidOperationException(message);

    private static (ILogger Logger, FakeJsRuntime Js) Logger(IJSRuntime? runtime = null, FakeJsRuntime? fake = null)
    {
        fake ??= new FakeJsRuntime();
        var services = new ServiceCollection();
        services.AddSingleton(runtime ?? fake);
        var provider = new BrowserErrorLoggerProvider(services.BuildServiceProvider());
        return (provider.CreateLogger("Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer"), fake);
    }

    [Fact]
    public void An_exception_logged_at_error_is_reported_with_type_message_and_stack()
    {
        var (logger, js) = Logger();
        OrderFailedException thrown;
        try
        {
            throw new OrderFailedException("order 42 failed");
        }
        catch (OrderFailedException ex)
        {
            thrown = ex;
        }

        logger.LogCritical(thrown, "Unhandled exception rendering component: {Message}", thrown.Message);

        var call = Assert.Single(js.Calls);
        Assert.Equal("TampObserver.reportError", call.Identifier);
        using var args = JsonDocument.Parse(call.ArgsJson);
        var reported = args.RootElement[0];
        Assert.Equal("dotnet", reported.GetProperty("kind").GetString());
        Assert.Equal("error", reported.GetProperty("level").GetString());
        Assert.Equal($"{typeof(OrderFailedException).FullName}: order 42 failed", reported.GetProperty("message").GetString());
        // The full type name, as the ASP.NET Core connector states it on the server, so the class groups the same way.
        Assert.Equal(typeof(OrderFailedException).FullName, reported.GetProperty("type").GetString());
        Assert.Contains(nameof(An_exception_logged_at_error_is_reported_with_type_message_and_stack), reported.GetProperty("stack").GetString());
    }

    [Fact]
    public void Warnings_and_errors_without_an_exception_are_not_reported()
    {
        var (logger, js) = Logger();

        logger.LogWarning(new InvalidOperationException("only a warning"), "warn");
        logger.LogError("an error with no exception");

        Assert.Empty(js.Calls);
        Assert.False(logger.IsEnabled(LogLevel.Warning));
        Assert.False(logger.IsEnabled(LogLevel.None));
        Assert.True(logger.IsEnabled(LogLevel.Error));
        Assert.Null(logger.BeginScope("scope"));
    }

    [Fact]
    public void A_failing_interop_call_is_swallowed()
    {
        var (logger, js) = Logger(fake: new FakeJsRuntime { Respond = (_, _) => throw new JSException("TampObserver is not defined") });

        logger.LogError(new InvalidOperationException("x"), "boom");

        Assert.Single(js.Calls);
    }

    [Fact]
    public void A_log_written_while_forwarding_is_not_forwarded_again()
    {
        ILogger? logger = null;
        var fake = new FakeJsRuntime();
        fake.Respond = (_, _) =>
        {
            logger!.LogError(new InvalidOperationException("from inside the forwarder"), "nested");
            return null;
        };
        (logger, _) = Logger(fake: fake);

        logger.LogError(new InvalidOperationException("outer"), "outer");

        Assert.Single(fake.Calls);
    }

    [Fact]
    public void An_async_only_runtime_is_not_used()
    {
        var inner = new FakeJsRuntime();
        var (logger, _) = Logger(runtime: new AsyncOnlyJsRuntime(inner));

        logger.LogError(new InvalidOperationException("x"), "boom");

        Assert.Empty(inner.Calls);
    }

    [Fact]
    public void Without_a_js_runtime_nothing_happens()
    {
        using var provider = new BrowserErrorLoggerProvider(new ServiceCollection().BuildServiceProvider());

        provider.CreateLogger("c").LogError(new InvalidOperationException("x"), "boom");
    }
}
