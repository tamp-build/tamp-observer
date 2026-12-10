using Microsoft.Extensions.Logging;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// TOBS-209: the API cannot see the evaluator's OBSERVER_SINK, only the sink the evaluator last reported with its
/// retention pass (TOBS-206). A reported sink this API's store cannot read means spans and logs are invisible here, which
/// the API warns about as it starts. It never refuses: the report may predate a tier move still in progress.
/// </summary>
public sealed class EvaluatorSinkCheckTests
{
    [Theory]
    [InlineData("clickhouse", "postgres")]
    [InlineData("clickhouse", "duckdb")]
    [InlineData("ClickHouse", "duckdb")] // matched the way the dial is read
    [InlineData("postgres", "clickhouse")]
    public void A_sink_the_store_cannot_read_is_warned_about(string sink, string store)
    {
        var warning = EvaluatorSinkCheck.Warning(new RetentionStatus { Sink = sink }, store);

        Assert.NotNull(warning);
        Assert.Contains($"OBSERVER_SINK={sink.ToLowerInvariant()}", warning);
        Assert.Contains($"OBSERVER_STORE={store}", warning);
        Assert.Contains("spans and logs the evaluator admits are invisible here", warning);
        Assert.Contains("unless the evaluator is being moved between tiers", warning);
    }

    [Theory]
    [InlineData("postgres", "postgres")]
    [InlineData("postgres", "duckdb")]
    [InlineData("clickhouse", "clickhouse")]
    public void A_sink_the_store_reads_is_not_warned_about(string sink, string store) =>
        Assert.Null(EvaluatorSinkCheck.Warning(new RetentionStatus { Sink = sink }, store));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("columnar")] // a sink this API does not know: nothing to judge it against
    public void No_reported_sink_is_not_warned_about(string? sink) =>
        Assert.Null(EvaluatorSinkCheck.Warning(new RetentionStatus { Sink = sink }, "duckdb"));

    [Fact]
    public void No_report_at_all_is_not_warned_about() =>
        Assert.Null(EvaluatorSinkCheck.Warning(null, "clickhouse"));

    [Fact]
    public void The_warning_says_when_the_evaluator_reported()
    {
        var at = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

        var warning = EvaluatorSinkCheck.Warning(new RetentionStatus { Sink = "clickhouse", LastRunAt = at }, "postgres");

        Assert.Contains("(at 2026-12-09 10:00:00Z)", warning);
    }

    [Fact]
    public async Task The_startup_check_logs_the_warning_once()
    {
        var logger = new RecordingLogger();
        var check = new EvaluatorSinkStartupCheck(new Source(new RetentionStatus { Sink = "clickhouse" }), "duckdb", logger);

        await RunAsync(check);

        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("OBSERVER_STORE=duckdb", message);
    }

    [Fact]
    public async Task The_startup_check_is_quiet_when_the_tiers_agree()
    {
        var logger = new RecordingLogger();
        var check = new EvaluatorSinkStartupCheck(new Source(new RetentionStatus { Sink = "clickhouse" }), "clickhouse", logger);

        await RunAsync(check);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task A_report_that_cannot_be_read_neither_warns_nor_stops_the_api()
    {
        var logger = new RecordingLogger();
        var check = new EvaluatorSinkStartupCheck(new Source(null, new InvalidOperationException("no database")), "duckdb", logger);

        await RunAsync(check);

        Assert.DoesNotContain(logger.Entries, e => e.Level >= LogLevel.Warning);
        Assert.True(check.ExecuteTask!.IsCompletedSuccessfully);
    }

    private static async Task RunAsync(EvaluatorSinkStartupCheck check)
    {
        await check.StartAsync(CancellationToken.None);
        await check.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
        await check.StopAsync(CancellationToken.None);
    }

    private sealed class Source(RetentionStatus? status, Exception? failure = null) : IRetentionStatusSource
    {
        public Task<RetentionStatus?> LoadAsync(CancellationToken ct) =>
            failure is null ? Task.FromResult(status) : Task.FromException<RetentionStatus?>(failure);
    }

    private sealed class RecordingLogger : ILogger<EvaluatorSinkStartupCheck>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
