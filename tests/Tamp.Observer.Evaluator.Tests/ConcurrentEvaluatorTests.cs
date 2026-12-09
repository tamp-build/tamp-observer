using Google.Protobuf;
using Marten;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Resource.V1;
using OpenTelemetry.Proto.Trace.V1;
using Tamp.Observer.Domain;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Tamp.Observer.Tests.Shared;
using Xunit;

namespace Tamp.Observer.Evaluator.Tests;

/// <summary>
/// TOBS-136: version sequences stay distinct and ordered when several evaluators first-see different versions of one
/// Service at once (the race that gave duplicates under read-max-then-write), and one evaluator writes at a time: a
/// second stands by until the first stops, and one that loses its lock session stops.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ConcurrentEvaluatorTests(PostgresFixture pg) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private string _conn = null!;
    private IDocumentStore _store = null!;

    public async Task InitializeAsync()
    {
        _conn = await pg.CreateDatabaseAsync();
        await RollupSchema.EnsureAsync(_conn);
        _store = ObserverStore.For(_conn);
    }

    public async Task DisposeAsync()
    {
        _store.Dispose();
        await pg.DropDatabaseAsync(_conn);
    }

    [Fact]
    public async Task Concurrent_first_sights_of_different_versions_of_one_service_get_distinct_ordered_sequences()
    {
        await SeedProjectAsync("acme");
        const int rounds = 5;
        // An admit holds up to three connections at once (its read session, the version allocation and the sink's
        // write), so four evaluators on pools of three stay within twelve, inside the Docker host's connection
        // allowance beside the suite's other classes, where eight on default pools did not (TOBS-158). Each takes
        // twice the versions instead, so the race is as long.
        const int evaluators = 4;
        const int versionsEach = 8;
        var bounded = TestPostgres.WithMaxPoolSize(_conn, 3);

        for (var round = 0; round < rounds; round++)
        {
            var service = $"api-{round}";
            // The Service exists before the race (as it does once a deployment has sent anything), so the evaluators
            // contend only on versions.
            await DrainAsync(_store, Item(service, "v0"));

            // Each evaluator is a store of its own, as a separate process would be, released together.
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var runs = Enumerable.Range(0, evaluators).Select(e => Task.Run(async () =>
            {
                using var store = ObserverStore.For(bounded);
                var items = Enumerable.Range(0, versionsEach).Select(i => Item(service, $"e{e}-v{i}")).ToArray();
                await start.Task;
                await DrainAsync(store, items);
            })).ToArray();
            start.SetResult();
            await Task.WhenAll(runs);

            await using var q = _store.QuerySession();
            var serviceId = (await q.Query<Service>().SingleAsync(s => s.ServiceName == service)).Id;
            var versions = await q.Query<ServiceVersion>().Where(v => v.ServiceId == serviceId).ToListAsync();

            Assert.Equal(1 + evaluators * versionsEach, versions.Count);
            // Distinct: the order is total. Gaps are allowed; the first version keeps 1 and every later one is above it.
            Assert.Equal(versions.Count, versions.Select(v => v.Sequence).Distinct().Count());
            Assert.Equal(1, versions.Single(v => v.VersionString == "v0").Sequence);
            Assert.All(versions.Where(v => v.VersionString != "v0"), v => Assert.True(v.Sequence > 1));
            // Each evaluator first-saw its versions in order, and their sequences follow that order.
            for (var e = 0; e < evaluators; e++)
            {
                var mine = Enumerable.Range(0, versionsEach)
                    .Select(i => versions.Single(v => v.VersionString == $"e{e}-v{i}").Sequence).ToArray();
                Assert.Equal(mine.Order(), mine);
            }
        }
    }

    [Fact]
    public async Task A_second_evaluator_stands_by_until_the_first_stops_then_takes_over()
    {
        var firstLog = new ListLogger();
        var secondLog = new ListLogger();
        var firstBoot = 0;
        var secondBoot = 0;
        var first = Gate(firstLog, new Lifetime(), () => Interlocked.Increment(ref firstBoot));
        var second = Gate(secondLog, new Lifetime(), () => Interlocked.Increment(ref secondBoot));

        await first.StartAsync(CancellationToken.None);
        Assert.True(first.Held);
        Assert.Equal(1, firstBoot);

        var secondStart = second.StartAsync(CancellationToken.None);
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.False(secondStart.IsCompleted);
        Assert.Equal(0, secondBoot); // the boot work waits for the lock too
        Assert.Contains(secondLog.Messages, m => m.Level == LogLevel.Warning && m.Text.Contains("standing by"));

        await first.StopAsync(CancellationToken.None);
        await secondStart.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.True(second.Held);
        Assert.Equal(1, secondBoot);
        Assert.Contains(secondLog.Messages, m => m.Text.Contains("taking over"));
        Assert.Contains(firstLog.Messages, m => m.Text.Contains("released"));
        await second.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task An_evaluator_whose_lock_session_ends_stops_the_host()
    {
        var log = new ListLogger();
        var lifetime = new Lifetime();
        // The gate's sessions carry a name of their own, so the test cuts only the gate's backend (TOBS-164), never
        // another session that happens to hold an advisory lock on the same server.
        var appName = "gate-" + Guid.NewGuid().ToString("N")[..12];
        var gate = Gate(log, lifetime, () => { }, new NpgsqlConnectionStringBuilder(_conn) { ApplicationName = appName }.ConnectionString);
        await gate.StartAsync(CancellationToken.None);

        // Cut the session that holds the lock, as a Postgres restart or a dropped connection would: exactly one
        // backend, the gate's, holding the evaluator writer lock.
        await using (var conn = new NpgsqlConnection(_conn))
        {
            await conn.OpenAsync();
            await using var kill = new NpgsqlCommand(
                "SELECT count(pg_terminate_backend(a.pid)) FROM pg_stat_activity a "
                + "JOIN pg_locks l ON l.pid = a.pid AND l.locktype = 'advisory' AND l.granted "
                + "AND l.classid = (@key >> 32)::oid AND l.objid = (@key & 4294967295)::oid AND l.objsubid = 1 "
                + "WHERE a.application_name = @app", conn);
            kill.Parameters.AddWithValue("key", EvaluatorWriterLock.DefaultKey);
            kill.Parameters.AddWithValue("app", appName);
            Assert.Equal(1L, await kill.ExecuteScalarAsync());
        }

        await lifetime.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Contains(log.Messages, m => m.Level == LogLevel.Critical && m.Text.Contains("lost the evaluator writer lock"));
        await gate.StopAsync(CancellationToken.None);
    }

    private EvaluatorWriterLock Gate(ListLogger log, Lifetime lifetime, Action boot, string? connectionString = null) =>
        new(connectionString ?? _conn, _ => { boot(); return Task.CompletedTask; }, lifetime, log)
        {
            PollInterval = TimeSpan.FromMilliseconds(100),
            CheckInterval = TimeSpan.FromMilliseconds(100),
            SetExitCodeOnLoss = false,
        };

    private static async Task DrainAsync(IDocumentStore store, params RawBucketItem[] items)
    {
        var evaluator = new IngestEvaluator(store, new ListBucket(items), new MartenEventSink(store), NullLogger<IngestEvaluator>.Instance);
        var stats = await evaluator.DrainAsync();
        Assert.Equal(items.Length, stats.Admitted);
    }

    private async Task SeedProjectAsync(string key)
    {
        await using var s = _store.LightweightSession();
        s.Store(new Project { Key = key, Name = key, CreatedAtUtc = DateTimeOffset.UtcNow });
        await s.SaveChangesAsync();
    }

    private static RawBucketItem Item(string service, string version)
    {
        var resource = new Resource();
        resource.Attributes.Add(Attr(ResourceKeys.ProjectKey, "acme"));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceName, service));
        resource.Attributes.Add(Attr(ResourceKeys.ServiceVersion, version));
        var span = new Span
        {
            TraceId = ByteString.CopyFrom(new byte[16]),
            SpanId = ByteString.CopyFrom(new byte[8]),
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

    // Hands out its items once, in order.
    private sealed class ListBucket(RawBucketItem[] items) : IRawBucketReader
    {
        private bool _read;

        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default)
        {
            IReadOnlyList<RawBucketItem> result = _read ? [] : items;
            _read = true;
            return Task.FromResult(result);
        }

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => Stopped.TrySetResult();
    }

    private sealed class ListLogger : ILogger<EvaluatorWriterLock>
    {
        private readonly List<(LogLevel Level, string Text)> _messages = [];

        public IReadOnlyList<(LogLevel Level, string Text)> Messages
        {
            get { lock (_messages) return [.. _messages]; }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_messages) _messages.Add((logLevel, formatter(state, exception)));
        }
    }
}
