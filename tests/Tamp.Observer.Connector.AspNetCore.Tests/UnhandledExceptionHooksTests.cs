using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// AppDomain.UnhandledException and TaskScheduler.UnobservedTaskException each become one error log record with
/// the same exception attributes the request span's exception event carries.
/// </summary>
public sealed class UnhandledExceptionHooksTests
{
    private sealed class CrashException(string message) : Exception(message);

    private static (ServiceProvider Provider, UnhandledExceptionHooks Hooks, LogCapture Logs) Build()
    {
        var logs = new LogCapture();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, o =>
        {
            o.ProjectKey = "hooks";
            o.CollectorEndpoint = "http://127.0.0.1:9";
            o.ConfigureLogging(l => l.AddProcessor(logs));
        });
        var provider = services.BuildServiceProvider();
        var hooks = provider.GetServices<IHostedService>().OfType<UnhandledExceptionHooks>().Single();
        return (provider, hooks, logs);
    }

    private static Exception Thrown(string message)
    {
        try
        {
            throw new CrashException(message);
        }
        catch (CrashException ex)
        {
            return ex;
        }
    }

    private static void AssertExceptionRecord(CapturedLog record, LogLevel level, Exception ex, string source)
    {
        Assert.Equal(UnhandledExceptionHooks.Category, record.Category);
        Assert.Equal(level, record.Level);
        Assert.Equal(typeof(CrashException).FullName, record.Attributes["exception.type"]);
        Assert.Equal(ex.Message, record.Attributes["exception.message"]);
        Assert.Equal(ex.ToString(), record.Attributes["exception.stacktrace"]);
        Assert.Equal(source, record.Attributes["exception.source"]);
        // The log privacy default (TOBS-96): the body is the message template, and the exception text rides in
        // the attributes above rather than in rendered free text.
        Assert.Equal("Unhandled exception ({exception.source}): {exception.type}: {exception.message}", record.Body);
    }

    [Fact]
    public async Task AppDomain_unhandled_exception_logs_one_critical_record_with_the_exception_attributes()
    {
        var (provider, hooks, logs) = Build();
        await using var _ = provider;
        var ex = Thrown("domain went down");

        hooks.OnUnhandledException(null, new UnhandledExceptionEventArgs(ex, isTerminating: true));

        var record = Assert.Single(logs.Records, r => r.Category == UnhandledExceptionHooks.Category);
        AssertExceptionRecord(record, LogLevel.Critical, ex, "AppDomain.UnhandledException");
    }

    [Fact]
    public async Task Unobserved_task_exception_logs_one_error_record_for_the_inner_exception()
    {
        var (provider, hooks, logs) = Build();
        await using var _ = provider;
        var ex = Thrown("task faulted unobserved");
        var args = new UnobservedTaskExceptionEventArgs(new AggregateException(ex));

        hooks.OnUnobservedTaskException(null, args);

        var record = Assert.Single(logs.Records, r => r.Category == UnhandledExceptionHooks.Category);
        AssertExceptionRecord(record, LogLevel.Error, ex, "TaskScheduler.UnobservedTaskException");
        Assert.False(args.Observed); // observes only; never changes the runtime's handling
    }

    [Fact]
    public async Task A_non_exception_crash_object_is_ignored()
    {
        var (provider, hooks, logs) = Build();
        await using var _ = provider;

        hooks.OnUnhandledException(null, new UnhandledExceptionEventArgs("not an exception", isTerminating: false));

        Assert.DoesNotContain(logs.Records, r => r.Category == UnhandledExceptionHooks.Category);
    }

    [Fact]
    public async Task Start_and_stop_subscribe_and_unsubscribe_cleanly()
    {
        var (provider, hooks, _) = Build();
        await using var __ = provider;

        await hooks.StartAsync(CancellationToken.None);
        await hooks.StartAsync(CancellationToken.None); // idempotent
        await hooks.StopAsync(CancellationToken.None);
        await hooks.StopAsync(CancellationToken.None);
    }
}
