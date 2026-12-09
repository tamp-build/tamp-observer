using System.Data;
using DuckDB.NET.Data;
using Npgsql;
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
        await db.Save(Span(project, svc, "a", 1, 1), Span(project, svc, "a", 2, 1), Span(project, svc, "b", 3, 1));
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
        await db.Save(Span(project, Guid.NewGuid(), "aliased", 1, 1));
        var b = new NpgsqlConnectionStringBuilder(db.ConnectionString);
        // Keys are matched case-insensitively and a segment without '=' is ignored rather than failing the parse.
        var aliased = $"Server={b.Host}; port={b.Port}; Database={b.Database}; User ID={b.Username}; Password={b.Password}; stray;";
        using var reads = new DuckDbObservabilityStore(aliased);

        var top = await reads.GetTopOperationsAsync(new SpanQuery(project, Window));

        Assert.Equal([new OperationStat("aliased", 1, 0)], top);
    }

    [Fact]
    public async Task Metric_reads_are_empty_before_the_metric_table_exists()
    {
        // A database Marten has never written to: no observer tables at all.
        var cold = await CreateDatabase();
        using var reads = new DuckDbObservabilityStore(cold);
        var project = Guid.NewGuid();

        Assert.Empty(await reads.GetLatestMetricsAsync(project, Window));
        var series = await reads.GetMetricSeriesAsync(project, "queue.depth", Window, buckets: 2);
        Assert.Equal([new MetricBucket(0, 0), new MetricBucket(500, 0)], series);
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
        await Assert.ThrowsAsync<DuckDBException>(() => reads.GetTraceAsync(project, "trace"));
        await Assert.ThrowsAsync<DuckDBException>(() => reads.GetLogsAsync(new LogQuery(project, Window)));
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
        Assert.Equal([new MetricLatest("queue.depth", svc, 4, 300)], await reads.GetLatestMetricsAsync(project, Window));
        Assert.Equal([new MetricBucket(0, 4)], await reads.GetMetricSeriesAsync(project, "queue.depth", Window, buckets: 1));
        var view = await reads.GetTraceAsync(project, "trace");
        Assert.Equal("op", Assert.Single(view.Spans).Name);
        Assert.Equal("hello", Assert.Single(view.Logs).Body);
        Assert.Equal("hello", Assert.Single(await reads.GetLogsAsync(new LogQuery(project, Window))).Body);
        Assert.Equal(1, (await reads.GetLatencyPercentilesAsync(new SpanQuery(project, Window))).Count);
        Assert.Same(attached, reads.SharedConnection);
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
