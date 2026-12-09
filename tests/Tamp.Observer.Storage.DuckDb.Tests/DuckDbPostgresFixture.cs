using Tamp.Observer.Tests.Shared;
using Marten;
using Tamp.Observer.Domain;
using Tamp.Observer.Evaluator;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Testcontainers.PostgreSql;
using Xunit;

namespace Tamp.Observer.Storage.DuckDb.Tests;

/// <summary>
/// One Postgres container shared by every read-path test in a class, with the Marten schema applied up front (with the
/// telemetry indexes built beside it, and the Postgres provider's rollup tables, for parity checks) so all telemetry
/// tables exist before DuckDB first attaches. Tests isolate themselves by using a fresh project id each, so they never
/// see each other's rows.
/// </summary>
public sealed class DuckDbPostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = TestPostgres.Builder().Build();

    public IDocumentStore Store { get; private set; } = null!;

    /// <summary>The long-lived DuckDB reader shared across the class, as in production (TOBS-34). The read-path suites
    /// seed nanosecond timestamps, so its rollup-shaped reads key events by an exact (1ns) grid rather than the 60s one
    /// production uses (TOBS-143); the parity suites build their own reader on the production grid.</summary>
    public DuckDbObservabilityStore Reads { get; private set; } = null!;

    public string ConnectionString => TestPostgres.ConnectionString(_postgres);

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        Store = ObserverStore.For(ConnectionString);
        await Store.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        // The indexes production builds beside Marten's (TOBS-167, TOBS-188), so the reads pushed into Postgres plan as
        // they do there.
        await TelemetryIndexes.EnsureAsync(ConnectionString);
        await RollupSchema.EnsureAsync(ConnectionString);
        Reads = new DuckDbObservabilityStore(ConnectionString) { RollupBucketNanos = 1 };
    }

    public async Task DisposeAsync()
    {
        Reads.Dispose();
        Store.Dispose();
        await _postgres.DisposeAsync();
    }

    /// <summary>Persist spans, logs and metrics in one Marten unit of work.</summary>
    public async Task Save(params object[] docs)
    {
        await using var s = Store.LightweightSession();
        foreach (var doc in docs)
        {
            switch (doc)
            {
                case IngestedSpan span: s.Store(span); break;
                case IngestedLog log: s.Store(log); break;
                case IngestedMetric metric: s.Store(metric); break;
                default: throw new ArgumentException($"Unsupported document {doc.GetType().Name}", nameof(docs));
            }
        }
        await s.SaveChangesAsync();
    }

    /// <summary>Persist spans and logs as the evaluator admits them: the documents together with their rollup, which the
    /// top operations and the operation series are read from (TOBS-172). The rollup is on the same exact (1ns) grid
    /// <see cref="Reads"/> keys its raw series by, so the suites seeding nanosecond timestamps see every event where
    /// they put it.</summary>
    public async Task SaveRolledUp(params object[] docs)
    {
        await Save(docs);
        await WriteRollup(Store, docs);
    }

    /// <summary>Write the rollup of the given spans and logs, on an exact (1ns) grid, to the database behind
    /// <paramref name="store"/>, whose rollup tables must exist (<see cref="RollupSchema.EnsureAsync"/>).</summary>
    public static async Task WriteRollup(IDocumentStore store, IEnumerable<object> docs)
    {
        var rollup = new RollupAccumulator(bucketNanos: 1);
        foreach (var doc in docs)
        {
            if (doc is IngestedSpan span) rollup.AddStoredSpan(span);
            else if (doc is IngestedLog log) rollup.AddStoredLog(log);
        }
        await new MartenEventSink(store).WriteAsync(new AdmittedBatch([], [], [], [], [], [], rollup.Build()));
    }

    public static IngestedSpan Span(Guid project, Guid service, string name, long start, long duration,
        int status = 0, string trace = "trace", string? fingerprint = null, Dictionary<string, string>? attrs = null,
        string? spanId = null) => new()
    {
        ProjectId = project,
        ServiceId = service,
        VersionId = Guid.Empty,
        TraceId = trace,
        SpanId = spanId ?? Guid.NewGuid().ToString("N")[..16],
        Name = name,
        Kind = 2,
        StartUnixNano = start,
        EndUnixNano = start + duration,
        DurationNano = duration,
        StatusCode = status,
        Fingerprint = fingerprint,
        Attributes = attrs ?? [],
        InstanceId = "host-1",
        ReceiptId = Guid.NewGuid().ToString("N"),
        ReceivedAt = ReceivedWith(start),
    };

    /// <summary>A receive time consistent with an honest agent clock: the event's own time, at millisecond precision.
    /// These suites seed nanosecond timestamps near the epoch; received "now", every one of them would be a clock
    /// skewed by decades and chart at its receipt (TOBS-156) rather than where the test put it.</summary>
    public static DateTimeOffset ReceivedWith(long eventUnixNano) =>
        DateTimeOffset.FromUnixTimeMilliseconds(Math.Max(0, eventUnixNano / 1_000_000));

    public static IngestedLog Log(Guid project, Guid service, long time, string body,
        int severity = 9, string? trace = null, string? fingerprint = null, Dictionary<string, string>? attrs = null) => new()
    {
        ProjectId = project,
        ServiceId = service,
        VersionId = Guid.Empty,
        TimeUnixNano = time,
        SeverityNumber = severity,
        SeverityText = "INFO",
        Body = body,
        TraceId = trace,
        Fingerprint = fingerprint,
        Attributes = attrs ?? [],
        InstanceId = "host-1",
        ReceiptId = Guid.NewGuid().ToString("N"),
        ReceivedAt = ReceivedWith(time),
    };

    /// <summary>A stored metric point. <paramref name="attribute"/>, when given, is the point's one data point attribute
    /// (<c>set</c>), which makes it a series of its own beside the metric's other attribute sets (TOBS-158).</summary>
    public static IngestedMetric Metric(Guid project, Guid service, string name, double value, long time,
        string kind = MetricKinds.Gauge, string? attribute = null, string instance = "instance-1") => new()
    {
        ProjectId = project,
        ServiceId = service,
        Name = name,
        Kind = kind,
        InstanceId = instance,
        Attributes = attribute is null ? [] : new Dictionary<string, string> { ["set"] = attribute },
        Value = value,
        TimeUnixNano = time,
        ReceiptId = Guid.NewGuid().ToString("N"),
        ReceivedAt = DateTimeOffset.UtcNow,
    };
}
