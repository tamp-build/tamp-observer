using Tamp.Observer.Domain;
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
        Reads = new ClickHouseObservabilityStore(ConnectionString);
    }

    public Task DisposeAsync() => _clickhouse.DisposeAsync().AsTask();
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
