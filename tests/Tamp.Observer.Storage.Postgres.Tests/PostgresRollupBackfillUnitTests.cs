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

    // TOBS-170: an evaluator from before TOBS-156 counted a skewed event at its own time (bucket 60 here); today it
    // charts at its received time (bucket 600).
    private static RollupDelta OneSkewedEvent(long bucket) => Delta(
        [new SignalRollupRow(P, S, "span", bucket, 1, 1, 0, H(0, 1), H(0, 0, 1))],
        [new OperationRollupRow(P, S, "GET /a", bucket, 1, 1, H(0, 1))],
        [new IssueRollupRow(P, S, "fp", bucket, 1)]);

    private static OwnTimeLiveRows.Move[] Moves(long own, RollupDelta charted) => [new(own, charted)];

    private static RollupDelta Reconcile(OwnTimeLiveRows rows, RollupDelta liveAtOwn, RollupDelta chartedAtOwn, RollupDelta fold, RollupDelta live, RollupDelta skewed)
    {
        var moves = Moves(60, skewed);
        rows.Learn(rows.Unknown(moves), liveAtOwn, chartedAtOwn);
        return RollupResidual.Subtract(fold, rows.Apply(live, moves).Live);
    }

    [Fact]
    public void A_skewed_event_counted_at_its_own_time_is_not_written_where_it_charts()
    {
        var charted = OneSkewedEvent(600);
        var r = Reconcile(new OwnTimeLiveRows(), liveAtOwn: OneSkewedEvent(60), chartedAtOwn: Delta(), fold: charted, live: Delta(), skewed: charted);

        Assert.Empty(r.Signals);
        Assert.Empty(r.Operations);
        Assert.Empty(r.Issues);
        // Without the move, the reconcile writes it a second time.
        Assert.Single(RollupResidual.Subtract(charted, Delta()).Signals);
    }

    [Fact]
    public void A_skewed_event_with_no_live_count_at_its_own_time_is_written_where_it_charts()
    {
        var charted = OneSkewedEvent(600);
        var r = Reconcile(new OwnTimeLiveRows(), liveAtOwn: Delta(), chartedAtOwn: Delta(), fold: charted, live: Delta(), skewed: charted);

        Assert.Equal(charted.Signals, r.Signals);
        Assert.Equal(charted.Operations, r.Operations);
        Assert.Equal(charted.Issues, r.Issues);
    }

    [Fact]
    public void Only_live_counts_the_own_time_bucket_cannot_explain_are_moved()
    {
        // The live row at the own-time bucket holds two events, and two events are charted there today: nothing it
        // holds can be the skewed event's, so the skewed event is written where it charts.
        var two = Delta([new SignalRollupRow(P, S, "span", 60, 2, 0, 0, H(2), H(2))]);
        var charted = Delta([new SignalRollupRow(P, S, "span", 600, 1, 0, 0, H(1), H(1))]);
        var r = Reconcile(new OwnTimeLiveRows(), liveAtOwn: two, chartedAtOwn: two, fold: charted, live: Delta(), skewed: charted);
        Assert.Equal(charted.Signals, r.Signals);

        // Three live and two charted there: one is the skewed event's, and of two skewed events only one moves.
        var three = Delta([new SignalRollupRow(P, S, "span", 60, 3, 0, 0, H(3), H(3))]);
        var both = Delta([new SignalRollupRow(P, S, "span", 600, 2, 0, 0, H(2), H(2))]);
        var left = Reconcile(new OwnTimeLiveRows(), liveAtOwn: three, chartedAtOwn: two, fold: both, live: Delta(), skewed: both);
        var sig = Assert.Single(left.Signals);
        Assert.Equal(1, sig.EventCount);
        Assert.Equal(H(1), sig.LatHist);
        Assert.Equal(H(1), sig.FreshHist);
    }

    [Fact]
    public void A_live_count_moves_once_however_many_days_ask_for_it()
    {
        var rows = new OwnTimeLiveRows();
        var charted = OneSkewedEvent(600);
        Assert.Empty(Reconcile(rows, OneSkewedEvent(60), Delta(), charted, Delta(), charted).Signals);

        // A second day with another event owning the same bucket finds the excess spent, and it is learned once.
        var later = OneSkewedEvent(87_000);
        Assert.Empty(rows.Unknown(Moves(60, later)));
        Assert.Equal(later.Signals, RollupResidual.Subtract(later, rows.Apply(Delta(), Moves(60, later)).Live).Signals);
    }

    [Fact]
    public void A_move_adds_to_the_live_row_already_at_the_chart_time_key()
    {
        var rows = new OwnTimeLiveRows();
        var skewed = Delta([new SignalRollupRow(P, S, "span", 600, 1, 0, 0, H(1), H(0, 1))]);
        var moves = Moves(60, skewed);
        rows.Learn(rows.Unknown(moves), Delta([new SignalRollupRow(P, S, "span", 60, 1, 0, 0, H(1), H(0, 1))]), Delta());
        var live = Delta([new SignalRollupRow(P, S, "span", 600, 4, 1, 512, H(4), H(4), LatMaxNano: 9)]);

        var sig = Assert.Single(rows.Apply(live, moves).Live.Signals);
        Assert.Equal((5L, 1L, 512L, 9L), (sig.EventCount, sig.ErrorCount, sig.Bytes, sig.LatMaxNano));
        Assert.Equal(H(5), sig.LatHist);
        Assert.Equal(H(4, 1), sig.FreshHist);
    }

    [Fact]
    public void The_twin_restates_the_maximum_and_sessions_only_of_events_the_live_rollup_does_not_hold()
    {
        // Two skewed events chart at bucket 600 from two own-time buckets: the one owning 60 is held by a live row
        // there (an old evaluator counted it), the one owning 120 is not. Its maximum and session are the twin's; the
        // other's stay with the live row at 60.
        SignalRollupRow Sig(long bucket, long max) => new(P, S, "span", bucket, 1, 0, 0, H(1), H(1), LatMaxNano: max);
        RollupDelta Skewed(long max, string session) => Delta([Sig(600, max)], issues: [new(P, S, "fp", 600, 1)],
            sessions: [new(P, S, "fp", session, 600 + max)]);
        var held = Skewed(900, "s-held");
        var stored = Skewed(300, "s-new");
        OwnTimeLiveRows.Move[] moves = [new(60, held), new(120, stored)];
        var rows = new OwnTimeLiveRows();
        rows.Learn(rows.Unknown(moves), Delta([Sig(60, 900)], issues: [new(P, S, "fp", 60, 1)]), Delta());

        var folded = OwnTimeLiveRows.Sum([Delta(), held, stored]);
        Assert.Equal((2L, 900L), (Assert.Single(folded.Signals).EventCount, folded.Signals[0].LatMaxNano));
        Assert.Equal(2, folded.Sessions.Count);

        var (live, covered) = rows.Apply(Delta(), moves);
        var r = OwnTimeLiveRows.Uncounted(RollupResidual.Subtract(folded, live), Delta(), moves, covered);

        var sig = Assert.Single(r.Signals);
        Assert.Equal((1L, 300L), (sig.EventCount, sig.LatMaxNano));
        Assert.Equal(1, Assert.Single(r.Issues).Count);
        Assert.Equal("s-new", Assert.Single(r.Sessions).SessionId);
    }

    [Fact]
    public void Sum_adds_counts_and_cells_and_keeps_the_larger_maximum_and_sighting()
    {
        var a = Delta([new SignalRollupRow(P, S, "span", 60, 1, 1, 5, H(1), H(0, 1), LatMaxNano: 7)],
            [new OperationRollupRow(P, S, "op", 60, 1, 0, H(1), 7)], [new IssueRollupRow(P, S, "fp", 60, 1)],
            [new IssueSessionRow(P, S, "fp", "s", 10)]);
        var b = Delta([new SignalRollupRow(P, S, "span", 60, 2, 0, 0, H(0, 2), H(2), LatMaxNano: 3)],
            [new OperationRollupRow(P, S, "op", 60, 2, 1, H(0, 2), 9)], [new IssueRollupRow(P, S, "fp", 60, 2)],
            [new IssueSessionRow(P, S, "fp", "s", 4)]);

        var sum = OwnTimeLiveRows.Sum([a, b]);

        var sig = Assert.Single(sum.Signals);
        Assert.Equal((3L, 1L, 5L, 7L), (sig.EventCount, sig.ErrorCount, sig.Bytes, sig.LatMaxNano));
        Assert.Equal(H(1, 2), sig.LatHist);
        Assert.Equal(H(2, 1), sig.FreshHist);
        var op = Assert.Single(sum.Operations);
        Assert.Equal((3L, 1L, 9L), (op.Count, op.ErrorCount, op.LatMaxNano));
        Assert.Equal(3, Assert.Single(sum.Issues).Count);
        Assert.Equal(10, Assert.Single(sum.Sessions).LastSeenNano);
    }

    [Fact]
    public void Own_time_buckets_are_read_in_runs_of_consecutive_buckets()
    {
        const long b = 60_000_000_000L;
        Assert.Equal([(0L, 3 * b), (5 * b, 6 * b), (9 * b, 11 * b)],
            PostgresRollupBackfill.Runs([10 * b, b, 0, 5 * b, 2 * b, b, 9 * b]).ToArray());
        Assert.Empty(PostgresRollupBackfill.Runs([]));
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

    // TOBS-161: the rollup's Environment and Version dimensions.

    [Fact]
    public void The_rollup_scope_narrows_by_environment_and_version_only_when_given()
    {
        Assert.Equal("", MartenObservabilityStore.DimensionScope(null, null));
        Assert.Equal(" AND environment_id = @env", MartenObservabilityStore.DimensionScope(Guid.NewGuid(), null));
        Assert.Equal(" AND environment_id = @env AND version_id = @ver", MartenObservabilityStore.DimensionScope(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public void Every_rollup_key_ends_with_the_environment_and_version()
    {
        foreach (var table in RollupSchema.RollupTables.SelectMany(t => new[] { t, RollupSchema.Backfill(t) }))
        {
            var key = RollupSchema.KeyColumns(table);
            Assert.Equal(["environment_id", "version_id"], key.TakeLast(2));
            Assert.Equal(6, key.Count);
        }
        Assert.Contains("ON CONFLICT (project_id, service_id, signal, bucket_start, environment_id, version_id)", RollupSchema.UpsertSignalSql);
        Assert.Contains("ON CONFLICT (project_id, service_id, fingerprint, session_id, environment_id, version_id)", RollupSchema.UpsertSessionSql);
    }

    private static readonly Guid E1 = Guid.NewGuid();
    private static readonly Guid E2 = Guid.NewGuid();
    private static readonly Guid V = Guid.NewGuid();

    private static SignalRollupRow Sig(long count, Guid env, long bucket = 60) =>
        new(P, S, "span", bucket, count, 0, 0, H(count), H(count), EnvironmentId: env, VersionId: env == Guid.Empty ? Guid.Empty : V);

    private static IssueRollupRow Iss(long count, Guid env) => new(P, S, "fp", 60, count, env, env == Guid.Empty ? Guid.Empty : V);

    [Fact]
    public void Coarse_sums_the_rows_of_every_environment_and_version_of_a_key()
    {
        var coarse = RollupKeySplit.Coarse(Delta([Sig(2, E1), Sig(3, E2), Sig(4, E1, bucket: 120)], issues: [Iss(1, E1), Iss(5, E2)]));

        Assert.Equal([(60L, 5L), (120L, 4L)], coarse.Signals.OrderBy(r => r.BucketStart).Select(r => (r.BucketStart, r.EventCount)));
        Assert.All(coarse.Signals, r => Assert.Equal((Guid.Empty, Guid.Empty), (r.EnvironmentId, r.VersionId)));
        Assert.Equal(H(5), coarse.Signals.Single(r => r.BucketStart == 60).LatHist);
        Assert.Equal(6, Assert.Single(coarse.Issues).Count);
    }

    [Fact]
    public void A_residual_goes_back_to_the_keys_their_own_live_rows_do_not_hold()
    {
        // Live rows written with the dimensions: E1 fully counted, E2 not at all. The residual is exactly E2's.
        var fold = Delta([Sig(2, E1), Sig(3, E2)], issues: [Iss(2, E1), Iss(3, E2)]);
        var live = Delta([Sig(2, E1)], issues: [Iss(2, E1)]);
        var residual = RollupResidual.Subtract(RollupKeySplit.Coarse(fold), RollupKeySplit.Coarse(live));

        var split = RollupKeySplit.Split(residual, fold, live);

        var sig = Assert.Single(split.Signals);
        Assert.Equal((E2, V, 3L, 0L), (sig.EnvironmentId, sig.VersionId, sig.EventCount, sig.Bytes));
        Assert.Equal(H(3), sig.LatHist);
        Assert.Equal((E2, 3L), (Assert.Single(split.Issues).EnvironmentId, split.Issues[0].Count));
    }

    [Fact]
    public void Live_rows_from_before_the_dimensions_count_their_events_once_whatever_environment_they_had()
    {
        // An evaluator from before TOBS-161 counted 4 of the bucket's events under the unknown Environment. The fold
        // holds those 4 and 3 more no live row saw: only 3 are restated, under the fold's own keys, never beyond them.
        var fold = Delta([Sig(4, E1), Sig(3, E2)], issues: [Iss(4, E1), Iss(3, E2)]);
        var live = Delta([Sig(4, Guid.Empty)], issues: [Iss(4, Guid.Empty)]);
        var residual = RollupResidual.Subtract(RollupKeySplit.Coarse(fold), RollupKeySplit.Coarse(live));

        var split = RollupKeySplit.Split(residual, fold, live);

        Assert.Equal(3, split.Signals.Sum(r => r.EventCount));
        Assert.Equal(3, split.Issues.Sum(r => r.Count));
        Assert.All(split.Signals, r => Assert.InRange(r.EventCount, 0, r.EnvironmentId == E1 ? 4 : 3));
        Assert.Equal(H(3), Sum(split.Signals.Select(r => r.LatHist)));

        // A bucket the old rows fully counted restates nothing.
        var counted = Delta([Sig(7, Guid.Empty)]);
        Assert.Empty(RollupKeySplit.Split(
            RollupResidual.Subtract(RollupKeySplit.Coarse(fold), RollupKeySplit.Coarse(counted)), fold, counted).Signals);
    }

    [Fact]
    public void A_split_keeps_the_folds_sessions_and_each_keys_maximum()
    {
        var session = new IssueSessionRow(P, S, "fp", "s-1", 99, E2, V);
        var fold = Delta([Sig(1, E1) with { LatMaxNano = 7 }, Sig(1, E2) with { LatMaxNano = 9 }], sessions: [session]);

        var split = RollupKeySplit.Split(RollupKeySplit.Coarse(fold), fold, Delta());

        Assert.Equal([(E1, 7L), (E2, 9L)], split.Signals.OrderBy(r => r.LatMaxNano).Select(r => (r.EnvironmentId, r.LatMaxNano)));
        Assert.Equal([session], split.Sessions);
    }

    private static long[] Sum(IEnumerable<long[]> hists)
    {
        var total = new long[32];
        foreach (var h in hists)
            for (var i = 0; i < h.Length; i++)
                total[i] += h[i];
        return total;
    }
}
