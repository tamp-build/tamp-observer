using System.Collections.Concurrent;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Tamp.Observer.Alerting;
using Tamp.Observer.Domain;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-238: two evaluators admitting the first occurrence of the same fingerprint at once. Both look for the Issue,
/// find none, and create one; the Issue's natural-key unique index refuses the second, which is retried as a write
/// conflict rather than failing the item: it finds the first one's Issue and counts its occurrence on it. One Issue,
/// counted twice, one NewIssue alert, and the rollup and the admission ledger counted once per item, with nothing
/// failed towards quarantine. On the tiered path too, where the telemetry tier is written only after the system of
/// record commits, so a refused attempt sends it nothing. And only that race is retried: a duplicate Issue short number
/// is a broken counter, not a lost race, though the store reports it the same way.
/// </summary>
[Trait("Category", "Integration")]
public sealed class IssueCreateRaceEvaluationTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const int Rounds = 4;

    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        _store = ObserverStore.For(_conn);
        // Every table exists before the race, as the evaluator host's startup schema apply makes them: two stores
        // creating them at once on an empty database is a different race, and not this one.
        await ObserverSchema.ApplyAsync(_store, _conn);
        await using var s = _store.LightweightSession();
        s.Store(new Project { Key = "acme", Name = "acme", CreatedAtUtc = DateTimeOffset.UtcNow });
        await s.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Two_evaluators_seeing_a_new_fingerprint_at_once_make_one_issue_counted_twice_with_one_alert(bool tiered)
    {
        var bounded = TestPostgres.WithMaxPoolSize(_conn, 3);
        var telemetry = new CapturingTelemetrySink();

        // The warm-up provisions the Service, Environment and Version, so the only thing the racers create is the Issue:
        // this is not the TOBS-236 race.
        var warmUp = new CountingBucket([Item(exceptionType: null)]);
        Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0),
            await new IngestEvaluator(_store, warmUp, Sink(_store, tiered, telemetry), NullLogger<IngestEvaluator>.Instance)
                .DrainAsync());
        var telemetryBefore = telemetry.Spans;

        for (var round = 0; round < Rounds; round++)
        {
            var exceptionType = $"RaceException{round}";
            // Both evaluators project the item first, finding no Issue, and only then write: the sinks hold each first
            // write until both have arrived, so the race is certain rather than likely.
            var arrived = 0;
            var bothRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var conflicts = 0;
            var buckets = new ConcurrentBag<CountingBucket>();
            var runs = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
            {
                using var store = ObserverStore.For(bounded);
                var sink = new RacingSink(Sink(store, tiered, telemetry), async () =>
                {
                    if (Interlocked.Increment(ref arrived) == 2)
                        bothRead.SetResult();
                    await bothRead.Task.WaitAsync(TimeSpan.FromSeconds(30));
                }, () => Interlocked.Increment(ref conflicts));
                var bucket = new CountingBucket([Item(exceptionType)]);
                buckets.Add(bucket);
                var stats = await new IngestEvaluator(store, bucket, sink, NullLogger<IngestEvaluator>.Instance).DrainAsync();
                Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), stats);
            })).ToArray();
            await Task.WhenAll(runs);

            // The loser's Issue insert was refused by the natural-key index and re-projected, not failed: nothing was
            // recorded against either item, so nothing moves towards quarantine.
            Assert.Equal(1, conflicts);
            Assert.All(buckets, b => Assert.Equal((0, 1), (b.Failures, b.Acknowledged)));

            await using var q = _store.QuerySession();
            var issue = Assert.Single(await q.Query<Issue>().Where(i => i.ErrorType == exceptionType).ToListAsync());
            Assert.Equal(2, issue.Count);
            // The refused attempt's short number went back with its transaction: the numbers have no gap.
            Assert.Equal((long?)(round + 1), issue.ShortId);
            Assert.Equal(0, await q.Query<QuarantinedEvent>().CountAsync());

            await using var conn = new NpgsqlConnection(_conn);
            await conn.OpenAsync();
            // Exactly one NewIssue alert, raised by the winner; the loser's went back with its refused attempt, and its
            // retry found the Issue already there.
            Assert.Equal(1, await CountAsync(conn,
                $"SELECT count(*) FROM observer.{AlertOutboxSchema.Table} WHERE kind = @k AND payload ->> 'issueId' = @i",
                ("k", nameof(AlertKind.NewIssue)), ("i", issue.Id.ToString())));
            Assert.Equal(round + 1, await CountAsync(conn, $"SELECT count(*) FROM observer.{AlertOutboxSchema.Table}"));
            // The rollup counts each occurrence once, and the ledger holds each receipt once, owing nothing.
            Assert.Equal(2, await CountAsync(conn,
                $"SELECT coalesce(sum(count), 0) FROM observer.{RollupSchema.IssueTable} WHERE fingerprint = @f",
                ("f", issue.Fingerprint)));
            Assert.Equal(1 + 2 * (round + 1), await CountAsync(conn,
                $"SELECT coalesce(sum(event_count), 0) FROM observer.{RollupSchema.SignalTable}"));
            Assert.Equal(1 + 2 * (round + 1), await CountAsync(conn, $"SELECT count(*) FROM observer.{AdmissionLedgerSchema.Table}"));
            Assert.Equal(0, await CountAsync(conn,
                $"SELECT count(*) FROM observer.{AdmissionLedgerSchema.Table} WHERE telemetry_pending"));

            if (tiered)
            {
                // The telemetry tier saw each item once: the refused attempt never reached it.
                Assert.Equal(telemetryBefore + 2 * (round + 1), telemetry.Spans);
                Assert.Equal(2, telemetry.IssueRollup(issue.Fingerprint));
            }
            else
            {
                Assert.Equal(0, telemetry.Spans);
                Assert.Equal(2 * (round + 1) + 1,
                    await CountAsync(conn, "SELECT count(*) FROM observer.mt_doc_ingestedspan"));
            }
        }
    }

    [Fact]
    public async Task Only_the_issue_unique_violations_that_are_lost_races_are_retried()
    {
        var warmUp = new CountingBucket([Item("FirstException")]);
        await new IngestEvaluator(_store, warmUp, new MartenEventSink(_store), NullLogger<IngestEvaluator>.Instance).DrainAsync();
        Issue existing;
        await using (var q = _store.QuerySession())
            existing = await q.Query<Issue>().SingleAsync();

        // A second document with an id already taken is a lost race to create, which the store reports with no unique
        // violation inside, with optimistic concurrency (an Issue) or without it (a Project): a conflict either way,
        // and not the natural-key race.
        var sameId = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using var s = _store.LightweightSession();
            s.Insert(NewIssue(existing, existing.Id, "other-fingerprint", shortId: null));
            await s.SaveChangesAsync();
        });
        Assert.IsType<JasperFx.DocumentAlreadyExistsException>(sameId);
        Assert.Null(UniqueViolationIn(sameId));
        Assert.True(MartenWriteConflicts.IsWriteConflict(sameId));
        Assert.False(MartenWriteConflicts.IsIssueCreateRace(sameId));
        Project project;
        await using (var q = _store.QuerySession())
            project = await q.Query<Project>().SingleAsync();
        var sameProjectId = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using var s = _store.LightweightSession();
            s.Insert(new Project { Id = project.Id, Key = "other", Name = "other", CreatedAtUtc = DateTimeOffset.UtcNow });
            await s.SaveChangesAsync();
        });
        Assert.IsType<JasperFx.DocumentAlreadyExistsException>(sameProjectId);
        Assert.Null(UniqueViolationIn(sameProjectId));
        Assert.True(MartenWriteConflicts.IsWriteConflict(sameProjectId));
        Assert.False(MartenWriteConflicts.IsIssueCreateRace(sameProjectId));

        // A new Issue carrying a number another Issue holds: the short number's backstop refuses it, which is a broken
        // counter and not a race, so the sink does not hand it back to be re-projected.
        var sameNumber = await Assert.ThrowsAnyAsync<Exception>(() => new MartenEventSink(_store).WriteAsync(
            new AdmittedBatch([], [], [], [], [], [NewIssue(existing, Guid.NewGuid(), "another-fingerprint", existing.ShortId)])));
        Assert.IsNotType<IssueWriteConflictException>(sameNumber);
        Assert.Equal("uq_issue_short_id", UniqueViolationIn(sameNumber)?.ConstraintName);
        Assert.False(MartenWriteConflicts.IsWriteConflict(sameNumber));
    }

    private static Issue NewIssue(Issue like, Guid id, string fingerprint, long? shortId) => new()
    {
        Id = id,
        ProjectId = like.ProjectId,
        ServiceId = like.ServiceId,
        Fingerprint = fingerprint,
        Title = "other",
        Status = IssueStatus.Unresolved,
        Count = 1,
        FirstSeenAtUtc = DateTimeOffset.UtcNow,
        LastSeenAtUtc = DateTimeOffset.UtcNow,
        ShortId = shortId,
    };

    private static PostgresException? UniqueViolationIn(Exception? ex) => ex switch
    {
        null => null,
        PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg => pg,
        _ => UniqueViolationIn(ex.InnerException),
    };

    private static IEventSink Sink(IDocumentStore store, bool tiered, CapturingTelemetrySink telemetry) =>
        tiered
            ? new CompositeTieredEventSink(new MartenEventSink(store), telemetry, new PostgresAdmissionLedger(store))
            : new MartenEventSink(store);

    private static async Task<long> CountAsync(NpgsqlConnection conn, string sql, params (string Name, object Value)[] args)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    // Holds the first write until both racers have read, and counts the writes refused because the other one created
    // the Issue first.
    private sealed class RacingSink(IEventSink inner, Func<Task> beforeFirstWrite, Action conflicted) : IEventSink
    {
        private int _writes;

        public bool WritesTelemetryTier => inner.WritesTelemetryTier;

        public async Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            if (Interlocked.Increment(ref _writes) == 1)
                await beforeFirstWrite();
            try
            {
                await inner.WriteAsync(batch, ct);
            }
            catch (IssueWriteConflictException)
            {
                conflicted();
                throw;
            }
        }
    }

    // The telemetry tier, in memory: what the tiered sink sent it after the system of record committed.
    private sealed class CapturingTelemetrySink : IEventSink
    {
        private readonly ConcurrentQueue<AdmittedBatch> _landed = new();

        public bool WritesTelemetryTier => false;

        public int Spans => _landed.Sum(b => b.Spans.Count);

        public long IssueRollup(string fingerprint) =>
            _landed.Sum(b => b.Rollups?.Issues.Where(i => i.Fingerprint == fingerprint).Sum(i => i.Count) ?? 0);

        public Task WriteAsync(AdmittedBatch batch, CancellationToken ct = default)
        {
            _landed.Enqueue(batch);
            return Task.CompletedTask;
        }
    }

    // Hands out its items in one batch, and counts acknowledgements and the failures the evaluator records against an
    // item (each one a step towards quarantine).
    private sealed class CountingBucket(RawBucketItem[] items) : IRawBucketReader, IRawBucketFailureRecorder
    {
        private int _read;
        private int _failures;

        public int Failures => _failures;

        public int Acknowledged { get; private set; }

        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default)
        {
            IReadOnlyList<RawBucketItem> batch = Interlocked.Exchange(ref _read, 1) == 0 ? items : [];
            return Task.FromResult(batch);
        }

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default)
        {
            Acknowledged++;
            return Task.CompletedTask;
        }

        public Task RecordFailureAsync(RawBucketItem item, Exception error, bool transient, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _failures);
            return Task.CompletedTask;
        }
    }

    // One server span of service "api" 1.0 in "prod"; an error with the given exception type when there is one.
    private static RawBucketItem Item(string? exceptionType)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, "acme"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, "api"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, "1.0"));
        resource.Attributes.Add(Attr(ResourceKeys.DeploymentEnvironment, "prod"));
        var now = (ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L);
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            SpanId = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()[..8]),
            Name = "GET /cart",
            Kind = Span.Types.SpanKind.Server,
            StartTimeUnixNano = now,
            EndTimeUnixNano = now + 1_000_000,
            Status = new Status { Code = Status.Types.StatusCode.Ok },
        };
        if (exceptionType is not null)
        {
            span.Status = new Status { Code = Status.Types.StatusCode.Error, Message = "boom" };
            span.Attributes.Add(Attr(ResourceKeys.ExceptionType, exceptionType));
        }
        var payload = new TracesData
        {
            ResourceSpans = { new ResourceSpans { Resource = resource, ScopeSpans = { new ScopeSpans { Spans = { span } } } } },
        }.ToByteArray();
        var id = Guid.NewGuid().ToString("N");
        var envelope = new RawEnvelope
        {
            ReceiptId = id,
            ReceivedAt = DateTimeOffset.UtcNow,
            Source = "otlp",
            Signal = "traces",
            Format = "otlp-proto",
        };
        return new RawBucketItem(envelope, payload, id);
    }

    private static KeyValue Attr(string key, string value) =>
        new() { Key = key, Value = new AnyValue { StringValue = value } };
}
