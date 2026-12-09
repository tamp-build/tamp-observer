using System.Data;
using DuckDB.NET.Data;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Storage.DuckDb.Tests.DuckDbPostgresFixture;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// The long-lived connection gate (TOBS-34): serialized parallel reads, the rebuild of a broken shared
/// connection, the gate surviving a failed attach or a cancelled wait, the Npgsql-to-libpq key aliases, and
/// cold-start reads against a database Marten has not created tables in yet.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DuckDbConnectionTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    private static readonly TimeWindow Window = new(0, 1000);
    private static readonly TimeSpan Deadlock = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task Parallel_reads_are_serialized_through_the_gate()
    {
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        await db.SaveRolledUp(Span(project, svc, "a", 1, 1), Span(project, svc, "a", 2, 1), Span(project, svc, "b", 3, 1));
        var query = new SpanQuery(project, Window);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => db.Reads.GetTopOperationsAsync(query)))
            .WaitAsync(Deadlock);

        Assert.All(results, r => Assert.Equal([new OperationStat("a", 2, 0), new OperationStat("b", 1, 0)], r));
    }

    [Fact]
    public async Task The_shared_connection_is_reused_and_rebuilt_once_broken()
    {
        var project = Guid.NewGuid();
        await db.Save(Span(project, Guid.NewGuid(), "op", 1, 7));
        var query = new SpanQuery(project, Window);
        using var reads = new DuckDbObservabilityStore(db.ConnectionString);
        Assert.Null(reads.SharedConnection);

        Assert.Equal(1, (await reads.GetLatencyPercentilesAsync(query)).Count);
        var first = reads.SharedConnection;
        Assert.NotNull(first);
        Assert.Equal(1, (await reads.GetLatencyPercentilesAsync(query)).Count);
        Assert.Same(first, reads.SharedConnection);

        // A connection that is no longer open is dropped and replaced (re-attaching Postgres) on the next read.
        await first.CloseAsync();
        Assert.Equal(1, (await reads.GetLatencyPercentilesAsync(query)).Count);
        Assert.NotSame(first, reads.SharedConnection);
        Assert.Equal(ConnectionState.Open, reads.SharedConnection!.State);
    }

    [Fact]
    public async Task A_failed_attach_releases_the_gate_for_the_next_read()
    {
        // Nothing listens on port 1, so the ATTACH fails fast. If the failure leaked the gate the second read
        // would block forever instead of failing the same way.
        using var reads = new DuckDbObservabilityStore("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none");
        var query = new SpanQuery(Guid.NewGuid(), Window);

        await Assert.ThrowsAsync<DuckDBException>(() => reads.GetTopOperationsAsync(query).WaitAsync(Deadlock));
        await Assert.ThrowsAsync<DuckDBException>(() => reads.GetTopOperationsAsync(query).WaitAsync(Deadlock));
    }

    [Fact]
    public async Task A_cancelled_wait_does_not_consume_the_gate()
    {
        var project = Guid.NewGuid();
        await db.Save(Span(project, Guid.NewGuid(), "op", 1, 1));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => db.Reads.GetTraceAsync(project, "trace", new CancellationToken(canceled: true)));

        var view = await db.Reads.GetTraceAsync(project, "trace").WaitAsync(Deadlock);
        Assert.Single(view.Spans);
    }

    [Fact]
    public async Task Npgsql_key_aliases_translate_to_libpq()
    {
        var project = Guid.NewGuid();
        await db.SaveRolledUp(Span(project, Guid.NewGuid(), "aliased", 1, 1));
        var b = new NpgsqlConnectionStringBuilder(db.ConnectionString);
        // Keys are matched case-insensitively and a segment without '=' is ignored rather than failing the parse.
        var aliased = $"Server={b.Host}; port={b.Port}; Database={b.Database}; User ID={b.Username}; Password={b.Password}; stray;";
        using var reads = new DuckDbObservabilityStore(aliased);

        var top = await reads.GetTopOperationsAsync(new SpanQuery(project, Window));

        Assert.Equal([new OperationStat("aliased", 1, 0)], top);
    }

    [Fact]
    public async Task Every_read_is_empty_before_any_table_exists()
    {
        // A database Marten has never written to: no observer schema at all. Like the Postgres provider (Marten
        // creates a document table on first query, rollup reads tolerate 42P01), every read is empty, not an error.
        var cold = await CreateDatabase();
        using var reads = new DuckDbObservabilityStore(cold);
        var p = Guid.NewGuid();
        var query = new SpanQuery(p, Window);

        Assert.Equal(new LatencyPercentiles(0, 0, 0, 0), await reads.GetLatencyPercentilesAsync(query));
        Assert.Empty(await reads.GetTopOperationsAsync(query));
        var view = await reads.GetTraceAsync(p, "trace");
        Assert.Empty(view.Spans);
        Assert.Empty(view.Logs);
        Assert.Empty(await reads.GetLogsAsync(new LogQuery(p, Window)));
        Assert.Null(await reads.GetLatestOccurrenceAsync(p, "fp"));
        Assert.Null(await reads.GetLatestOccurrenceBySessionAsync(p, "sess"));
        Assert.Null(await reads.GetLatestOccurrenceByTraceAsync(p, "trace"));
        Assert.Null(await reads.GetLatestExceptionAsync(p, "fp"));
        Assert.Equal([0L, 0], (await reads.GetSpanSeriesAsync(query, buckets: 2)).Select(b => b.Count));
        Assert.Empty(await reads.GetOperationSeriesAsync(query, buckets: 2));
        Assert.Empty(await reads.GetIssueSeriesAsync(p, Window, buckets: 2));
        Assert.Equal(0L, await reads.GetIssueSessionCountAsync(p, Window));
        Assert.Empty(await reads.GetOperationIssuesAsync(query));
        Assert.Empty(await reads.GetOccurrencesBySessionAsync(p, "sess"));
        Assert.Empty((await reads.GetSessionIssueCountsAsync(p, ["sess"]))!);
        Assert.Empty(await reads.GetEnvironmentFingerprintCountsAsync(p, [Guid.NewGuid()]));
        Assert.Empty(await reads.GetIssueEnvironmentCountsAsync(p, "fp", Window));
        Assert.Empty((await reads.GetExceptionStacktracesAsync(p, Guid.NewGuid()))!);
        // Every span and log read, the metric reads and the tail run inside Postgres (postgres_query, TOBS-174, TOBS-187,
        // TOBS-199): a missing table is Postgres's error there, not the attach's, and still reads as empty.
        Assert.Empty(await reads.GetLatestMetricsAsync(p, Window));
        Assert.Equal([new MetricBucket(0, null), new MetricBucket(500, null)],
            await reads.GetMetricSeriesAsync(p, "queue.depth", Window, buckets: 2));
        var tail = await reads.TailLogsAsync(new LogTailQuery(p, LogReceipt.StartingAt(DateTimeOffset.UnixEpoch)));
        Assert.Empty(tail.Logs);
        Assert.Null(tail.Last);
    }

    [Fact]
    public async Task Metric_reads_surface_an_unreachable_postgres()
    {
        // Only a missing table reads as empty; a Postgres outage is an error, not "no metrics".
        using var reads = new DuckDbObservabilityStore("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none");

        await Assert.ThrowsAsync<DuckDBException>(() => reads.GetLatestMetricsAsync(Guid.NewGuid(), Window).WaitAsync(Deadlock));
        await Assert.ThrowsAsync<DuckDBException>(
            () => reads.GetMetricSeriesAsync(Guid.NewGuid(), "queue.depth", Window, buckets: 2).WaitAsync(Deadlock));
    }

    [Fact]
    public async Task A_failed_attach_disposes_the_half_opened_connection()
    {
        var created = new List<DuckDBConnection>();
        using var reads = new DuckDbObservabilityStore("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none")
        {
            ConnectionFactory = () =>
            {
                var conn = new DuckDBConnection("DataSource=:memory:");
                created.Add(conn);
                return conn;
            },
        };
        var query = new SpanQuery(Guid.NewGuid(), Window);

        await Assert.ThrowsAsync<DuckDBException>(() => reads.GetTopOperationsAsync(query).WaitAsync(Deadlock));
        await Assert.ThrowsAsync<DuckDBException>(() => reads.GetTopOperationsAsync(query).WaitAsync(Deadlock));

        // Each attempt opened an in-process database, failed to attach, and disposed it; none is kept as shared.
        Assert.Equal(2, created.Count);
        Assert.All(created, c => Assert.Equal(ConnectionState.Closed, c.State));
        Assert.Null(reads.SharedConnection);
    }

    [Fact]
    public async Task Reads_see_tables_created_after_the_first_attach()
    {
        // Regression for TOBS-59: the long-lived connection attaches an empty database and caches that catalog.
        var cold = await CreateDatabase();
        using var reads = new DuckDbObservabilityStore(cold);
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        Assert.Empty(await reads.GetLatestMetricsAsync(project, Window));
        Assert.Empty((await reads.GetTraceAsync(project, "trace")).Spans);
        Assert.Empty(await reads.GetLogsAsync(new LogQuery(project, Window)));
        var attached = reads.SharedConnection;

        // Marten creates each table on its first write.
        using (var store = ObserverStore.For(cold))
        {
            await using var s = store.LightweightSession();
            s.Store(Span(project, svc, "op", 100, 5, trace: "trace"));
            s.Store(Log(project, svc, 200, "hello", trace: "trace"));
            s.Store(Metric(project, svc, "queue.depth", 4, 300));
            await s.SaveChangesAsync();
        }

        // The same connection now sees all three tables, without a restart or a reconnect.
        Assert.Equal([new MetricLatest("queue.depth", svc, 4, 300, MetricKinds.Gauge, 1)], await reads.GetLatestMetricsAsync(project, Window));
        Assert.Equal([new MetricBucket(0, 4)], await reads.GetMetricSeriesAsync(project, "queue.depth", Window, buckets: 1));
        var view = await reads.GetTraceAsync(project, "trace");
        Assert.Equal("op", Assert.Single(view.Spans).Name);
        Assert.Equal("hello", Assert.Single(view.Logs).Body);
        Assert.Equal("hello", Assert.Single(await reads.GetLogsAsync(new LogQuery(project, Window))).Body);
        Assert.Equal(1, (await reads.GetLatencyPercentilesAsync(new SpanQuery(project, Window))).Count);
        Assert.Same(attached, reads.SharedConnection);
    }

    [Fact]
    public async Task A_table_that_does_not_exist_does_not_clear_the_catalog_on_every_read()
    {
        // TOBS-85: an install that sends no metrics has no metric table; each read used to run pg_clear_cache, dropping
        // the cached schema of every attached table. Now Postgres is asked directly and the cache is left alone.
        var cold = await CreateDatabase();
        using var reads = new DuckDbObservabilityStore(cold);
        var project = Guid.NewGuid();
        var svc = Guid.NewGuid();
        using (var store = ObserverStore.For(cold))
        {
            // Another table exists, so the schema is there and only the metric and span tables are missing.
            await using var s = store.LightweightSession();
            s.Store(Log(project, svc, 200, "hello", trace: "trace", fingerprint: "fp"));
            await s.SaveChangesAsync();
        }

        Assert.Single(await reads.GetLogsAsync(new LogQuery(project, Window)));
        // A read of both signals reads the log table, the span table missing beside it (TOBS-199): each signal is its own
        // remote read, so one missing table hides nothing of the other.
        var view = await reads.GetTraceAsync(project, "trace");
        Assert.Empty(view.Spans);
        Assert.Equal("hello", Assert.Single(view.Logs).Body);
        Assert.Equal("log", (await reads.GetLatestOccurrenceAsync(project, "fp"))?.Source);
        Assert.Equal(1, Assert.Single(await reads.GetIssueEnvironmentCountsAsync(project, "fp", Window)).Count);
        var before = reads.CatalogRefreshCount;
        for (var i = 0; i < 3; i++)
            Assert.Empty(await reads.GetLatestMetricsAsync(project, Window));
        Assert.Equal(before, reads.CatalogRefreshCount);

        // The table appears: the very next read sees it (TOBS-59 still holds), refreshing at most once.
        using (var store = ObserverStore.For(cold))
        {
            await using var s = store.LightweightSession();
            s.Store(Metric(project, svc, "queue.depth", 4, 300));
            await s.SaveChangesAsync();
        }
        Assert.Equal([new MetricLatest("queue.depth", svc, 4, 300, MetricKinds.Gauge, 1)], await reads.GetLatestMetricsAsync(project, Window));
        Assert.InRange(reads.CatalogRefreshCount, before, before + 1);
    }

    private async Task<string> CreateDatabase()
    {
        var name = "cold_" + Guid.NewGuid().ToString("N")[..12];
        await using (var conn = new NpgsqlConnection(db.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE {name}", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        return new NpgsqlConnectionStringBuilder(db.ConnectionString) { Database = name }.ConnectionString;
    }
}
