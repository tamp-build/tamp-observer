using System.Collections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace Tamp.Observer.Connector.AspNetCore;

/// <summary>
/// Hooks <see cref="AppDomain.UnhandledException"/> and <see cref="TaskScheduler.UnobservedTaskException"/> for
/// the host's lifetime and turns each into one error log record carrying exception.type, exception.message and
/// exception.stacktrace (the same attributes as the request span's exception event). It only observes: it never
/// marks a task exception observed and never changes whether the process terminates.
/// </summary>
internal sealed class UnhandledExceptionHooks(ILoggerFactory loggerFactory, IServiceProvider services) : IHostedService, IDisposable
{
    internal const string Category = "Tamp.Observer.Connector.UnhandledException";

    private readonly ILogger _logger = loggerFactory.CreateLogger(Category);
    private int _subscribed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _subscribed, 1) == 0)
        {
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Unsubscribe();
        return Task.CompletedTask;
    }

    public void Dispose() => Unsubscribe();

    private void Unsubscribe()
    {
        if (Interlocked.Exchange(ref _subscribed, 0) == 1)
        {
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        }
    }

    internal void OnUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is not Exception ex)
            return;

        Log(e.IsTerminating ? LogLevel.Critical : LogLevel.Error, "AppDomain.UnhandledException", ex);

        // The process is about to die: push what is buffered before it does.
        if (e.IsTerminating)
            Flush();
    }

    internal void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        var aggregate = e.Exception.Flatten();
        var ex = aggregate.InnerExceptions.Count == 1 ? aggregate.InnerExceptions[0] : aggregate;
        Log(LogLevel.Error, "TaskScheduler.UnobservedTaskException", ex);
    }

    private void Log(LogLevel level, string source, Exception ex)
    {
        try
        {
            // The exception rides as explicit attributes rather than the ILogger exception argument: the OTLP log
            // exporter would otherwise write its own exception.type (the short type name) next to ours, and the
            // span event uses the full name. One spelling keeps a span and a log of the same exception in one Issue.
            _logger.Log(level, default, new ExceptionLogState(source, ex), null, ExceptionLogState.Format);
        }
        catch
        {
            // Never let telemetry throw from inside a crash handler.
        }
    }

    private void Flush()
    {
        try
        {
            services.GetService<LoggerProvider>()?.ForceFlush(2000);
            services.GetService<TracerProvider>()?.ForceFlush(2000);
        }
        catch
        {
            // Best effort only.
        }
    }

    /// <summary>Structured log state: the three exception attributes plus the hook that saw it.</summary>
    internal sealed class ExceptionLogState(string source, Exception ex) : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private readonly KeyValuePair<string, object?>[] _items =
        [
            new(ExceptionAttributes.Type, ExceptionAttributes.TypeOf(ex)),
            new(ExceptionAttributes.Message, ex.Message),
            new(ExceptionAttributes.StackTrace, ExceptionAttributes.StackTraceOf(ex)),
            new("exception.source", source),
            new("{OriginalFormat}", "Unhandled exception ({exception.source}): {exception.type}: {exception.message}"),
        ];

        public static string Format(ExceptionLogState state, Exception? _) =>
            $"Unhandled exception ({state._items[3].Value}): {state._items[0].Value}: {state._items[1].Value}";

        public KeyValuePair<string, object?> this[int index] => _items[index];
        public int Count => _items.Length;
        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => ((IEnumerable<KeyValuePair<string, object?>>)_items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public override string ToString() => Format(this, null);
    }
}

/// <summary>Logs, once at startup, why the connector is off (ADR 0018 section 5). Never throws.</summary>
internal sealed class ConnectorDisabledNotice(ILoggerFactory loggerFactory, string reason) : IHostedService
{
    internal const string Category = "Tamp.Observer.Connector";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        loggerFactory.CreateLogger(Category).LogInformation(
            "tamp-observer connector is off: {Reason}. No telemetry will be exported.", reason);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
