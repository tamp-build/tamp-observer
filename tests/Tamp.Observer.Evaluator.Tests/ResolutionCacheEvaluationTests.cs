using System.Diagnostics;
using System.Text.RegularExpressions;
using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Tamp.Observer.Domain;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;
using Xunit.Abstractions;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-236: the evaluator's cross-item resolution cache (ADR 0004 section 3, ADR 0008 section 4). Two evaluators
/// creating the same new entities at once end up with one id for each, and both items are admitted on it; draining many
/// items that share their identities asks Postgres for them a bounded number of times, not once per item. Round trips
/// are counted from Npgsql's own command activities on the test's database, not timed.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class ResolutionCacheEvaluationTests(PostgresFixture pg, ITestOutputHelper output)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
        await using var s = _store.LightweightSession();
        s.Store(new Project { Key = "acme", Name = "acme", CreatedAtUtc = DateTimeOffset.UtcNow });
        await s.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task Two_evaluators_creating_the_same_new_version_at_once_store_one_id_and_both_admit_on_it()
    {
        const int rounds = 3;
        var bounded = TestPostgres.WithMaxPoolSize(_conn, 3);
        // The tables exist before the race, as the evaluator host's startup schema apply makes them: two stores creating
        // them at once on an empty database is a different race, and not this one.
        await new IngestEvaluator(_store, new ListBucket([Item("warm-up", "v1", "staging")]), new MartenEventSink(_store),
            NullLogger<IngestEvaluator>.Instance).DrainAsync();
        for (var round = 0; round < rounds; round++)
        {
            var service = $"api-{round}";
            // Both evaluators resolve the item first, finding nothing, and only then write: the sinks hold each first
            // write until both have arrived, so the race is certain rather than likely.
            var arrived = 0;
            var bothResolved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var conflicts = 0;
            var runs = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
            {
                using var store = ObserverStore.For(bounded);
                var sink = new RacingSink(new MartenEventSink(store), async () =>
                {
                    if (Interlocked.Increment(ref arrived) == 2)
                        bothResolved.SetResult();
                    await bothResolved.Task.WaitAsync(TimeSpan.FromSeconds(30));
                }, () => Interlocked.Increment(ref conflicts));
                var evaluator = new IngestEvaluator(store, new ListBucket([Item(service, "v1", "prod")]), sink,
                    NullLogger<IngestEvaluator>.Instance);
                var stats = await evaluator.DrainAsync();
                Assert.Equal(new DrainStats(Admitted: 1, Quarantined: 0), stats);
                return evaluator;
            })).ToArray();
            var evaluators = await Task.WhenAll(runs);

            // The loser's write was refused by the natural-key index and re-projected, not failed.
            Assert.Equal(1, conflicts);

            await using var q = _store.QuerySession();
            var services = await q.Query<Service>().Where(s => s.ServiceName == service).ToListAsync();
            var stored = Assert.Single(services);
            var version = Assert.Single(await q.Query<ServiceVersion>().Where(v => v.ServiceId == stored.Id).ToListAsync());
            var environments = await q.Query<DeploymentEnvironment>().Where(e => e.Name == "prod").ToListAsync();
            var environment = Assert.Single(environments);
            var spans = await q.Query<IngestedSpan>().Where(s => s.ServiceId == stored.Id).ToListAsync();
            Assert.Equal(2, spans.Count);
            Assert.All(spans, s => Assert.Equal((version.Id, environment.Id), (s.VersionId, s.EnvironmentId!.Value)));

            // And both caches hold that one id: the loser never cached the entity its refused batch made up.
            foreach (var evaluator in evaluators)
            {
                Assert.True(evaluator.ResolutionCache.TryGetService(stored.ProjectId, service, out var cachedService));
                Assert.Equal(stored.Id, cachedService.Id);
                Assert.True(evaluator.ResolutionCache.TryGetVersion(stored.Id, "v1", out var cachedVersion));
                Assert.Equal(version.Id, cachedVersion.Id);
            }
        }
    }

    [Fact]
    public async Task Items_sharing_one_project_service_environment_and_version_resolve_them_a_bounded_number_of_times()
    {
        // The control, without the cache: every item looks up all four of its entities, so the counter is shown to see
        // the lookups it is meant to count.
        const int controlItems = 1_000;
        var control = await DrainCountedAsync(ResolutionCacheOptions.Disabled,
            Enumerable.Range(0, controlItems).Select(_ => Item("control", "v1", "prod")).ToArray());
        Assert.True(control.Lookups >= 4 * controlItems, $"control: {control}");

        const int items = 10_000;
        var cached = await DrainCountedAsync(ResolutionCacheOptions.Default,
            Enumerable.Range(0, items).Select(_ => Item("api", "v1", "prod")).ToArray());
        output.WriteLine($"no cache, {controlItems} items: {control}");
        output.WriteLine($"cache, {items} items, one identity: {cached}");

        // Four lookups to warm up, and four more each time the entries outlive the time to live: a generous ceiling,
        // against 40,000 without the cache.
        Assert.True(cached.Lookups <= 100, $"cache: {cached}");
        Assert.True(cached.RoundTrips < control.RoundTrips / (double)controlItems * items / 2, $"cache: {cached}; control: {control}");
    }

    [Fact]
    public async Task Items_spread_over_a_thousand_versions_look_each_version_up_about_once()
    {
        const int versions = 1_000;
        const int items = 10_000;
        // Round robin: every version is first seen in the first thousand items, and then seen nine more times.
        var cached = await DrainCountedAsync(ResolutionCacheOptions.Default,
            Enumerable.Range(0, items).Select(i => Item("api", $"build-{i % versions}", "prod")).ToArray());
        output.WriteLine($"cache, {items} items, {versions} versions: {cached}");

        await using var q = _store.QuerySession();
        Assert.Equal(versions, await q.Query<ServiceVersion>().CountAsync());
        // One lookup per new version (a miss; the version is created and cached when its batch commits), three for the
        // project, service and environment, and a re-read of an entry each time it outlives the time to live: a
        // generous ceiling, against 40,000 without the cache.
        Assert.True(cached.Lookups <= 3 * versions + 100, $"cache: {cached}");
    }

    private async Task<Counted> DrainCountedAsync(ResolutionCacheOptions options, RawBucketItem[] items)
    {
        var evaluator = new IngestEvaluator(_store, new ListBucket(items), new MartenEventSink(_store),
            NullLogger<IngestEvaluator>.Instance, resolutionCache: options);
        using var counter = new PostgresCommandCounter(_conn);
        var clock = Stopwatch.StartNew();
        var stats = await evaluator.DrainAsync();
        clock.Stop();
        Assert.Equal(items.Length, stats.Admitted);
        return new Counted(items.Length, counter.RoundTrips, counter.Lookups, evaluator.ResolutionCache.Hits,
            evaluator.ResolutionCache.Misses, clock.Elapsed);
    }

    private readonly record struct Counted(
        int Items, long RoundTrips, long Lookups, long CacheHits, long CacheMisses, TimeSpan Elapsed)
    {
        public override string ToString() =>
            $"{Items} items, {RoundTrips} round trips ({RoundTrips / (double)Items:F2} per item), {Lookups} entity lookups, "
            + $"cache {CacheHits} hits / {CacheMisses} misses, {Elapsed.TotalSeconds:F1} s";
    }

    /// <summary>
    /// Counts the commands Npgsql sends to one database, from its <c>Npgsql</c> activity source: every round trip, and
    /// the ones that look up a Project, Service, Environment or Version. Filtered by database name, so the other test
    /// classes running beside this one are not counted.
    /// </summary>
    private sealed partial class PostgresCommandCounter : IDisposable
    {
        private readonly string _database;
        private readonly ActivityListener _listener;
        private long _roundTrips;
        private long _lookups;

        public PostgresCommandCounter(string connectionString)
        {
            _database = new NpgsqlConnectionStringBuilder(connectionString).Database!;
            _listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "Npgsql",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = Stopped,
            };
            ActivitySource.AddActivityListener(_listener);
        }

        public long RoundTrips => Interlocked.Read(ref _roundTrips);

        public long Lookups => Interlocked.Read(ref _lookups);

        public void Dispose() => _listener.Dispose();

        private void Stopped(Activity activity)
        {
            if (!string.Equals(activity.GetTagItem("db.name") as string, _database, StringComparison.Ordinal))
                return;
            Interlocked.Increment(ref _roundTrips);
            if (activity.GetTagItem("db.statement") is string sql && EntityLookup().IsMatch(sql))
                Interlocked.Increment(ref _lookups);
        }

        // A read of one of the four entity tables. The version counter's insert also reads the version table, and is
        // not a lookup.
        [GeneratedRegex(@"^\s*select\b[\s\S]*\bmt_doc_(?:project|service|deploymentenvironment|serviceversion)\b",
            RegexOptions.IgnoreCase)]
        private static partial Regex EntityLookup();
    }

    // Holds the first write until both racers have resolved, and counts the writes refused because the other one
    // created the entities first.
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
            catch (EntityProvisionConflictException)
            {
                conflicted();
                throw;
            }
        }
    }

    // Hands out its items in order, a batch at a time.
    private sealed class ListBucket(RawBucketItem[] items) : IRawBucketReader
    {
        private int _next;

        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default)
        {
            var take = Math.Min(maxItems, items.Length - _next);
            IReadOnlyList<RawBucketItem> batch = items.AsSpan(_next, take).ToArray();
            _next += take;
            return Task.FromResult(batch);
        }

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static RawBucketItem Item(string service, string version, string environment)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, "acme"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, service));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, version));
        resource.Attributes.Add(Attr(ResourceKeys.DeploymentEnvironment, environment));
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()),
            SpanId = ByteString.CopyFrom(Guid.NewGuid().ToByteArray()[..8]),
            Name = "GET /",
            Kind = Span.Types.SpanKind.Server,
            StartTimeUnixNano = 1000,
            EndTimeUnixNano = 1250,
            Status = new Status { Code = Status.Types.StatusCode.Ok },
        };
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
