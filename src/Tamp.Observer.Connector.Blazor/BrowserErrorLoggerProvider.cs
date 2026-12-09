using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace Tamp.Observer.Connector.Blazor;

/// <summary>One error handed to the browser module's <c>reportError</c> (the <c>ReportedError</c> shape in errors.ts).
/// <see cref="Type"/> is the exception's full type name, the <c>exception.type</c> the ASP.NET Core connector states on
/// the server, so the same exception class groups the same way in WebAssembly and on the server (TOBS-104).</summary>
internal sealed record BrowserReportedError(string Kind, string Level, string Message, string? Stack, string Type);

/// <summary>
/// WebAssembly only: forwards each exception logged at Error or above to the browser module, which ships it to the
/// front door's client relay with the session id, like a script error. In WebAssembly an unhandled exception in a
/// component never reaches <c>window.onerror</c>; Blazor logs it (the renderer, at Critical) and writes it to the
/// console, so the logger is where it can be caught. Server-side exceptions are not forwarded: the ASP.NET Core
/// connector exports those as OTLP, stamped with the session from the request's cookie.
/// </summary>
internal sealed class BrowserErrorLoggerProvider(IServiceProvider services) : ILoggerProvider
{
    internal const string Kind = "dotnet";
    private const string ReportFunction = "TampObserver.reportError";

    // WebAssembly runs .NET on one thread; the flag stops a log written while forwarding from forwarding again.
    [ThreadStatic] private static bool t_forwarding;

    private IJSInProcessRuntime? _js;

    public ILogger CreateLogger(string categoryName) => new BrowserErrorLogger(this);

    public void Dispose()
    {
    }

    internal void Forward(Exception exception)
    {
        if (t_forwarding)
            return;
        t_forwarding = true;
        try
        {
            // Resolved on first use, not in the constructor: the logger provider is built before the JS runtime is.
            _js ??= services.GetService<IJSRuntime>() as IJSInProcessRuntime;
            _js?.InvokeVoid(ReportFunction, ToReported(exception));
        }
        catch
        {
            // Never let error forwarding throw into the code that was logging.
        }
        finally
        {
            t_forwarding = false;
        }
    }

    internal static BrowserReportedError ToReported(Exception exception)
    {
        var type = exception.GetType().FullName ?? exception.GetType().Name;
        return new(Kind, "error", $"{type}: {exception.Message}", exception.ToString(), type);
    }

    private sealed class BrowserErrorLogger(BrowserErrorLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null && IsEnabled(logLevel))
                owner.Forward(exception);
        }
    }
}
