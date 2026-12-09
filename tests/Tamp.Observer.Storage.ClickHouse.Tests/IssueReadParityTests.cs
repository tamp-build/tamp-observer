using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;
using static Tamp.Observer.Storage.ClickHouse.Tests.Rows;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// On the same input, the ClickHouse tier's issue reads agree with the Postgres floor (TOBS-78): the issue
/// environment breakdown, the latest exception with its service and version ids, and the per-release exception
/// stack set the Symbols page uses.
/// </summary>
[Trait("Category", "Integration")]
[Collection(ClickHouseCollection.Name)]
public sealed class IssueReadParityTests(ClickHouseFixture fx, PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;
    private MartenEventSink _pgSink = null!;
    private MartenObservabilityStore _pg = null!;

    public async Task InitializeAsync()
    {
        // The Postgres floor gets a database of its own per test, as it had a server of its own before (TOBS-89).
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        _pgSink = new MartenEventSink(_store);
        _pg = new MartenObservabilityStore(_store, _conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    private async Task WriteBoth(AdmittedBatch batch)
    {
        await _pgSink.WriteAsync(batch);
        await fx.Sink.WriteAsync(batch);
    }

    private static IngestedSpan InEnv(IngestedSpan s, Guid? env) { s.EnvironmentId = env; return s; }

    [Fact]
    public async Task Environment_breakdown_matches_the_Postgres_floor()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        var prod = Guid.NewGuid();
        var staging = Guid.NewGuid();
        await WriteBoth(new AdmittedBatch([], [], [],
        [
            InEnv(Span(project, service, version, "t", "op", 1000, 1, 2, "fp-1"), prod),
            InEnv(Span(project, service, version, "t", "op", 1100, 1, 2, "fp-1"), prod),
            InEnv(Span(project, service, version, "t", "op", 1300, 1, 2, "fp-1"), staging),
            InEnv(Span(project, service, version, "t", "op", 9000, 1, 2, "fp-1"), staging),   // outside the window
            InEnv(Span(project, service, version, "t", "op", 1500, 1, 2, "fp-other"), staging), // another issue
            InEnv(Span(project, service, version, "t", "op", 1500, 1, 0), staging),            // not an occurrence
            InEnv(Span(Guid.NewGuid(), service, version, "t", "op", 1500, 1, 2, "fp-1"), prod), // another project
        ],
        [
            Log(project, service, version, "t", "boom", 1200, 17, "fp-1", env: prod),
            Log(project, service, version, "t", "boom", 1400, 17, "fp-1", env: null),
        ], []));

        var window = new TimeWindow(1000, 2000);
        var expected = await _pg.GetIssueEnvironmentCountsAsync(project, "fp-1", window);
        var actual = await fx.Reads.GetIssueEnvironmentCountsAsync(project, "fp-1", window);

        // Guard against a vacuous pass.
        Assert.Equal(
            [new EnvironmentCount(prod, 3), new EnvironmentCount(staging, 1), new EnvironmentCount(null, 1)],
            expected);
        Assert.Equal(expected, actual);
        Assert.Empty(await fx.Reads.GetIssueEnvironmentCountsAsync(project, "fp-none", window));
    }

    [Fact]
    public async Task Environment_breakdown_puts_unattributed_last_on_a_tie()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        var env = Guid.NewGuid();
        await WriteBoth(new AdmittedBatch([], [], [],
        [
            InEnv(Span(project, service, version, "t", "op", 1000, 1, 2, "fp-tie"), env),
            InEnv(Span(project, service, version, "t", "op", 1100, 1, 2, "fp-tie"), null),
        ], [], []));

        var window = new TimeWindow(0, 2000);
        var expected = await _pg.GetIssueEnvironmentCountsAsync(project, "fp-tie", window);
        Assert.Equal([new EnvironmentCount(env, 1), new EnvironmentCount(null, 1)], expected);
        Assert.Equal(expected, await fx.Reads.GetIssueEnvironmentCountsAsync(project, "fp-tie", window));
    }

    [Fact]
    public async Task Latest_exception_matches_the_Postgres_floor_including_service_and_version()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var oldVersion = Guid.NewGuid();
        var newVersion = Guid.NewGuid();
        Dictionary<string, string> Ex(string message) => new()
        {
            ["exception.type"] = "TypeError",
            ["exception.message"] = message,
            ["exception.stacktrace"] = "    at u (https://h/app.min.js:1:2)",
        };
        await WriteBoth(new AdmittedBatch([], [], [],
            [Span(project, service, oldVersion, "t", "op", 1000, 1, 2, "fp-release", Ex("old"))],
            [Log(project, service, newVersion, "t", "boom", 2000, 17, "fp-release", Ex("new"))], []));

        var expected = await _pg.GetLatestExceptionAsync(project, "fp-release");
        var actual = await fx.Reads.GetLatestExceptionAsync(project, "fp-release");

        Assert.NotNull(expected);
        Assert.Equal("new", expected!.Message);
        Assert.Equal(newVersion, expected.VersionId);
        Assert.Equal(expected, actual);
        Assert.Equal(service, actual!.ServiceId);
        Assert.Equal(newVersion, actual.VersionId);
        Assert.Null(await fx.Reads.GetLatestExceptionAsync(project, "fp-unknown"));
    }

    [Fact]
    public async Task Exception_stacktraces_match_the_Postgres_floor()
    {
        var project = Guid.NewGuid();
        var service = Guid.NewGuid();
        var version = Guid.NewGuid();
        var other = Guid.NewGuid();
        Dictionary<string, string> Stack(string s) => new() { ["exception.stacktrace"] = s };
        await WriteBoth(new AdmittedBatch([], [], [],
        [
            Span(project, service, version, "t", "op", 2500, 1, 2, "fp-span", Stack("    at d (https://h/span.js:1:1)")),
            Span(project, service, version, "t", "op", 500, 1, 2, "fp-span", Stack("    at e (https://h/early.js:1:1)")),
            Span(project, service, version, "t", "op", 600, 1, 0, null, Stack("   ")),            // blank stack: skipped
            Span(project, service, version, "t", "op", 700, 1, 0),                                // no stack: skipped
            Span(project, service, other, "t", "op", 3000, 1, 2, "fp-span", Stack("    at z (https://h/other.js:1:1)")), // other release
        ],
        [
            Log(project, service, version, "t", "a", 1000, 17, "fp-log", Stack("    at a (https://h/old.js:1:1)")),
            Log(project, service, version, "t", "b", 2000, 17, "fp-log", Stack("    at b (https://h/app.min.js:1:2)")),
            Log(project, service, version, "t", "b again", 1500, 17, "fp-log", Stack("    at b (https://h/app.min.js:1:2)")), // duplicate
        ], []));

        var expected = await _pg.GetExceptionStacktracesAsync(project, version);
        var actual = await fx.Reads.GetExceptionStacktracesAsync(project, version);

        Assert.NotNull(expected);
        Assert.Equal(
            ["    at d (https://h/span.js:1:1)", "    at b (https://h/app.min.js:1:2)", "    at a (https://h/old.js:1:1)", "    at e (https://h/early.js:1:1)"],
            expected);
        Assert.Equal(expected, actual);
        Assert.Equal(await _pg.GetExceptionStacktracesAsync(project, version, limit: 2),
            await fx.Reads.GetExceptionStacktracesAsync(project, version, limit: 2));
        Assert.Empty((await fx.Reads.GetExceptionStacktracesAsync(project, Guid.NewGuid()))!);
    }
}
