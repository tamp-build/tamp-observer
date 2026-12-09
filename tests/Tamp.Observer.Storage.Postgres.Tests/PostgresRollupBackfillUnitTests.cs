using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>The pure parts of the Postgres rollup backfill (TOBS-74): reconciling a fold against the live rollup,
/// the retention and day bounds, and the SQL shapes the twins add to the schema and the reads.</summary>
public sealed class PostgresRollupBackfillUnitTests
{
    private static readonly Guid P = Guid.NewGuid();
    private static readonly Guid S = Guid.NewGuid();

    private static long[] H(params long[] cells)
    {
        var h = new long[32];
        cells.CopyTo(h, 0);
        return h;
    }

    private static RollupDelta Delta(
        SignalRollupRow[]? signals = null, OperationRollupRow[]? ops = null,
        IssueRollupRow[]? issues = null, IssueSessionRow[]? sessions = null) =>
        new(signals ?? [], ops ?? [], issues ?? [], sessions ?? []);

    [Fact]
    public void Residual_is_what_the_fold_holds_beyond_the_live_rollup()
    {
        var fold = Delta(
            [new SignalRollupRow(P, S, "span", 60, 5, 2, 0, H(3, 2), H(0, 5))],
            [new OperationRollupRow(P, S, "GET /a", 60, 5, 2, H(3, 2))],
            [new IssueRollupRow(P, S, "fp", 60, 2)]);
        var live = Delta(
            [new SignalRollupRow(P, S, "span", 60, 3, 1, 900, H(2, 1), H(0, 3))],
            [new OperationRollupRow(P, S, "GET /a", 60, 3, 1, H(2, 1))],
            [new IssueRollupRow(P, S, "fp", 60, 1)]);

        var r = RollupResidual.Subtract(fold, live);

        var sig = Assert.Single(r.Signals);
        Assert.Equal((2L, 1L, 0L), (sig.EventCount, sig.ErrorCount, sig.Bytes)); // bytes only admission can measure
        Assert.Equal(H(1, 1), sig.LatHist);
        Assert.Equal(H(0, 2), sig.FreshHist);
        var op = Assert.Single(r.Operations);
        Assert.Equal((2L, 1L), (op.Count, op.ErrorCount));
        Assert.Equal(H(1, 1), op.LatHist);
        Assert.Equal(1, Assert.Single(r.Issues).Count);
    }

    [Fact]
    public void Keys_the_live_rollup_never_saw_pass_through_whole()
    {
        var signal = new SignalRollupRow(P, S, "log", 120, 4, 0, 0, H(), H(0, 4));
        var op = new OperationRollupRow(P, S, "db.query", 120, 1, 0, H(1));
        var issue = new IssueRollupRow(P, S, "fp", 120, 3);
        var live = Delta(
            [new SignalRollupRow(P, S, "span", 120, 9, 0, 0, H(9), H(9))],   // another signal
            [new OperationRollupRow(P, S, "GET /a", 120, 9, 0, H(9))],       // another operation
            [new IssueRollupRow(P, S, "fp", 60, 9)]);                        // another bucket

        var r = RollupResidual.Subtract(Delta([signal], [op], [issue]), live);

        Assert.Same(signal, Assert.Single(r.Signals));
        Assert.Same(op, Assert.Single(r.Operations));
        Assert.Same(issue, Assert.Single(r.Issues));
    }

    [Fact]
    public void A_bucket_the_live_rollup_fully_counted_writes_nothing()
    {
        var fold = Delta(
            [new SignalRollupRow(P, S, "span", 60, 2, 1, 0, H(1, 1), H(2))],
            [new OperationRollupRow(P, S, "op", 60, 2, 1, H(1, 1))],
            [new IssueRollupRow(P, S, "fp", 60, 1)]);
        var live = Delta(
            [new SignalRollupRow(P, S, "span", 60, 2, 1, 4096, H(1, 1), H(2))],
            [new OperationRollupRow(P, S, "op", 60, 2, 1, H(1, 1))],
            [new IssueRollupRow(P, S, "fp", 60, 1)]);

        var r = RollupResidual.Subtract(fold, live);

        Assert.Empty(r.Signals);
        Assert.Empty(r.Operations);
        Assert.Empty(r.Issues);
    }

