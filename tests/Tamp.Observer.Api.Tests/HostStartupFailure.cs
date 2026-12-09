using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// Makes a test host that fails to start report its own startup error every time (TOBS-194).
/// <para>
/// For a top-level-statements Program, <c>WebApplicationFactory</c> does not start the host itself. Program's entry
/// point keeps running on its own thread and calls <c>app.Run()</c>, while the factory's thread waits in
/// <c>DeferredHost.StartAsync</c>, which first resolves <see cref="IHostApplicationLifetime"/> from the host to hear
/// <c>ApplicationStarted</c>, and otherwise learns of a failure only when the entry point completes with it. When a
/// hosted service fails fast (the OIDC metadata guard refusing an enforcing posture returns synchronously), the entry
/// point can fail the start and dispose the host (<c>RunAsync</c>'s <c>finally</c>) before the factory's thread has
/// resolved anything. The factory then throws <c>ObjectDisposedException</c> ("Cannot access a disposed object.
/// Object name: 'IServiceProvider'") instead of the startup error. Which thread wins depends on scheduling, so a test
/// asserting on the error passes alone and fails now and then in a full, loaded run.
/// </para>
/// <para>
/// The host logs the failure ("Hosting failed to start") before it is disposed, so this records the exception the
/// host logged and, when the factory lost the race, throws that instead of the disposal.
/// </para>
/// </summary>
internal sealed class HostStartupFailure : ILoggerProvider
{
    // The category of Microsoft.Extensions.Hosting.Internal.Host, which logs a failed start before rethrowing it.
    private const string HostCategory = "Microsoft.Extensions.Hosting.Internal.Host";

    private Exception? _failure;

    /// <summary>Use as a factory's <c>CreateHost</c> override: <c>HostStartupFailure.CreateHost(builder, base.CreateHost)</c>.</summary>
    public static IHost CreateHost(IHostBuilder builder, Func<IHostBuilder, IHost> create)
    {
        var startup = new HostStartupFailure();
        builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(startup));
        try
        {
            return create(builder);
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref startup._failure) is { } failure)
        {
            ExceptionDispatchInfo.Throw(failure);
            throw; // unreachable
        }
    }

    public ILogger CreateLogger(string categoryName) =>
        categoryName == HostCategory ? new HostLogger(this) : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    public void Dispose() { }

    private sealed class HostLogger(HostStartupFailure owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error && exception is not null)
                Interlocked.CompareExchange(ref owner._failure, exception, null);
        }
    }
}
