using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Marten;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tamp.Observer.Alerting;
using Tamp.Observer.Api;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// A test authentication handler that stands in for the external OIDC IdP (ADR 0013). A request carrying the
/// <c>X-Test-Sub</c> header is treated as authenticated with that subject; without it the request is
/// unauthenticated, so the pipeline answers 401 exactly as it would for a missing bearer token. This keeps
/// the auth contract under test without reaching a real IdP over the network.
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string SubjectHeader = "X-Test-Sub";
    public const string EmailHeader = "X-Test-Email";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(SubjectHeader, out var sub) || string.IsNullOrEmpty(sub))
            return Task.FromResult(AuthenticateResult.NoResult());

        var email = Request.Headers.TryGetValue(EmailHeader, out var e) && !string.IsNullOrEmpty(e)
            ? e.ToString()
            : $"{sub}@test.local";
        // The IdP vouches for the email, as a real login does (TOBS-129: admission requires it).
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, sub!), new Claim("email", email),
             new Claim(EmailVerification.ClaimType, "true", ClaimValueTypes.Boolean)], SchemeName);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

/// <summary>
/// A canned read store so endpoint/authorization behaviour is tested without a database. It records the query
/// each read received, so a test can assert how an endpoint translated its query string (defaults, cursors,
/// filters) into the read interface, and serves whatever the test seeded.
/// </summary>
public sealed class FakeObservabilityStore : IObservabilityStore
{
    public static readonly LatencyPercentiles Latency = new(42, 10, 95, 99, ErrorCount: 7);

    public SpanQuery? LastSpanQuery { get; private set; }
    public LogQuery? LastLogQuery { get; private set; }
    public int? LastBuckets { get; private set; }
    public int? LastLimit { get; private set; }
    public string? LastMetricName { get; private set; }
    public Guid? LastMetricService { get; private set; }
    public TimeWindow? LastWindow { get; private set; }

    public Dictionary<string, TraceView> Traces { get; } = new();
    public Dictionary<string, IssueOccurrence> OccurrencesByFingerprint { get; } = new();
    public Dictionary<string, IssueOccurrence> OccurrencesBySession { get; } = new();
    public Dictionary<string, IssueOccurrence> OccurrencesByTrace { get; } = new();
    public Dictionary<string, ExceptionDetail> Exceptions { get; } = new();
    public List<IngestedLog> Logs { get; } = [];
    public List<SeriesBucket> SpanSeries { get; } = [];
    public List<IssueSeries> IssueSeriesRows { get; } = [];
    public List<OperationSeries> OperationSeriesRows { get; } = [];
    public List<MetricLatest> LatestMetrics { get; } = [];
    public List<MetricBucket> MetricSeries { get; } = [];

    public Task<LatencyPercentiles> GetLatencyPercentilesAsync(SpanQuery query, CancellationToken ct = default)
    {
        LastSpanQuery = query;
        return Task.FromResult(Latency);
    }

    public Task<IReadOnlyList<OperationStat>> GetTopOperationsAsync(SpanQuery query, int limit = 10, CancellationToken ct = default)
    {
        LastSpanQuery = query;
        LastLimit = limit;
        return Task.FromResult<IReadOnlyList<OperationStat>>([new OperationStat("GET /", 5, 1)]);
    }

