using Tamp.Observer.Tests.Shared;
using Marten;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// Raw telemetry retention keys on when the collector received a row, never on the agent's clock (TOBS-137, ADR 0008:
/// agent clocks are untrusted). An agent running a year slow stamps its spans, logs and metric points a year in the
/// past; pruned by that time, everything it sent was deleted at the first pass after it arrived.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TelemetryRetentionTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly RetentionPolicy Policy = new(TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromHours(1));

    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenEventSink _sink = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync(); // the tests count every stored row
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _sink = new MartenEventSink(_store);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private static long Nano(DateTimeOffset t) => t.ToUnixTimeMilliseconds() * 1_000_000L;

    /// <summary>A batch of one span, one log and one metric point, stamped by the agent at <paramref name="agentTime"/>
    /// and received by the collector at <paramref name="receivedAt"/>.</summary>
    private static AdmittedBatch Telemetry(string receipt, DateTimeOffset agentTime, DateTimeOffset receivedAt)
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var t = Nano(agentTime);
        return new AdmittedBatch([], [], [],
            [new IngestedSpan
            {
                ProjectId = project, ServiceId = service, TraceId = receipt, SpanId = receipt, Name = "op",
                StartUnixNano = t, EndUnixNano = t + 5, DurationNano = 5, ReceiptId = receipt, ReceivedAt = receivedAt,
            }],
            [new IngestedLog { ProjectId = project, ServiceId = service, TimeUnixNano = t, Body = "b", ReceiptId = receipt, ReceivedAt = receivedAt }],
            [], null,
            [new IngestedMetric { ProjectId = project, ServiceId = service, Name = "m", Value = 1, TimeUnixNano = t, ReceiptId = receipt, ReceivedAt = receivedAt }]);
    }

    private async Task<string[]> ReceiptsAsync<T>(Func<T, string> receipt) where T : notnull
    {
        await using var q = _store.QuerySession();
        return (await q.Query<T>().ToListAsync()).Select(receipt).Order().ToArray();
    }

    [Fact]
    public async Task A_slow_agent_clock_does_not_get_fresh_telemetry_pruned()
    {
        // Received an hour ago, stamped by an agent whose clock is a year behind.
        await _sink.WriteAsync(Telemetry("slow-clock", agentTime: Now.AddYears(-1), receivedAt: Now.AddHours(-1)));
        // Received 40 days ago with an honest clock: past the 30-day window.
        await _sink.WriteAsync(Telemetry("expired", agentTime: Now.AddDays(-40), receivedAt: Now.AddDays(-40)));
        // Received 40 days ago from an agent whose clock runs a year fast: its event time is in the future, but it has
        // been held for 40 days and is past the window all the same.
        await _sink.WriteAsync(Telemetry("fast-clock", agentTime: Now.AddYears(1), receivedAt: Now.AddDays(-40)));

        var status = await RetentionRunner.RunOnceAsync(_conn, _store, Policy, Now);

        Assert.Null(status.LastError);
        Assert.Equal(6, status.LastTelemetryRemoved); // span + log + metric, for each of the two expired receipts
        Assert.Equal(["slow-clock"], await ReceiptsAsync<IngestedSpan>(s => s.ReceiptId));
        Assert.Equal(["slow-clock"], await ReceiptsAsync<IngestedLog>(l => l.ReceiptId));
        Assert.Equal(["slow-clock"], await ReceiptsAsync<IngestedMetric>(m => m.ReceiptId));
    }

    [Fact]
    public async Task The_oldest_record_on_the_storage_page_is_measured_by_received_time()
    {
        // Otherwise the slow agent's kept rows would read as a year overdue for pruning on every pass.
        var received = Now.AddHours(-1);
        await _sink.WriteAsync(Telemetry("slow-clock", agentTime: Now.AddYears(-1), receivedAt: received));

        var inventory = await RetentionInventory.ReadAsync(_conn);

        foreach (var type in new[] { "spans", "logs", "metrics" })
            Assert.Equal(Nano(received), inventory.Single(r => r.Type == type).OldestUnixNano);
    }

    [Theory]
    [InlineData("mt_doc_ingestedspan")]
    [InlineData("mt_doc_ingestedlog")]
    [InlineData("mt_doc_ingestedmetric")]
    public async Task The_received_time_prune_and_oldest_read_are_served_by_an_index(string table)
    {
        // A retention pass ensures the telemetry documents, which puts the ReceivedAt indexes in place even on an
        // install upgraded from before them.
        await RetentionRunner.RunOnceAsync(_conn, _store, Policy, Now);

        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();

        // Marten's computed index over ReceivedAt, the one the statements below must reach (not the observer's own
        // (project, received) indexes, TOBS-188 and TOBS-201, which lead with the project).
        string index;
        await using (var idx = new NpgsqlCommand(
            "SELECT indexname FROM pg_indexes WHERE schemaname = 'observer' AND tablename = @t " +
            "AND indexdef LIKE '%mt_immutable_timestamptz%' AND indexdef LIKE '%ReceivedAt%' AND indexdef NOT LIKE '%ProjectId%'", conn))
        {
            idx.Parameters.AddWithValue("t", table);
            index = Assert.IsType<string>(await idx.ExecuteScalarAsync());
        }

        // With sequential scans priced out, the planner reads both statements off that index, which it can only do
        // when the statement's expression is exactly the indexed one.
        await using (var off = new NpgsqlCommand("SET enable_seqscan = off", conn))
            await off.ExecuteNonQueryAsync();
        Assert.Contains(index, await PlanAsync(conn, TelemetryRetention.PruneSql(table), Now));
        Assert.Contains(index, await PlanAsync(conn,
            $"SELECT min({TelemetryRetention.ReceivedAtExpr}) FROM observer.{table}", null));
    }

    private static async Task<string> PlanAsync(NpgsqlConnection conn, string sql, DateTimeOffset? cutoff)
    {
        await using var cmd = new NpgsqlCommand("EXPLAIN " + sql, conn);
        if (cutoff is { } c)
            cmd.Parameters.AddWithValue("cutoff", c.ToUniversalTime());
        var lines = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            lines.Add(r.GetString(0));
        return string.Join("\n", lines);
    }
}
