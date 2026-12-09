using ClickHouse.Client.ADO;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>Pure token derivation (TOBS-85); runs in the unit lane.</summary>
public sealed class ClickHouseDedupTokenTests
{
    [Fact]
    public void Tokens_are_stable_per_batch_and_distinct_per_table_and_block()
    {
        Assert.Equal(ClickHouseEventSink.DedupToken("b1", "t", 0), ClickHouseEventSink.DedupToken("b1", "t", 0));
        var tokens = new[]
        {
            ClickHouseEventSink.DedupToken("b1", "t", 0),
            ClickHouseEventSink.DedupToken("b1", "t", 1),
            ClickHouseEventSink.DedupToken("b1", "u", 0),
            ClickHouseEventSink.DedupToken("b2", "t", 0),
        };
        Assert.Equal(tokens.Length, tokens.Distinct().Count());
    }
}

/// <summary>
/// A spool retry of a batch that partly landed must not duplicate what already did (TOBS-85): each insert carries a
/// deterministic insert_deduplication_token derived from the batch id, table and block.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class ClickHouseDedupTests(ClickHouseFixture fx)
{
    private static readonly long Bucket = 60_000_000_000L;
    private static readonly long Recent = ClickHouseRollupTests.RecentBucket() - 30 * Bucket;

    private static AdmittedBatch Batch(Guid p, Guid svc, Guid ver, string? batchId, bool withRollup, bool withLog)
    {
        var rollup = withRollup
            ? new RollupDelta(
                [new SignalRollupRow(p, svc, "span", Recent, 1, 0, 10, LatencyHistogram.Empty(), LatencyHistogram.Empty())],
                [], [new IssueRollupRow(p, svc, "fp", Recent, 1)], [])
            : null;
        return new AdmittedBatch(
            [], [], [], [Rows.Span(p, svc, ver, "trace", "op", 1000, 5, 0)],
            withLog ? [Rows.Log(p, svc, ver, "trace", "hello")] : [], [], rollup, BatchId: batchId);
    }

    private async Task<long> Count(string table, Guid project)
    {
        await using var conn = new ClickHouseConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT count() FROM {table} WHERE project_id = '{project}'";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private async Task<long> IssueRollupCount(Guid project)
    {
        await using var conn = new ClickHouseConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT sum(count) FROM {ClickHouseRollupSchema.IssueTable} WHERE project_id = '{project}'";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Retrying_a_whole_batch_does_not_duplicate_it()
    {
        var p = Guid.NewGuid();
        var batch = Batch(p, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid().ToString("N"), withRollup: true, withLog: true);

        await fx.Sink.WriteAsync(batch);
        await fx.Sink.WriteAsync(batch);

        Assert.Equal(1, await Count(ClickHouseSchema.SpansTable, p));
        Assert.Equal(1, await Count(ClickHouseSchema.LogsTable, p));
        Assert.Equal(1, await IssueRollupCount(p));
        Assert.Equal(1, await Count(ClickHouseRollupSchema.SignalTable, p));
    }

    [Fact]
    public async Task Retrying_after_a_partial_write_adds_only_what_is_missing()
    {
        var p = Guid.NewGuid();
        var svc = Guid.NewGuid();
        var ver = Guid.NewGuid();
        var id = Guid.NewGuid().ToString("N");

        // The first attempt landed only the spans, then failed.
        await fx.Sink.WriteAsync(Batch(p, svc, ver, id, withRollup: false, withLog: false));
        // The spool retry sends the whole batch under the same id.
        await fx.Sink.WriteAsync(Batch(p, svc, ver, id, withRollup: true, withLog: true));

        Assert.Equal(1, await Count(ClickHouseSchema.SpansTable, p));
        Assert.Equal(1, await Count(ClickHouseSchema.LogsTable, p));
        Assert.Equal(1, await IssueRollupCount(p));
    }

    [Fact]
    public async Task Distinct_batches_and_batches_without_an_id_are_not_deduplicated()
    {
        var p = Guid.NewGuid();
        var svc = Guid.NewGuid();
        var ver = Guid.NewGuid();

        await fx.Sink.WriteAsync(Batch(p, svc, ver, "id-a", withRollup: false, withLog: false));
        await fx.Sink.WriteAsync(Batch(p, svc, ver, "id-b", withRollup: false, withLog: false));
        await fx.Sink.WriteAsync(Batch(p, svc, ver, null, withRollup: false, withLog: false));

        Assert.Equal(3, await Count(ClickHouseSchema.SpansTable, p));
    }
}