    public Task<TraceView> GetTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) =>
        Task.FromResult(Traces.TryGetValue(traceId, out var view) ? view : new TraceView([], []));

    public Task<IReadOnlyList<IngestedLog>> GetLogsAsync(LogQuery query, CancellationToken ct = default)
    {
        LastLogQuery = query;
        return Task.FromResult<IReadOnlyList<IngestedLog>>(Logs);
    }

    public LogTailQuery? LastTailQuery { get; private set; }

    /// <summary>Serves <see cref="Logs"/> as the tail page, each at the receipt <see cref="ReceiptOf"/> gives it.</summary>
    public Func<IngestedLog, LogReceipt> ReceiptOf { get; set; } =
        l => new LogReceipt((l.ReceivedAt.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10, l.Id);

    public Task<LogTailPage> TailLogsAsync(LogTailQuery query, CancellationToken ct = default)
    {
        LastTailQuery = query;
        var page = Logs.Take(query.Limit).ToList();
        return Task.FromResult(new LogTailPage(page, page.Count == 0 ? null : ReceiptOf(page[^1])));
    }

    public Task<IssueOccurrence?> GetLatestOccurrenceAsync(Guid projectId, string fingerprint, CancellationToken ct = default) =>
        Task.FromResult(OccurrencesByFingerprint.GetValueOrDefault(fingerprint));

    public Task<IssueOccurrence?> GetLatestOccurrenceBySessionAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
        Task.FromResult(OccurrencesBySession.GetValueOrDefault(sessionId));

    public Task<IssueOccurrence?> GetLatestOccurrenceByTraceAsync(Guid projectId, string traceId, CancellationToken ct = default) =>
        Task.FromResult(OccurrencesByTrace.GetValueOrDefault(traceId));

    public Task<IReadOnlyList<SeriesBucket>> GetSpanSeriesAsync(SpanQuery query, int buckets, CancellationToken ct = default)
    {
        LastSpanQuery = query;
        LastBuckets = buckets;
        return Task.FromResult<IReadOnlyList<SeriesBucket>>(SpanSeries);
    }

    /// <summary>The Environment and Version the last issue series or issue session count was narrowed by (TOBS-161).</summary>
    public (Guid? Environment, Guid? Version) LastIssueScope { get; private set; }

    public Task<IReadOnlyList<IssueSeries>> GetIssueSeriesAsync(
        Guid projectId, TimeWindow window, int buckets, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        LastWindow = window;
        LastIssueScope = (environmentId, versionId);
        LastBuckets = buckets;
        return Task.FromResult<IReadOnlyList<IssueSeries>>(IssueSeriesRows);
    }

    /// <summary>What <see cref="GetIssueSessionCountAsync"/> answers; null is a tier that cannot.</summary>
    public long? IssueSessions { get; set; }

    public Task<long?> GetIssueSessionCountAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        LastWindow = window;
        LastIssueScope = (environmentId, versionId);
        return Task.FromResult(IssueSessions);
    }

    public Task<IReadOnlyList<OperationSeries>> GetOperationSeriesAsync(SpanQuery query, int buckets, int limit = 10, CancellationToken ct = default)
    {
        LastSpanQuery = query;
        LastBuckets = buckets;
        LastLimit = limit;
        return Task.FromResult<IReadOnlyList<OperationSeries>>(OperationSeriesRows);
    }

    /// <summary>The (environment, version) the last metric read was narrowed by (TOBS-141).</summary>
    public (Guid? Environment, Guid? Version)? LastMetricScope { get; private set; }

    public Task<IReadOnlyList<MetricLatest>> GetLatestMetricsAsync(
        Guid projectId, TimeWindow window, Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        LastWindow = window;
        LastMetricScope = (environmentId, versionId);
        return Task.FromResult<IReadOnlyList<MetricLatest>>(LatestMetrics);
    }

    public Task<IReadOnlyList<MetricBucket>> GetMetricSeriesAsync(
        Guid projectId, string name, TimeWindow window, int buckets, Guid? serviceId = null,
        Guid? environmentId = null, Guid? versionId = null, CancellationToken ct = default)
    {
        LastMetricScope = (environmentId, versionId);
        LastMetricName = name;
        LastMetricService = serviceId;
        LastWindow = window;
        LastBuckets = buckets;
        return Task.FromResult<IReadOnlyList<MetricBucket>>(MetricSeries);
    }

    public Task<ExceptionDetail?> GetLatestExceptionAsync(Guid projectId, string fingerprint, CancellationToken ct = default) =>
        Task.FromResult(Exceptions.GetValueOrDefault(fingerprint));

    /// <summary>The stacks GetExceptionStacktracesAsync answers with; null models a tier that cannot answer.</summary>
    public IReadOnlyList<string>? Stacktraces { get; set; }

    /// <summary>The (version, limit) of the last GetExceptionStacktracesAsync call.</summary>
    public (Guid VersionId, int Limit)? LastStacktraceQuery { get; private set; }

    public Task<IReadOnlyList<string>?> GetExceptionStacktracesAsync(Guid projectId, Guid versionId, int limit = 200, CancellationToken ct = default)
    {
        LastStacktraceQuery = (versionId, limit);
        return Task.FromResult(Stacktraces);
    }

    public List<OperationIssue> OperationIssueRows { get; } = [];

    /// <summary>The fingerprints of the occurrences in each Environment, one entry per occurrence, for
    /// GetEnvironmentFingerprintCountsAsync.</summary>
    public Dictionary<Guid, List<string>> EnvironmentFingerprints { get; } = new();

    /// <summary>The query the last GetOperationIssuesAsync call received.</summary>
    public SpanQuery? LastOperationIssuesQuery { get; private set; }
    public List<EnvironmentCount> EnvironmentCounts { get; } = [];
    public List<IssueOccurrence> SessionOccurrences { get; } = [];

    /// <summary>What GetSessionIssueCountsAsync answers; null (the default) models counts that cannot be known yet.</summary>
    public IReadOnlyDictionary<string, int>? SessionIssueCounts { get; set; }

    /// <summary>What GetIngestHealthSeriesAsync answers; null (the default) models a rollup not created yet.</summary>
    public IReadOnlyList<IngestHealthBucket>? IngestHealth { get; set; }

    // These do not touch the Last* recorders: the endpoints that call them read other members too, and a test asserting
    // what one of those received must not see it overwritten.

    public Task<IReadOnlyList<OperationIssue>> GetOperationIssuesAsync(SpanQuery query, CancellationToken ct = default)
    {
        LastOperationIssuesQuery = query;
        return Task.FromResult<IReadOnlyList<OperationIssue>>(OperationIssueRows);
    }

    public Task<IReadOnlyDictionary<string, long>> GetEnvironmentFingerprintCountsAsync(
        Guid projectId, IReadOnlyCollection<Guid> environmentIds, CancellationToken ct = default)
    {
        var counts = new EnvironmentFingerprintCounts();
        foreach (var fp in environmentIds.Distinct().SelectMany(e => EnvironmentFingerprints.GetValueOrDefault(e) ?? []))
            counts.Tally(fp, 1);
        return Task.FromResult<IReadOnlyDictionary<string, long>>(counts);
    }

    public Task<IReadOnlyList<EnvironmentCount>> GetIssueEnvironmentCountsAsync(
        Guid projectId, string fingerprint, TimeWindow window, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<EnvironmentCount>>(EnvironmentCounts);

    public Task<IReadOnlyList<IssueOccurrence>> GetOccurrencesBySessionAsync(Guid projectId, string sessionId, int limit = 100, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<IssueOccurrence>>(SessionOccurrences);

    public Task<IReadOnlyDictionary<string, int>?> GetSessionIssueCountsAsync(Guid projectId, IReadOnlyCollection<string> sessionIds, CancellationToken ct = default) =>
        Task.FromResult(SessionIssueCounts);

    public Task<IReadOnlyList<IngestHealthBucket>?> GetIngestHealthSeriesAsync(TimeWindow window, int buckets, CancellationToken ct = default) =>
        Task.FromResult(IngestHealth);
}

/// <summary>An in-memory symbol artifact store with the Marten store's semantics: one artifact per release file,
/// saving the same key again replaces it.</summary>
public class InMemorySymbolArtifactStore : ISymbolArtifactStore
{
    public List<SymbolArtifact> Items { get; } = [];

    public Task<SymbolArtifact?> FindAsync(Guid p, Guid s, Guid v, string file, CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(a => a.ProjectId == p && a.ServiceId == s && a.VersionId == v && a.GeneratedFile == file));

    public Task SaveAsync(SymbolArtifact artifact, CancellationToken ct = default)
    {
        Items.RemoveAll(a => a.ProjectId == artifact.ProjectId && a.ServiceId == artifact.ServiceId
            && a.VersionId == artifact.VersionId && a.GeneratedFile == artifact.GeneratedFile);
        if (artifact.Id == Guid.Empty)
            artifact.Id = Guid.NewGuid();
        Items.Add(artifact);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SymbolArtifactInfo>> ListAsync(Guid projectId, Guid? versionId = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<SymbolArtifactInfo>>(Items
            .Where(a => a.ProjectId == projectId && (versionId is null || a.VersionId == versionId))
            .Select(a => new SymbolArtifactInfo(a.Id, a.ServiceId, a.VersionId, a.GeneratedFile, a.Bytes, a.UploadedAtUtc, a.UploadedBy))
            .ToList());

    public Task<bool> DeleteAsync(Guid projectId, Guid serviceId, Guid versionId, string generatedFile, CancellationToken ct = default) =>
        Task.FromResult(Items.RemoveAll(a => a.ProjectId == projectId && a.ServiceId == serviceId
            && a.VersionId == versionId && a.GeneratedFile == generatedFile) > 0);
}

/// <summary>A controllable admission list: the role drives the caller's capabilities, so allow/deny and
/// capability gating map to HTTP status can be asserted directly. Added identities are recorded and listed.</summary>
public sealed class FakeAllowedIdentityStore(bool allow, Role role = Role.Admin) : IAllowedIdentityStore
{
    private readonly List<AllowedIdentity> _added = [];

    public Task<AllowedIdentity?> FindAsync(string email, CancellationToken ct = default) =>
        Task.FromResult(allow ? new AllowedIdentity { Email = email, Role = role } : null);

    public Task AddAsync(string email, Role r, CancellationToken ct = default)
    {
        _added.Add(new AllowedIdentity { Email = AllowedIdentity.Normalize(email), Role = r, CreatedAtUtc = DateTimeOffset.UtcNow });
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AllowedIdentity>> ListAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AllowedIdentity>>(_added.ToList());
}

/// <summary>An in-memory issue store so issue endpoints resolve without a database. Empty unless seeded. Records
/// the last list and query filters so endpoint tests can assert how the API translated a request.</summary>
public sealed class FakeIssueStore : IIssueStore
{
    public List<Issue> Issues { get; } = [];

    /// <summary>The filters the last list call received, so query-string parsing can be asserted.</summary>
    public (IssueStatus? Status, Guid? Service, int Limit)? LastList { get; private set; }

    public Task<IReadOnlyList<Issue>> ListAsync(Guid projectId, IssueStatus? status = null, Guid? serviceId = null, int limit = 100, CancellationToken ct = default)
    {
        LastList = (status, serviceId, limit);
        return Task.FromResult<IReadOnlyList<Issue>>(Issues
            .Where(i => i.ProjectId == projectId && (status is null || i.Status == status))
            .Take(limit)
            .ToList());
    }

    public IssueFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<Issue>> QueryAsync(IssueFilter filter, CancellationToken ct = default)
    {
        LastFilter = filter;
        var matching = Issues
            .Where(i => i.ProjectId == filter.ProjectId && (filter.Statuses is null || filter.Statuses.Contains(i.Status)))
            .Where(i => filter.ShortIds is null || (i.ShortId is { } n && filter.ShortIds.Contains(n)))
            .Where(i => filter.Fingerprints is null || filter.Fingerprints.Contains(i.Fingerprint));
        // Ranked by the all-environment total, as the store ranks an Events sort.
        if (filter.Sort == IssueSort.Events)
            matching = matching.OrderByDescending(i => i.Count).ThenByDescending(i => i.LastSeenAtUtc);
        return Task.FromResult<IReadOnlyList<Issue>>(matching.Take(filter.Limit).ToList());
    }

    public Task<Issue?> GetAsync(Guid projectId, Guid issueId, CancellationToken ct = default) =>
        Task.FromResult(Issues.FirstOrDefault(i => i.ProjectId == projectId && i.Id == issueId));

    public Task<Issue?> GetByFingerprintAsync(Guid projectId, string fingerprint, CancellationToken ct = default) =>
        Task.FromResult(Issues.FirstOrDefault(i => i.ProjectId == projectId && i.Fingerprint == fingerprint));

    public Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(Guid projectId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<IssueStatus, int>>(Issues
            .Where(i => i.ProjectId == projectId)
            .GroupBy(i => i.Status)
            .ToDictionary(g => g.Key, g => g.Count()));

    /// <summary>The filter the last scoped count received (TOBS-141).</summary>
    public IssueFilter? LastCountFilter { get; private set; }

    /// <summary>Counts the Issues whose fingerprint the filter allows, by status.</summary>
    public Task<IReadOnlyDictionary<IssueStatus, int>> CountByStatusAsync(IssueFilter filter, CancellationToken ct = default)
    {
        LastCountFilter = filter;
        return Task.FromResult<IReadOnlyDictionary<IssueStatus, int>>(Issues
            .Where(i => i.ProjectId == filter.ProjectId && (filter.Fingerprints is null || filter.Fingerprints.Contains(i.Fingerprint)))
            .GroupBy(i => i.Status)
            .ToDictionary(g => g.Key, g => g.Count()));
    }

    public Task<bool> SetStatusAsync(Guid projectId, Guid issueId, IssueStatus status, long? resolvedInVersionSequence = null, CancellationToken ct = default)
    {
        var issue = Issues.FirstOrDefault(i => i.ProjectId == projectId && i.Id == issueId);
        if (issue is null)
            return Task.FromResult(false);
        issue.Status = status;
        issue.ResolvedInVersionSequence = resolvedInVersionSequence;
        return Task.FromResult(true);
    }
}

/// <summary>Recording flags (TOBS-230) in memory, keyed like the Marten store by (project, session). Records each
/// write, so a test can tell an idempotent request (no write) from one that wrote.</summary>
public sealed class FakeReplayCaptureTriggerStore : IReplayCaptureTriggerStore
{
    private readonly ConcurrentDictionary<(Guid, string), ReplayCaptureTrigger> _flags = new();

    public List<ReplayCaptureTrigger> Saved { get; } = [];

    public Task<ReplayCaptureTrigger?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
        Task.FromResult(_flags.GetValueOrDefault((projectId, sessionId)));

    public Task<IReadOnlyList<ReplayCaptureTrigger>> ListAsync(Guid projectId, int limit, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ReplayCaptureTrigger>>(_flags.Values
            .Where(t => t.ProjectId == projectId)
            .OrderByDescending(t => t.TriggeredAtUtc)
            .Take(Math.Clamp(limit, 1, IReplayCaptureTriggerStore.MaxListLimit))
            .ToList());

    public Task SaveAsync(ReplayCaptureTrigger trigger, CancellationToken ct = default)
    {
        lock (Saved)
            Saved.Add(trigger);
        _flags[(trigger.ProjectId, trigger.SessionId)] = trigger;
        return Task.CompletedTask;
    }
}

/// <summary>A project directory where every project exists unless a test lists it as missing (TOBS-146), so the
/// project-scope check runs without a database and a test can ask for a project that is not there.</summary>
public sealed class FakeProjectDirectory : IProjectDirectory
{
    public HashSet<Guid> Missing { get; } = [];

    public Task<bool> ExistsAsync(Guid projectId, CancellationToken ct = default) =>
        Task.FromResult(!Missing.Contains(projectId));
}

/// <summary>A project catalog of Environments and Versions (TOBS-141) without a database: holds what a test seeded,
/// and nothing else is the project's.</summary>
public sealed class FakeScopeCatalog : IScopeCatalog
{
    public List<DeploymentEnvironment> Environments { get; } = [];
    public List<ServiceVersion> Versions { get; } = [];

    /// <summary>Seed an Environment of the project and return it.</summary>
    public DeploymentEnvironment AddEnvironment(Guid projectId, string name, Guid? id = null)
    {
        var env = new DeploymentEnvironment { Id = id ?? Guid.NewGuid(), ProjectId = projectId, Name = name };
        Environments.Add(env);
        return env;
    }

    /// <summary>Seed a Service version of the project and return it.</summary>
    public ServiceVersion AddVersion(Guid projectId, Guid serviceId, string version, long sequence, Guid? id = null)
    {
        var ver = new ServiceVersion
        {
            Id = id ?? Guid.NewGuid(), ProjectId = projectId, ServiceId = serviceId, VersionString = version, Sequence = sequence,
        };
        Versions.Add(ver);
        return ver;
    }

    public Task<DeploymentEnvironment?> FindEnvironmentAsync(Guid projectId, Guid environmentId, CancellationToken ct = default) =>
        Task.FromResult(Environments.FirstOrDefault(e => e.ProjectId == projectId && e.Id == environmentId));

    public Task<ServiceVersion?> FindVersionAsync(Guid projectId, Guid versionId, CancellationToken ct = default) =>
        Task.FromResult(Versions.FirstOrDefault(v => v.ProjectId == projectId && v.Id == versionId));

    /// <summary>The Service names by id, for FindServiceNameAsync.</summary>
    public Dictionary<Guid, string> ServiceNames { get; } = new();

    public Task<string?> FindServiceNameAsync(Guid projectId, Guid serviceId, CancellationToken ct = default) =>
        Task.FromResult(ServiceNames.GetValueOrDefault(serviceId));

    public Task<int> CountServicesWithVersionAsync(Guid projectId, string versionString, CancellationToken ct = default) =>
        Task.FromResult(Versions.Where(v => v.ProjectId == projectId && v.VersionString == versionString)
            .Select(v => v.ServiceId).Distinct().Count());
}

/// <summary>In-memory replay session metadata (ADR 0010), keyed by (project, session).</summary>
public sealed class FakeReplaySessionStore : IReplaySessionStore
{
    public ConcurrentDictionary<(Guid, string), ReplaySession> Sessions { get; } = new();

    public Task UpsertAsync(ReplaySession session, CancellationToken ct = default)
    {
        Sessions[(session.ProjectId, session.SessionId)] = session;
        return Task.CompletedTask;
    }

    public Task<ReplaySession?> FindAsync(Guid projectId, string sessionId, CancellationToken ct = default) =>
        Task.FromResult(Sessions.GetValueOrDefault((projectId, sessionId)));

    public Task<ReplaySession> AdvanceAsync(
        Guid projectId, string sessionId, Func<ReplaySession?, ReplaySession> advance, CancellationToken ct = default)
    {
        lock (Sessions)
            return Task.FromResult(Sessions[(projectId, sessionId)] = advance(Sessions.GetValueOrDefault((projectId, sessionId))));
    }

    public ReplaySessionFilter? LastListFilter { get; private set; }

    public int? LastListLimit { get; private set; }

    public Task<IReadOnlyList<ReplaySessionSummary>> ListAsync(
        Guid projectId, int limit = 50, ReplaySessionFilter? filter = null, CancellationToken ct = default)
    {
        LastListFilter = filter;
        LastListLimit = limit;
        return Task.FromResult<IReadOnlyList<ReplaySessionSummary>>(Sessions.Values
            .Where(s => s.ProjectId == projectId && (filter is null || filter.Matches(s.Attributes)))
            .OrderByDescending(s => s.LastEventAtUtc)
            .Take(limit)
            .Select(s => new ReplaySessionSummary(s.SessionId, s.StartedAtUtc, s.LastEventAtUtc, s.EventCount, s.PayloadBytes, s.StartUrl, s.UserAgent))
            .ToList());
    }
}

/// <summary>In-memory replay blob store (ADR 0010): chunks per (project, session) in arrival order.</summary>
public sealed class FakeReplayBlobStore : IReplayBlobStore
{
    private readonly ConcurrentDictionary<(Guid, string), List<(string Key, byte[] Bytes)>> _chunks = new();

    public void Seed(Guid projectId, string sessionId, params string[] jsonChunks) =>
        _chunks[(projectId, sessionId)] = jsonChunks.Select(c => (Guid.NewGuid().ToString("N"), Encoding.UTF8.GetBytes(c))).ToList();

    public Task<string> AppendChunkAsync(Guid projectId, string sessionId, ReadOnlyMemory<byte> chunk, CancellationToken ct = default)
    {
        var key = Guid.NewGuid().ToString("N");
        var list = _chunks.GetOrAdd((projectId, sessionId), _ => []);
        lock (list)
            list.Add((key, chunk.ToArray()));
        return Task.FromResult(key);
    }

    public Task DeleteChunkAsync(Guid projectId, string sessionId, string chunkKey, CancellationToken ct = default)
    {
        if (_chunks.TryGetValue((projectId, sessionId), out var list))
            lock (list)
                list.RemoveAll(c => c.Key == chunkKey);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<byte[]>> ReadChunksAsync(Guid projectId, string sessionId, CancellationToken ct = default)
    {
        if (!_chunks.TryGetValue((projectId, sessionId), out var list))
            return Task.FromResult<IReadOnlyList<byte[]>>([]);
        lock (list)
            return Task.FromResult<IReadOnlyList<byte[]>>(list.Select(c => c.Bytes).ToList());
    }

    // Retention (TOBS-126) is proven against the file store in the Postgres integration tests; this double keeps no
    // receive times, so it has nothing to age out.
    public Task<int> DeleteChunksAsync(Guid projectId, string sessionId, DateTimeOffset receivedBefore, CancellationToken ct = default) =>
        Task.FromResult(0);

    public IAsyncEnumerable<ReplayBlobSession> ListSessionsAsync(DateTimeOffset receivedBefore, CancellationToken ct = default) =>
        AsyncEnumerable.Empty<ReplayBlobSession>();
}

/// <summary>Boots the real API pipeline with the external IdP and the stores swapped for test doubles. The
/// caller's <paramref name="role"/> sets their capabilities (when admitted). The fakes are exposed so a test can
/// seed data and inspect what an endpoint asked the store for. The health watcher is off: it would otherwise
/// create its table and take the advisory lock on whatever Postgres the default connection string reaches (a
/// developer's local database), and the fast lane must never touch a real database. <paramref name="settings"/> are
/// extra configuration values (the API reads its limits through the configuration), applied as the host boots.</summary>
public sealed class ApiFactory(
    bool allowlisted = true, Role role = Role.Admin, FakeIssueStore? issues = null,
    IReadOnlyDictionary<string, string>? settings = null) : WebApplicationFactory<Program>
{
    // A document store aimed at a port nothing listens on. Every endpoint that reads Marten directly would
    // otherwise fall through to the API's default connection string (a developer's local Postgres), so a fast
    // lane test that strays onto one fails loudly instead of reading or writing a real database.
    internal const string UnreachableDb =
        "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2";

    public FakeObservabilityStore Store { get; } = new();
    public FakeIssueStore Issues { get; } = issues ?? new();
    public FakeReplaySessionStore Replays { get; } = new();
    public FakeReplayBlobStore Blobs { get; } = new();
    public FakeReplayCaptureTriggerStore Triggers { get; } = new();
    public FakeAllowedIdentityStore Allowlist { get; } = new(allowlisted, role);
    public FakeAlertHistoryReader AlertHistory { get; } = new();
    public FakeHealthEventReader HealthEvents { get; } = new();
    public FakeAlertRecorder Recorded { get; } = new();
    public FakeProjectDirectory Projects { get; } = new();
    public FakeScopeCatalog Catalog { get; } = new();
    /// <summary>The clock the live tail's settle window reads.</summary>
    internal HealthWatcherTests.FakeTimeProvider Clock { get; } = new(DateTimeOffset.Parse("2026-12-09T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>A client authenticated as <paramref name="subject"/> (the test IdP's asserted identity).</summary>
    public HttpClient CreateAuthedClient(string subject = "user-123")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.SubjectHeader, subject);
        return client;
    }

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting(HealthWatchSettings.EnabledKey, "0");
        builder.UseSetting(ObserverSchemaStartup.EnabledKey, "0");
        builder.UseSetting(ReplayRetentionSettings.EnabledKey, "0");
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
            builder.UseSetting(key, value);
        builder.ConfigureTestServices(services =>
        {
            // Swap the external IdP for a header-driven test scheme, and make it the default so the
            // RequireAuthorization() policy authenticates against it.
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });

            services.AddSingleton<IDocumentStore>(_ => ObserverStore.For(UnreachableDb));
            services.AddSingleton<IObservabilityStore>(Store);
            services.AddSingleton<IAllowedIdentityStore>(Allowlist);
            services.AddSingleton<IIssueStore>(Issues);
            services.AddSingleton<IReplaySessionStore>(Replays);
            services.AddSingleton<IReplayBlobStore>(Blobs);
            services.AddSingleton<IReplayCaptureTriggerStore>(Triggers);
            services.AddSingleton<IAlertHistoryReader>(AlertHistory);
            services.AddSingleton<IHealthEventReader>(HealthEvents);
            services.AddSingleton<IAlertRecorder>(Recorded);
            services.AddSingleton<IProjectDirectory>(Projects);
            services.AddSingleton<IScopeCatalog>(Catalog);
            services.AddSingleton<TimeProvider>(Clock);
        });
    }
}

/// <summary>A canned alert history (TOBS-99): serves the views a test seeded and records the paging each read asked
/// for, so a fast-lane test can check how the endpoint translated its query string.</summary>
public sealed class FakeAlertHistoryReader : IAlertHistoryReader
{
    public List<AlertEventView> History { get; } = [];
    public string? NextCursor { get; set; }
    public (Guid ProjectId, int Limit, string? Cursor, DateTimeOffset? Before)? LastPage { get; private set; }

    public Task<AlertHistoryViewPage> ProjectAsync(Guid projectId, int limit, string? cursor, DateTimeOffset? before, CancellationToken ct)
    {
        LastPage = (projectId, limit, cursor, before);
        return Task.FromResult(new AlertHistoryViewPage([.. History.Take(limit)], NextCursor));
    }

    public Task<AlertEventView?> LatestForIssueAsync(Guid projectId, Guid issueId, CancellationToken ct) =>
        Task.FromResult(History.Where(h => h.IssueId == issueId).OrderByDescending(h => h.AtUtc).FirstOrDefault());
}

/// <summary>A canned health-event log (TOBS-101): serves the events and alerts a test seeded and records which event
/// ids the endpoint asked the alert history about.</summary>
public sealed class FakeHealthEventReader : IHealthEventReader
{
    public List<HealthEventRow> Events { get; } = [];
    public List<AlertHistoryRow> Alerts { get; } = [];
    public IReadOnlyCollection<long>? AskedFor { get; private set; }

    public Task<IReadOnlyList<HealthEventRow>> RecentAsync(DateTimeOffset since, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<HealthEventRow>>([.. Events]);

    public Task<IReadOnlyList<AlertHistoryRow>> AlertsAsync(IReadOnlyCollection<long> eventIds, CancellationToken ct)
    {
        AskedFor = [.. eventIds];
        return Task.FromResult<IReadOnlyList<AlertHistoryRow>>([.. Alerts.Where(a => a.HealthEventId is { } id && eventIds.Contains(id))]);
    }

    public Task<HealthEventRow?> GetAsync(long id, CancellationToken ct) =>
        Task.FromResult(Events.FirstOrDefault(e => e.Id == id));

    public Task<IReadOnlyList<HealthEventRow>> OpenAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<HealthEventRow>>([.. Events.Where(e => e.EndedAt is null)]);
}

/// <summary>An alert history writer that keeps what it was given (TOBS-102), so a fast-lane test can check that an
/// endpoint recorded nothing, or exactly what.</summary>
public sealed class FakeAlertRecorder : IAlertRecorder
{
    private readonly ConcurrentQueue<DispatchedAlert> _alerts = new();

    public IReadOnlyList<DispatchedAlert> Alerts => [.. _alerts];

    public Task RecordAsync(IReadOnlyList<DispatchedAlert> alerts, CancellationToken ct = default)
    {
        foreach (var a in alerts)
            _alerts.Enqueue(a);
        return Task.CompletedTask;
    }
}
