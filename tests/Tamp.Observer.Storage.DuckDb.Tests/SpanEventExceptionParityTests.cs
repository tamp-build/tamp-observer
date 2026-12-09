using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// TOBS-91 tier parity: an exception recorded only as an OTel span event, admitted through the real evaluator, reads
/// back identically from the Postgres floor and the DuckDB tier. The exception reads behind the stack-trace panel and
/// the Symbols page need no change, because the admit path stores the event in the attribute form they already read.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SpanEventExceptionParityTests(DuckDbPostgresFixture db) : IClassFixture<DuckDbPostgresFixture>
{
    [Fact]
    public async Task An_event_only_exception_reads_the_same_on_Postgres_and_DuckDB()
    {
        var at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;
        var admitted = await SpanExceptionIngest.AdmitEventOnlyErrorAsync(
            db.Store, new MartenEventSink(db.Store), "tobs91-duck-" + Guid.NewGuid().ToString("N")[..8], at);
        var postgres = new MartenObservabilityStore(db.Store, db.ConnectionString);
        var duck = db.Reads;

        // The Issue was built from the promoted event: the last one recorded, not the handled one before it.
        Assert.Equal(SpanExceptionIngest.Type, admitted.Issue.ErrorType);

        var expected = new ExceptionDetail(
            SpanExceptionIngest.Type, SpanExceptionIngest.Message, SpanExceptionIngest.Stack, admitted.ServiceId, admitted.VersionId);
        Assert.Equal(expected, await postgres.GetLatestExceptionAsync(admitted.ProjectId, admitted.Issue.Fingerprint));
        Assert.Equal(expected, await duck.GetLatestExceptionAsync(admitted.ProjectId, admitted.Issue.Fingerprint));

        // The release's stack set the Symbols page reads (TOBS-70) carries the event's stack on both tiers.
        IReadOnlyList<string> stacks = [SpanExceptionIngest.Stack];
        Assert.Equal(stacks, await postgres.GetExceptionStacktracesAsync(admitted.ProjectId, admitted.VersionId));
        Assert.Equal(stacks, await duck.GetExceptionStacktracesAsync(admitted.ProjectId, admitted.VersionId));

        // And the occurrence the correlation walk anchors on is the same span on both.
        var pgOccurrence = await postgres.GetLatestOccurrenceAsync(admitted.ProjectId, admitted.Issue.Fingerprint);
        Assert.NotNull(pgOccurrence);
        Assert.Equal(("span", at), (pgOccurrence.Source, pgOccurrence.AtUnixNano));
        Assert.Equal(pgOccurrence, await duck.GetLatestOccurrenceAsync(admitted.ProjectId, admitted.Issue.Fingerprint));
    }
}
