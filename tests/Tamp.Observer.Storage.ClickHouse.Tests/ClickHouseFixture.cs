using System.Reflection;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Testcontainers.ClickHouse;
using Xunit;

namespace Tamp.Observer.Storage.ClickHouse.Tests;

/// <summary>
/// One real ClickHouse (Testcontainers) shared by every integration test in the collection. Each test scopes
/// its rows by a fresh project id, so sharing the container is safe and keeps the suite to a single boot.
/// </summary>
public sealed class ClickHouseFixture : IAsyncLifetime
{
    private readonly ClickHouseContainer _clickhouse =
        new ClickHouseBuilder("clickhouse/clickhouse-server:24.8-alpine").Build();

    public string ConnectionString { get; private set; } = null!;
    public ClickHouseEventSink Sink { get; private set; } = null!;
    public ClickHouseObservabilityStore Reads { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _clickhouse.StartAsync();
        ConnectionString = _clickhouse.GetConnectionString();
        await ClickHouseSchema.EnsureAsync(ConnectionString);
        Sink = new ClickHouseEventSink(ConnectionString);
        Reads = new ClickHouseObservabilityStore(ConnectionString, NoSystemOfRecord.Instance);
    }

    public Task DisposeAsync() => _clickhouse.DisposeAsync().AsTask();

    /// <summary>A fresh, isolated database on the shared server (schema ensured), for tests that rebuild or
    /// truncate tier-wide tables and so must not share them with the rest of the collection.</summary>
    public async Task<string> CreateEnsuredDatabaseAsync(string prefix, int retentionDays = 30)
    {
        var name = $"{prefix}_{Guid.NewGuid():N}";
        await using (var conn = new global::ClickHouse.Client.ADO.ClickHouseConnection(ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE {name}";
            await cmd.ExecuteNonQueryAsync();
        }
        var db = new global::ClickHouse.Client.ADO.ClickHouseConnectionStringBuilder(ConnectionString) { Database = name }.ConnectionString;
        await ClickHouseSchema.EnsureAsync(db, retentionDays);
        return db;
    }
}

/// <summary>
/// The system of record for ClickHouse stores in tests that never read what it serves (metrics, the ingest-health
/// history): any call through it fails the test loudly instead of answering empty. Tests that compare those reads
/// pass the Postgres floor's store instead (<see cref="ReadCoverageParityTests"/>).
/// </summary>
public class NoSystemOfRecord : DispatchProxy
{
    public static IObservabilityStore Instance { get; } = Create<IObservabilityStore, NoSystemOfRecord>();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        throw new InvalidOperationException(
            $"{targetMethod?.Name} reached the system of record, which this test did not wire; pass the Postgres floor's store.");
}

[CollectionDefinition(Name)]
public sealed class ClickHouseCollection : ICollectionFixture<ClickHouseFixture>
{
    public const string Name = "clickhouse";
}

/// <summary>Row builders shared by the ClickHouse tier tests.</summary>
internal static class Rows
{
    public static IngestedSpan Span(
        Guid p, Guid svc, Guid ver, string trace, string name, long start, long duration, int status,
        string? fingerprint = null, Dictionary<string, string>? attrs = null) => new()
    {
        ProjectId = p, ServiceId = svc, VersionId = ver, EnvironmentId = Guid.NewGuid(),
        TraceId = trace, SpanId = Guid.NewGuid().ToString("N")[..16], Name = name,
        Kind = 2, StartUnixNano = start, EndUnixNano = start + duration, DurationNano = duration,
        StatusCode = status, InstanceId = "host-1", Attributes = attrs ?? [], Fingerprint = fingerprint,
        ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
    };

    public static IngestedLog Log(
        Guid p, Guid svc, Guid ver, string? trace, string body, long timeUnixNano = 1000, int severity = 9,
        string? fingerprint = null, Dictionary<string, string>? attrs = null, Guid? env = null) => new()
    {
        ProjectId = p, ServiceId = svc, VersionId = ver, EnvironmentId = env, TraceId = trace,
        TimeUnixNano = timeUnixNano, SeverityNumber = severity, SeverityText = severity >= 17 ? "ERROR" : "INFO",
        Body = body, InstanceId = "host-1", Attributes = attrs ?? [], Fingerprint = fingerprint,
        ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
    };

    public static Dictionary<string, string> Session(string sessionId, params (string Key, string Value)[] more)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal) { ["tamp.session.id"] = sessionId };
        foreach (var (k, v) in more) d[k] = v;
        return d;
    }
}
