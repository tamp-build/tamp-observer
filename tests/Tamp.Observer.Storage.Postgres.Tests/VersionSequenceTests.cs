using Marten;
using Microsoft.Extensions.Logging;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// The per-Service version sequence (ADR 0008, TOBS-136) against a real Postgres: taken atomically from a counter, so
/// concurrent writers get distinct numbers in the order they asked; refused by the database if duplicated anyway; and
/// repaired in a database where evaluators running at once before the counter existed stored duplicates.
/// </summary>
[Trait("Category", "Integration")]
public sealed class VersionSequenceTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string Schema = ObserverStoreConfiguration.SchemaName;

    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        // A database of its own per test: the repair reads every version and Issue stored.
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task Concurrent_allocations_for_one_service_are_distinct_ordered_and_continue_above_stored_versions()
    {
        var service = Guid.NewGuid();
        var other = Guid.NewGuid();
        await StoreAsync(_store, Version(service, "1.0", 1), Version(service, "1.1", 2), Version(service, "1.2", 3), Version(other, "9", 7));

        // Eight writers released together, each taking ten numbers: a read-the-maximum-and-add-one allocation (the
        // duplicate-sequence bug) collides many times over at this contention. Each writer's pool is held to one
        // connection, which is all an allocation uses (the storage check closes its connection before the allocation
        // opens one), so the test opens at most eight at once: twelve writers on default pools opened enough, beside
        // the suite's other classes, to exhaust the Docker host's connection allowance (TOBS-158).
        const int writers = 8;
        const int each = 10;
        var bounded = TestPostgres.WithMaxPoolSize(_conn, 1);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = Enumerable.Range(0, writers).Select(_ => Task.Run(async () =>
        {
            // A store of its own per writer, as each evaluator process has.
            using var store = ObserverStore.For(bounded);
            var allocator = new VersionSequenceAllocator(store);
            var taken = new List<long>();
            await start.Task;
            for (var i = 0; i < each; i++)
                taken.Add(await allocator.NextAsync(service));
            return taken;
        })).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(runs);

        var all = results.SelectMany(r => r).ToList();
        Assert.Equal(writers * each, all.Distinct().Count());
        Assert.Equal(4, all.Min()); // continues above the highest stored sequence
        Assert.All(results, taken => Assert.Equal(taken.Order(), taken)); // each writer's numbers rise as it asks
        // Another Service has a counter of its own.
        Assert.Equal(8, await new VersionSequenceAllocator(_store).NextAsync(other));
    }

    [Fact]
    public async Task A_duplicate_sequence_for_a_service_is_refused_by_the_database()
    {
        var service = Guid.NewGuid();
        await StoreAsync(_store, Version(service, "1.0", 1));

        await using var s = _store.LightweightSession();
        s.Insert(Version(service, "2.0", 1));
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => s.SaveChangesAsync());
        Assert.Contains(Chain(ex), e => e is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pe
            && pe.ConstraintName == "uq_service_version_sequence");

        // The same sequence on another Service is fine.
        await StoreAsync(_store, Version(Guid.NewGuid(), "1.0", 1));
    }

    [Fact]
    public async Task Duplicates_are_renumbered_in_order_and_issues_alerts_and_the_counter_follow()
    {
        var t0 = DateTimeOffset.UtcNow.AddDays(-2);
        var s = Guid.NewGuid();
        var clean = Guid.NewGuid();

        // A database as two concurrent evaluators left it before the counter: the backstop index did not exist.
        await _store.Storage.Database.EnsureStorageExistsAsync(typeof(ServiceVersion));
        await ExecAsync($"DROP INDEX {Schema}.uq_service_version_sequence");
        var a = Version(s, "a", 1, t0);
        var b = Version(s, "b", 2, t0.AddMinutes(2));
        var c = Version(s, "c", 2, t0.AddMinutes(1)); // shares 2 with b, first seen earlier
        var d = Version(s, "d", 3, t0.AddMinutes(3));
        var e = Version(s, "e", 3, t0.AddMinutes(4));
        var f = Version(s, "f", 5, t0.AddMinutes(5)); // after a gap
        var c1 = Version(clean, "x", 1, t0);
        var c2 = Version(clean, "y", 2, t0);
        await StoreAsync(_store, a, b, c, d, e, f, c1, c2);

        var shared = NewIssue(s, first: 2, last: 3, affected: [2, 3, 5]);
        shared.Status = IssueStatus.Resolved;
        shared.ResolvedInVersionSequence = 2;
        var untouched = NewIssue(s, first: 1, last: 1, affected: [1]);
        var elsewhere = NewIssue(clean, first: 1, last: 2, affected: [1, 2]);
        await using (var w = _store.LightweightSession())
        {
            w.Insert(shared, untouched, elsewhere);
            await w.SaveChangesAsync();
        }
        var untouchedVersion = await VersionOfAsync(untouched.Id);

        await AlertHistorySchema.EnsureAsync(_conn);
        foreach (var (service, seq) in new[] { (s, 1L), (s, 3L), (s, 5L), (clean, 2L) })
            await ExecAsync($"INSERT INTO {Schema}.{AlertHistorySchema.Table} (fired_at, kind, service_id, version_sequence, title) "
                + $"VALUES (now(), 'new', '{service}', {seq}, 't')");

        // The Service already had a counter row (one evaluator had started allocating): it must not hand out 6 next.
        await using (var conn = new NpgsqlConnection(_conn))
        {
            await conn.OpenAsync();
            await VersionSequences.EnsureAsync(conn);
        }
        await ExecAsync($"INSERT INTO {Schema}.{VersionSequences.CounterTable} VALUES ('{s}', 5)");

        // A status change read the Issue before the repair.
        await using var human = _store.LightweightSession();
        var stale = await human.LoadAsync<Issue>(shared.Id);
        var staleVersion = human.VersionFor(stale!)!.Value;

        // The startup schema apply on a fresh store, as the API or the evaluator runs it: repair, then the backstop
        // index, then the counter.
        using (var boot = ObserverStore.For(_conn))
        {
            var repair = await ObserverSchema.ApplyAsync(boot, _conn);
            Assert.Equal(new SequenceRepair(Services: 1, Versions: 4, Issues: 1, Alerts: 2), repair);
        }

        // Ties broken by first seen, then each later sequence moved up past the extra versions below it.
        Assert.Equal(
            new Dictionary<string, long> { ["a"] = 1, ["c"] = 2, ["b"] = 3, ["d"] = 4, ["e"] = 5, ["f"] = 7 },
            await SequencesAsync(s));
        Assert.Equal(new Dictionary<string, long> { ["x"] = 1, ["y"] = 2 }, await SequencesAsync(clean));

        await using (var q = _store.QuerySession())
        {
            var repaired = (await q.LoadAsync<Issue>(shared.Id))!;
            Assert.Equal(2, repaired.FirstSeenVersionSequence);          // earliest of {c, b}
            Assert.Equal(5, repaired.LastSeenVersionSequence);           // latest of {d, e}
            Assert.Equal(3L, repaired.ResolvedInVersionSequence);        // latest of {c, b}
            Assert.Equal(new long[] { 2, 3, 4, 5, 7 }, repaired.AffectedVersionSequences);
            Assert.Equal(IssueStatus.Resolved, repaired.Status);
            Assert.Equal("boom", repaired.Title);

            var same = (await q.LoadAsync<Issue>(untouched.Id))!;
            Assert.Equal(new long[] { 1 }, same.AffectedVersionSequences);
            var other = (await q.LoadAsync<Issue>(elsewhere.Id))!;
            Assert.Equal(new long[] { 1, 2 }, other.AffectedVersionSequences);
        }
        Assert.Equal(untouchedVersion, await VersionOfAsync(untouched.Id)); // not rewritten

        Assert.Equal(new[] { (s, 1L), (s, 4L), (s, 7L), (clean, 2L) }.Order(), (await AlertSequencesAsync()).Order());

        // The stale status change is refused rather than writing the old sequences back.
        stale!.ApplyStatus(IssueStatus.Ignored);
        human.UpdateExpectedVersion(stale, staleVersion);
        await Assert.ThrowsAnyAsync<Exception>(() => human.SaveChangesAsync());

        // The backstop index exists now, the counter continues above the new highest, and a second boot is a no-op.
        Assert.True(await IndexExistsAsync("uq_service_version_sequence"));
        Assert.Equal(8, await new VersionSequenceAllocator(_store).NextAsync(s));
        using (var again = ObserverStore.For(_conn))
            Assert.Equal(SequenceRepair.None, await ObserverSchema.ApplyAsync(again, _conn));
    }

    [Fact]
    public async Task A_repair_is_logged_by_every_process_that_applies_the_schema()
    {
        // TOBS-157: the hosts and the admin one-shots all apply the schema through ApplyAndLogAsync, so whichever
        // starts first after an upgrade and does the repair says so; a start with nothing to repair warns of nothing.
        await _store.Storage.Database.EnsureStorageExistsAsync(typeof(ServiceVersion));
        await ExecAsync($"DROP INDEX {Schema}.uq_service_version_sequence");
        var s = Guid.NewGuid();
        await StoreAsync(_store, Version(s, "a", 1), Version(s, "b", 1, DateTimeOffset.UtcNow.AddMinutes(1)));

        var log = new CapturingLogger();
        using (var boot = ObserverStore.For(_conn))
            Assert.Equal(1, (await ObserverSchemaStartup.ApplyAndLogAsync(boot, _conn, log)).Versions);
        var warning = Assert.Single(log.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains("renumbered 1 version(s) of 1 service(s)", warning.Message);

        var again = new CapturingLogger();
        using (var restarted = ObserverStore.For(_conn))
            Assert.Equal(SequenceRepair.None, await ObserverSchemaStartup.ApplyAndLogAsync(restarted, _conn, again));
        Assert.DoesNotContain(again.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Contains(again.Entries, e => e.Message.StartsWith("Database schema applied", StringComparison.Ordinal));
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task The_schema_apply_on_an_empty_database_creates_the_index_and_the_counter()
    {
        Assert.Equal(SequenceRepair.None, await ObserverSchema.ApplyAsync(_store, _conn));
        Assert.True(await IndexExistsAsync("uq_service_version_sequence"));
        Assert.Equal(1, await new VersionSequenceAllocator(_store).NextAsync(Guid.NewGuid()));
    }

    private static ServiceVersion Version(Guid service, string version, long sequence, DateTimeOffset? firstSeen = null) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = Guid.Empty,
        ServiceId = service,
        VersionString = version,
        Sequence = sequence,
        FirstSeenAtUtc = firstSeen ?? DateTimeOffset.UtcNow,
    };

    private static Issue NewIssue(Guid service, long first, long last, List<long> affected) => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = Guid.NewGuid(),
        ServiceId = service,
        Fingerprint = Guid.NewGuid().ToString("N"),
        Title = "boom",
        Count = 1,
        FirstSeenAtUtc = DateTimeOffset.UtcNow,
        LastSeenAtUtc = DateTimeOffset.UtcNow,
        FirstSeenVersionSequence = first,
        LastSeenVersionSequence = last,
        AffectedVersionSequences = affected,
    };

    private static async Task StoreAsync(IDocumentStore store, params ServiceVersion[] versions)
    {
        await using var s = store.LightweightSession();
        s.Insert(versions);
        await s.SaveChangesAsync();
    }

    private async Task<Dictionary<string, long>> SequencesAsync(Guid service)
    {
        await using var q = _store.QuerySession();
        return (await q.Query<ServiceVersion>().Where(v => v.ServiceId == service).ToListAsync())
            .ToDictionary(v => v.VersionString, v => v.Sequence);
    }

    private async Task<Guid> VersionOfAsync(Guid issueId)
    {
        await using var s = _store.LightweightSession();
        var issue = await s.LoadAsync<Issue>(issueId);
        return s.VersionFor(issue!)!.Value;
    }

    private async Task<List<(Guid, long)>> AlertSequencesAsync()
    {
        var rows = new List<(Guid, long)>();
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"SELECT service_id, version_sequence FROM {Schema}.{AlertHistorySchema.Table}", conn);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            rows.Add((r.GetGuid(0), r.GetInt64(1)));
        return rows;
    }

    private async Task<bool> IndexExistsAsync(string name)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM pg_indexes WHERE schemaname = @s AND indexname = @i", conn);
        cmd.Parameters.AddWithValue("s", Schema);
        cmd.Parameters.AddWithValue("i", name);
        return (long)(await cmd.ExecuteScalarAsync())! == 1;
    }

    private async Task ExecAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(_conn);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static IEnumerable<Exception> Chain(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            yield return ex;
    }
}
