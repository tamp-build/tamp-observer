using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.DuckDb;
using Tamp.Observer.Storage.Postgres;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>Proves the issue environment breakdown (TOBS-26) on the DuckDB accelerator, over the same Postgres
/// documents and with the same answer as the Postgres provider.</summary>
[Trait("Category", "Integration")]
public sealed class DuckDbIssueEnvironmentCountsTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();
    private IDocumentStore _store = null!;
    private DuckDbObservabilityStore _reads = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _store = ObserverStore.For(_postgres.GetConnectionString());
        _reads = new DuckDbObservabilityStore(_postgres.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        _reads.Dispose();
        _store.Dispose();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task Counts_an_issues_occurrences_per_environment()
    {
        var (project, prod, staging) = await Seed(_store);
        var counts = await _reads.GetIssueEnvironmentCountsAsync(project, "fp-1", new TimeWindow(1000, 2000));
        AssertBreakdown(counts, prod, staging);
    }

    // Seeds one issue's occurrences across two environments plus an unattributed one, an out-of-window one, and
    // another issue's and another project's occurrences that must not be counted.
    private static async Task<(Guid Project, Guid Prod, Guid Staging)> Seed(IDocumentStore store)
    {
        var project = Guid.NewGuid();
        var prod = Guid.NewGuid();
        var staging = Guid.NewGuid();
        await using var s = store.LightweightSession();
        void Span(Guid p, Guid? env, long at, string? fp) => s.Store(new IngestedSpan
        {
            Id = Guid.NewGuid(), ProjectId = p, ServiceId = Guid.NewGuid(), EnvironmentId = env, VersionId = Guid.NewGuid(),
            TraceId = "t", SpanId = Guid.NewGuid().ToString("N")[..16], Name = "op", StartUnixNano = at,
            EndUnixNano = at + 1, DurationNano = 1, StatusCode = 2, Fingerprint = fp,
            ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
        });
        void Log(Guid p, Guid? env, long at, string? fp) => s.Store(new IngestedLog
        {
            Id = Guid.NewGuid(), ProjectId = p, ServiceId = Guid.NewGuid(), EnvironmentId = env, VersionId = Guid.NewGuid(),
            TimeUnixNano = at, SeverityNumber = 17, Body = "boom", Fingerprint = fp,
            ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
        });

        Span(project, prod, 1000, "fp-1");
        Span(project, prod, 1100, "fp-1");
        Log(project, prod, 1200, "fp-1");
        Span(project, staging, 1300, "fp-1");
        Log(project, null, 1400, "fp-1");
        Span(project, staging, 9000, "fp-1");         // outside the window
        Span(project, staging, 1500, "fp-other");     // another issue
        Span(project, staging, 1500, null);           // not an occurrence at all
        Span(Guid.NewGuid(), prod, 1500, "fp-1");     // another project
        await s.SaveChangesAsync();
        return (project, prod, staging);
    }

    private static void AssertBreakdown(IReadOnlyList<EnvironmentCount> counts, Guid prod, Guid staging)
    {
        Assert.Equal(
            [new EnvironmentCount(prod, 3), new EnvironmentCount(staging, 1), new EnvironmentCount(null, 1)],
            counts);
    }
}
