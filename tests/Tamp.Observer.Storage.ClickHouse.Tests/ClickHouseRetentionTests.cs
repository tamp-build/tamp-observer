using ClickHouse.Client.ADO;
using Tamp.Observer.Storage.Abstractions;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// Raw telemetry retention on the ClickHouse tier keys on when the collector received a row, never on the agent's
/// clock (TOBS-137, ADR 0008: agent clocks are untrusted), the same rule the Postgres prune follows. The TTL is native
/// MergeTree TTL on <c>received_at</c>; these force the merge that applies it.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ClickHouseRetentionTests(ClickHouseFixture fx)
{
    private static readonly string[] TelemetryTables = [ClickHouseSchema.SpansTable, ClickHouseSchema.LogsTable];

    private static long Nano(DateTimeOffset t) => t.ToUnixTimeMilliseconds() * 1_000_000L;

    [Fact]
    public async Task The_telemetry_ttl_is_on_received_time()
    {
        var conn = await CreateDatabaseAsync($"ttlrecv_{Guid.NewGuid():N}");
        await ClickHouseSchema.EnsureAsync(conn, retentionDays: 30);

        foreach (var table in TelemetryTables)
        {
            var ttl = (string)(await ScalarAsync(conn,
                $"SELECT engine_full FROM system.tables WHERE database = currentDatabase() AND name = '{table}'"))!;
            var clause = ttl[ttl.IndexOf("TTL", StringComparison.Ordinal)..];
            Assert.Contains("received_at", clause);
            Assert.DoesNotContain("unix_nano", clause);
        }
    }

    [Fact]
    public async Task A_slow_agent_clock_does_not_get_fresh_telemetry_expired()
    {
        var conn = await CreateDatabaseAsync($"skew_{Guid.NewGuid():N}");
        await ClickHouseSchema.EnsureAsync(conn, retentionDays: 30);
        var sink = new ClickHouseEventSink(conn);
        var now = DateTimeOffset.UtcNow;
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();

        // (receipt, agent clock, received): a year-slow agent received an hour ago is fresh; an honest agent and a
        // year-fast agent both received 40 days ago are past the 30-day window whatever their own clocks say.
        var cases = new[]
        {
            ("slow-clock", now.AddYears(-1), now.AddHours(-1)),
            ("expired", now.AddDays(-40), now.AddDays(-40)),
            ("fast-clock", now.AddYears(1), now.AddDays(-40)),
        };
        foreach (var (receipt, agentTime, received) in cases)
        {
            var span = Span(project, service, version, receipt, "op", Nano(agentTime), 5, 0);
            span.ReceiptId = receipt;
            span.ReceivedAt = received;
            var log = Log(project, service, version, receipt, "b", Nano(agentTime));
            log.ReceiptId = receipt;
            log.ReceivedAt = received;
            await sink.WriteAsync(new AdmittedBatch([], [], [], [span], [log], []));
        }

        // TTL is applied at merge time; force it.
        foreach (var table in TelemetryTables)
            await ExecAsync(conn, $"OPTIMIZE TABLE {table} FINAL");

        foreach (var table in TelemetryTables)
            Assert.Equal("slow-clock", (string)(await ScalarAsync(conn, $"SELECT arrayStringConcat(groupArray(receipt_id), ',') FROM {table}"))!);
    }

    private async Task<string> CreateDatabaseAsync(string name)
    {
        await ExecAsync(fx.ConnectionString, $"CREATE DATABASE {name}");
        return new ClickHouseConnectionStringBuilder(fx.ConnectionString) { Database = name }.ConnectionString;
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task ExecAsync(string connectionString, string sql)
    {
        await using var conn = new ClickHouseConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }
}
