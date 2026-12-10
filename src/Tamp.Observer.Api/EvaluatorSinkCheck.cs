using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;

namespace Tamp.Observer.Api;

/// <summary>
/// The API reads spans and logs from the store <c>OBSERVER_STORE</c> selects, and the evaluator writes them where
/// <c>OBSERVER_SINK</c> says, in another process (TOBS-209). The API cannot see that setting; the only word it has is the
/// evaluator's last retention report (<see cref="RetentionStatus.Sink"/>, TOBS-206). When that report names a sink this
/// API's store cannot read, every span and log the evaluator admits is invisible here, so the API says so as it starts.
/// A warning, not a refusal: the report may predate a tier move still in progress.
/// </summary>
public static class EvaluatorSinkCheck
{
    /// <summary>The startup warning when <paramref name="status"/> reports a sink the <paramref name="storeTier"/>
    /// cannot read; null when it can, or when there is no report, or the report does not name a sink this API knows.</summary>
    public static string? Warning(RetentionStatus? status, string storeTier)
    {
        if (status?.Sink is not { } reported || string.IsNullOrWhiteSpace(reported))
            return null;
        string sink;
        try
        {
            sink = TierDials.Sink(reported);
        }
        catch (InvalidOperationException)
        {
            return null; // a sink this API does not know: nothing to judge it against
        }

        var reportedAt = status.LastRunAt is { } at ? $" (at {at.UtcDateTime:u})" : "";
        if (sink == "clickhouse" && storeTier != "clickhouse")
            return $"The evaluator last reported{reportedAt} writing spans and logs to ClickHouse ({TierDials.SinkVariable}=clickhouse), "
                + $"but this API reads them from Postgres ({TierDials.StoreVariable}={storeTier}): spans and logs the evaluator "
                + $"admits are invisible here. Set {TierDials.StoreVariable}=clickhouse and {TierDials.ClickHouseVariable} on the "
                + "API, unless the evaluator is being moved between tiers.";
        if (sink == "postgres" && storeTier == "clickhouse")
            return $"The evaluator last reported{reportedAt} writing spans and logs to Postgres ({TierDials.SinkVariable}=postgres), "
                + $"but this API reads them from ClickHouse ({TierDials.StoreVariable}=clickhouse), which receives none: spans and "
                + $"logs the evaluator admits are invisible here. Set {TierDials.StoreVariable} to postgres or duckdb on the API, "
                + $"or {TierDials.SinkVariable}=clickhouse on the evaluator, unless the evaluator is being moved between tiers.";
        return null;
    }
}

/// <summary>Reads the evaluator's last retention report. A seam so a test host can supply one.</summary>
public interface IRetentionStatusSource
{
    /// <summary>The report, or null when there is none or it cannot be read.</summary>
    Task<RetentionStatus?> LoadAsync(CancellationToken ct);
}

/// <summary>The report as the evaluator stored it in Postgres.</summary>
public sealed class MartenRetentionStatusSource(IDocumentStore docs) : IRetentionStatusSource
{
    public Task<RetentionStatus?> LoadAsync(CancellationToken ct) => HealthReport.RetentionStatusAsync(docs, ct);
}

/// <summary>
/// Logs <see cref="EvaluatorSinkCheck.Warning"/> once as the API starts. It runs in the background, so a database that
/// is slow to answer never holds up the start, and a report that cannot be read logs nothing.
/// </summary>
public sealed class EvaluatorSinkStartupCheck(
    IRetentionStatusSource source, string storeTier, ILogger<EvaluatorSinkStartupCheck> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        RetentionStatus? status;
        try
        {
            status = await source.LoadAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "The evaluator's retention report could not be read; its sink is not checked");
            return;
        }

        if (EvaluatorSinkCheck.Warning(status, storeTier) is { } warning)
            logger.LogWarning("{Warning}", warning);
    }
}