    [Fact]
    public void A_live_rollup_ahead_of_the_stored_events_floors_at_zero()
    {
        // Raw telemetry is pruned before the rollup: the live rollup can hold more than the events still stored.
        var fold = Delta(
            [new SignalRollupRow(P, S, "span", 60, 1, 0, 0, H(0, 1), H(1))],
            [new OperationRollupRow(P, S, "op", 60, 1, 1, H(0, 1))],
            [new IssueRollupRow(P, S, "fp", 60, 1)]);
        var live = Delta(
            [new SignalRollupRow(P, S, "span", 60, 5, 0, 0, H(5), H(5))],
            [new OperationRollupRow(P, S, "op", 60, 5, 0, H(5))],
            [new IssueRollupRow(P, S, "fp", 60, 5)]);

        var r = RollupResidual.Subtract(fold, live);

        // Only the cells the live rollup lacks survive, never negative.
        var sig = Assert.Single(r.Signals);
        Assert.Equal((0L, 0L), (sig.EventCount, sig.ErrorCount));
        Assert.Equal(H(0, 1), sig.LatHist);
        Assert.Equal(H(), sig.FreshHist);
        var op = Assert.Single(r.Operations);
        Assert.Equal((0L, 1L), (op.Count, op.ErrorCount));
        Assert.Empty(r.Issues);
    }

    [Fact]
    public void A_shorter_live_histogram_reads_its_missing_cells_as_zero()
    {
        var fold = Delta(ops: [new OperationRollupRow(P, S, "op", 60, 2, 0, H(1, 0, 0, 1))]);
        var live = Delta(ops: [new OperationRollupRow(P, S, "op", 60, 1, 0, [1])]);

        Assert.Equal(H(0, 0, 0, 1), Assert.Single(RollupResidual.Subtract(fold, live).Operations).LatHist);
    }

    [Fact]
    public void Sessions_pass_through_unchanged()
    {
        IssueSessionRow[] sessions = [new(P, S, "fp", "s-1", 10), new(P, S, "fp", "s-2", 20)];
        var live = Delta(sessions: [new(P, S, "fp", "s-1", 99)]);

        Assert.Equal(sessions, RollupResidual.Subtract(Delta(sessions: sessions), live).Sessions);
    }

    [Theory]
    [InlineData(125, 60, 120)]
    [InlineData(120, 60, 120)]
    [InlineData(-5, 60, -60)] // floors toward negative infinity, not toward zero
    public void Floor_rounds_down_to_a_whole_step(long value, long step, long expected) =>
        Assert.Equal(expected, PostgresRollupBackfill.Floor(value, step));

    [Fact]
    public void Cutoff_is_the_retention_window_floored_to_a_whole_bucket()
    {
        const long day = 86_400_000_000_000L;
        const long bucket = 60_000_000_000L;
        var now = 100 * day + 7 * bucket + 123;
        Assert.Equal(70 * day + 7 * bucket, PostgresRollupBackfill.Cutoff(30, now));
        Assert.Equal(PostgresRollupBackfill.Cutoff(PostgresRollupBackfill.DefaultRetentionDays, now), PostgresRollupBackfill.Cutoff(0, now));
        Assert.Equal(PostgresRollupBackfill.Cutoff(PostgresRollupBackfill.DefaultRetentionDays, now), PostgresRollupBackfill.Cutoff(-3, now));
        // The past clock-skew tolerance is allowed on top, as the rollup prune allows it (TOBS-156).
        Assert.Equal(69 * day + 7 * bucket, PostgresRollupBackfill.Cutoff(30, now, skewPastNano: day));
    }

    [Fact]
    public void A_day_range_is_clipped_below_at_the_cutoff()
    {
        const long day = 86_400_000_000_000L;
        Assert.Equal((5 * day, 6 * day), PostgresRollupBackfill.DayRange(5, 4 * day));
        Assert.Equal((5 * day + 42, 6 * day), PostgresRollupBackfill.DayRange(5, 5 * day + 42));
    }

    [Fact]
    public void Every_rollup_table_has_a_backfill_twin_that_is_pruned_with_it()
    {
        Assert.Equal("observer_rollup_signal_backfill", RollupSchema.Backfill(RollupSchema.SignalTable));
        Assert.Equal(8, RollupSchema.PruneSql.Length);
        foreach (var table in RollupSchema.RollupTables)
        {
            var column = table == RollupSchema.SessionTable ? "last_seen_nano" : "bucket_start";
            Assert.Contains($"DELETE FROM observer.{table} WHERE {column} < @cutoff", RollupSchema.PruneSql);
            Assert.Contains($"DELETE FROM observer.{RollupSchema.Backfill(table)} WHERE {column} < @cutoff", RollupSchema.PruneSql);
        }
    }

    [Fact]
    public void A_rollup_read_adds_the_twin_to_the_live_table()
    {
        Assert.Equal(
            "(SELECT a, b FROM observer.observer_rollup_issue WHERE x = 1 "
            + "UNION ALL SELECT a, b FROM observer.observer_rollup_issue_backfill WHERE x = 1)",
            RollupSchema.LiveAndBackfill(RollupSchema.IssueTable, "a, b", "x = 1"));
    }

    [Fact]
    public void The_rollup_scope_filters_by_service_only_when_asked()
    {
        Assert.Equal("project_id = @p AND bucket_start >= @s AND bucket_start < @e", MartenObservabilityStore.RollupScope(false));
        Assert.EndsWith(" AND service_id = @svc", MartenObservabilityStore.RollupScope(true));
    }
}
