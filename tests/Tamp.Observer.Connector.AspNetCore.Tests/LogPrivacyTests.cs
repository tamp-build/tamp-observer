using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using Xunit;

namespace Tamp.Observer.Connector.AspNetCore.Tests;

/// <summary>
/// The log privacy defaults (TOBS-96): by default the exported record carries the message template, not the
/// rendered message, and no logger scopes. Each can be switched back on through the connector options.
/// </summary>
public sealed class LogPrivacyTests
{
    private const string Template = "Order {OrderId} placed";
    private const string RenderedValue = "order-4711";
    private const string ScopeKey = "RequestPath";
    private const string ScopeValue = "/customers/9001/orders";

    [Fact]
    public void By_default_neither_the_rendered_message_nor_a_scope_is_exported()
    {
        var record = ExportOne(_ => { });

        Assert.Null(record.FormattedMessage);
        Assert.Equal(Template, record.Body);
        Assert.DoesNotContain(RenderedValue, record.Body);
        Assert.Empty(Scopes(record));
    }

    [Fact]
    public void IncludeFormattedMessage_opts_back_in_to_the_rendered_message()
    {
        var record = ExportOne(o => o.IncludeFormattedMessage = true);

        Assert.Equal($"Order {RenderedValue} placed", record.FormattedMessage);
        Assert.Empty(Scopes(record));
    }

    [Fact]
    public void IncludeScopes_opts_back_in_to_scopes()
    {
        var record = ExportOne(o => o.IncludeScopes = true);

        Assert.Null(record.FormattedMessage);
        Assert.Contains(new KeyValuePair<string, object?>(ScopeKey, ScopeValue), Scopes(record));
    }

    [Fact]
    public void The_privacy_options_default_to_off()
    {
        var options = new TampObserverConnectorOptions();

        Assert.False(options.IncludeFormattedMessage);
        Assert.False(options.IncludeScopes);
    }

    /// <summary>
    /// Logs one templated message inside one scope through a configured connector and returns what an in-memory
    /// exporter received. The in-memory exporter sees the record exactly as the connector's OTLP exporter does:
    /// the rendered message and the scopes are decided by the logger options before any processor runs.
    /// </summary>
    private static LogRecord ExportOne(Action<TampObserverConnectorOptions> configure)
    {
        var exported = new List<LogRecord>();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTampObserver(TestConfig.Empty, o =>
        {
            o.ProjectKey = "privacy";
            o.CollectorEndpoint = "http://127.0.0.1:9";
            o.ConfigureLogging(l => l.AddInMemoryExporter(exported));
            configure(o);
        });

        using var provider = services.BuildServiceProvider();
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("privacy");
        using (logger.BeginScope(new Dictionary<string, object?> { [ScopeKey] = ScopeValue }))
            logger.LogInformation(Template, RenderedValue);
        provider.GetRequiredService<LoggerProvider>().ForceFlush(5000);

        return Assert.Single(exported);
    }

    private static List<KeyValuePair<string, object?>> Scopes(LogRecord record)
    {
        var items = new List<KeyValuePair<string, object?>>();
        record.ForEachScope(
            (scope, state) =>
            {
                foreach (var item in scope)
                    state.Add(item);
            },
            items);
        return items;
    }
}
