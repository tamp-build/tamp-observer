using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-LOGTIME tier parity: a log carrying only its observed time, one carrying neither time, a span with no start
/// time and a metric point with no time, admitted through the real evaluator and read from the DuckDB tier (over the
/// Postgres-written rows) exactly as from the Postgres floor. DuckDB answers the chart reads from raw events, so a
/// chart bucket and the log search over it must agree on DuckDB as well.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LogEventTimeParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    [Fact]
    public async Task Logs_without_their_own_time_are_findable_where_they_are_charted_on_Postgres_and_DuckDB()
    {
        var admitted = await LogEventTimeIngest.AdmitAsync(
            db.Store, new MartenEventSink(db.Store), "logtime-duck-" + Guid.NewGuid().ToString("N")[..8]);
        // The production rollup grid, as DuckDB runs, rather than the shared reader's exact one.
        using var duck = new DuckDbObservabilityStore(db.ConnectionString);

        await LogEventTimeIngest.AssertFindableAsync(new MartenObservabilityStore(db.Store, db.ConnectionString), admitted);
        await LogEventTimeIngest.AssertFindableAsync(duck, admitted);
    }
}
