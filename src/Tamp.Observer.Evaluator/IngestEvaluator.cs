using Marten;
using Microsoft.Extensions.Logging;
using Tamp.Observer.Domain;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Evaluator;

/// <summary>Outcome counts from draining the spool once.</summary>
public readonly record struct DrainStats(int Admitted, int Quarantined)
{
    public int Total => Admitted + Quarantined;
}

/// <summary>
/// The .NET evaluator (ADR 0004): consumes raw events from the spool, treats them as
/// well-formed-but-untrusted, adjudicates, and either admits (resolve + provision entities, then write
/// the batch through <see cref="IEventSink"/>) or rejects (quarantine with a reason). Every event leaves
/// the spool for exactly one of {store, quarantine}.
/// <para><paramref name="clockSkew"/> decides when an agent's clock is too far off to chart its events at their own
/// time (TOBS-156); null takes <see cref="ClockSkewTolerance.Default"/>.</para>
/// </summary>
public sealed partial class IngestEvaluator(
    IDocumentStore store,
    IRawBucketReader bucket,
    IEventSink sink,
    ILogger<IngestEvaluator> logger,
    ClockSkewTolerance? clockSkew = null)
{
    private const int BatchSize = 500;

    // Re-projections of one event after an Issue changed under it (TOBS-73). Each conflict means a human status
    // change landed between the read and the write, which is rare even on a hot Issue.
    private const int MaxIssueWriteAttempts = 8;

    private readonly IDocumentStore _store = store;
    private readonly IRawBucketReader _bucket = bucket;
    private readonly IEventSink _sink = sink;
    private readonly ILogger<IngestEvaluator> _log = logger;
    private readonly ClockSkewTolerance _clockSkew = clockSkew ?? ClockSkewTolerance.Default;

    // New versions take their sequence from the per-Service counter (TOBS-136).
    private readonly VersionSequenceAllocator _sequences = new(store);

    // The raw-bucket fault last written to the store (TOBS-116, TOBS-118); written again only when it changes.
    private bool _faultReported;
    private RawBucketFault? _reportedFault;

    [LoggerMessage(Level = LogLevel.Debug, Message = "admitted receipt {ReceiptId} ({Signal})")]
    private partial void LogAdmitted(string receiptId, string signal);

    [LoggerMessage(Level = LogLevel.Information, Message = "quarantined receipt {ReceiptId}: {Reason}")]
    private partial void LogQuarantined(string receiptId, string reason);

    [LoggerMessage(Level = LogLevel.Debug, Message = "receipt {ReceiptId}: an Issue changed after it was read (attempt {Attempt}); re-projecting")]
    private partial void LogIssueWriteConflict(string receiptId, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "could not record the raw-bucket status; will retry on the next drain")]
    private partial void LogFaultReportFailed(Exception ex);

    /// <summary>Process every ready event currently in the raw bucket, in arrival order.</summary>
    public async Task<DrainStats> DrainAsync(CancellationToken ct = default)
    {
        int admitted = 0, quarantined = 0;

        while (true)
        {
            var items = await _bucket.ReadReadyAsync(BatchSize, ct);
            if (items.Count == 0)
                break;

            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();
                if (await ProcessAsync(item, ct))
                    admitted++;
                else
                    quarantined++;

                // Acknowledge as soon as the item is committed (TOBS-128). The admit write is the last thing
                // ProcessAsync does (its alerts are in the outbox, committed with the Issues), so nothing slow sits
                // between commit and acknowledgement. Admission is still not idempotent by receipt: a crash, or a
                // failed acknowledgement, in that short gap admits the item again on the next drain.
                await _bucket.AcknowledgeAsync(item, ct);
            }

            if (items.Count < BatchSize)
                break;
        }

        await ReportBucketFaultAsync(ct);
        return new DrainStats(admitted, quarantined);
    }

    /// <summary>
    /// Record the raw bucket's fault for the Storage and health page: consumed events the reader could not remove
    /// (TOBS-116), files it could not read and orphans it could not remove, with a count of orphans it did remove
    /// (TOBS-118), and malformed envelopes, rejected payload paths and a spool it could not list (TOBS-123). Written on the first drain (which also clears a fault a previous process left behind) and
    /// then only when the fault changes. A failed write is logged and retried on the next drain; it never fails the
    /// drain, whose events are already admitted.
    /// </summary>
    private async Task ReportBucketFaultAsync(CancellationToken ct)
    {
        if (_bucket is not IRawBucketFaultSource source)
            return;
        var fault = source.CurrentFault;
        if (_faultReported && fault == _reportedFault)
            return;

        try
        {
            await using var session = _store.LightweightSession();
            session.Store(new RawBucketStatus
            {
                HeldItems = fault?.HeldItems ?? 0,
                FaultSince = fault?.Since,
                LastError = string.IsNullOrEmpty(fault?.LastError) ? null : fault.LastError,
                AdmissionPaused = fault?.AdmissionPaused ?? false,
                UnreadableItems = fault?.UnreadableItems ?? 0,
                UndeletableOrphans = fault?.UndeletableOrphans ?? 0,
                OrphansRemoved = fault?.OrphansRemoved ?? 0,
                LastOrphanRemovedAt = fault?.LastOrphanRemovedAt,
                MalformedItems = fault?.MalformedItems ?? 0,
                UnsafePayloadPaths = fault?.UnsafePayloadPaths ?? 0,
                SpoolUnreadable = fault?.BucketUnreadable ?? false,
                ReportedAt = DateTimeOffset.UtcNow,
            });
            await session.SaveChangesAsync(ct);
            _faultReported = true;
            _reportedFault = fault;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFaultReportFailed(ex);
        }
    }

    /// <summary>Returns true if the event was admitted, false if quarantined.</summary>
    private async Task<bool> ProcessAsync(RawBucketItem item, CancellationToken ct)
    {
        // The bucket gave up on this item (TOBS-132): it failed or crashed the evaluator on every delivery, or it is
        // malformed. Quarantine it with the bucket's reason so it stops blocking everything behind it.
        if (item.QuarantineReason is { } givenUp)
        {
            await QuarantineAsync(item, givenUp, claimedProjectKey: null, ct);
            return false;
        }

        try
        {
            return await EvaluateAsync(item, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && _bucket is IRawBucketFailureRecorder recorder)
        {
            // The item stays in the bucket and is delivered again; the bucket keeps the error for the quarantine reason
            // if the item never gets through (TOBS-132). Recording never throws, so this exception is what propagates.
            await recorder.RecordFailureAsync(item, ex, CancellationToken.None);
            throw;
        }
    }

    private async Task<bool> EvaluateAsync(RawBucketItem item, CancellationToken ct)
    {
        IReadOnlyList<ParsedResource> resources;
        try
        {
            resources = OtlpParser.Parse(item.Envelope.Signal, item.Payload);
        }
        catch (Exception ex)
        {
            await QuarantineAsync(item, $"unparseable OTLP payload: {ex.Message}", claimedProjectKey: null, ct);
            return false;
        }

        if (resources.Count == 0)
        {
            await QuarantineAsync(item, "no resource in payload", claimedProjectKey: null, ct);
            return false;
        }

        // The projection reads each Issue at a version and the sink writes it back only at that version (TOBS-73).
        // If a human status change landed in between, nothing was written: re-project the whole event from a fresh
        // read on top of the newer Issue, so both the status change and this event's counts survive (and a resolved
        // Issue recurring in a later version still regresses). Out of attempts, the failure propagates and the item
        // stays in the spool for the next drain. A version sequence taken on a refused attempt is kept for the next one,
        // so re-projecting does not spend a second number on the same new version (TOBS-136).
        var reservedSequences = new Dictionary<(Guid Service, string Version), long>();
        return await WriteConflictRetry.RunAsync(
            token => AdmitAsync(item, resources, reservedSequences, token),
            ex => ex is IssueWriteConflictException,
            MaxIssueWriteAttempts,
            ct,
            (failedAttempt, token) =>
            {
                LogIssueWriteConflict(item.Envelope.ReceiptId, failedAttempt);
                return WriteConflictRetry.JitteredPause(failedAttempt, token);
            });
    }

    /// <summary>Validate, resolve, project and write one parsed event. Returns true if admitted, false if
    /// quarantined. Throws <see cref="IssueWriteConflictException"/> when an Issue changed under the projection.</summary>
    private async Task<bool> AdmitAsync(
        RawBucketItem item, IReadOnlyList<ParsedResource> resources,
        IDictionary<(Guid Service, string Version), long> reservedSequences, CancellationToken ct)
    {
        // A lightweight session rather than a query-only one, used for reads only: it records the stored version of
        // each document it loads, which the Issue projection hands to the sink (TOBS-73). It is never saved.
        await using var read = _store.LightweightSession();
        var resolver = new BatchResolver(read, _sequences, reservedSequences);
        var issueProjector = new IssueProjector(read);

        // Validate the trust-root Project and service grain for every resource first; if any resource
        // fails, the whole event is quarantined and nothing is written (atomic, ADR 0004).
        var pending = new List<(ParsedResource Res, Project Project, string ServiceName)>(resources.Count);
        foreach (var res in resources)
        {
            var key = res.Attributes.Get(ResourceKeys.ProjectKey);
            if (string.IsNullOrEmpty(key))
            {
                await QuarantineAsync(item, $"missing {ResourceKeys.ProjectKey}", claimedProjectKey: null, ct);
                return false;
            }

            var project = await resolver.FindProjectByKeyAsync(key, ct);
            if (project is null)
            {
                await QuarantineAsync(item, $"unknown project '{key}'", claimedProjectKey: key, ct);
                return false;
            }

            var serviceName = res.Attributes.Get(ResourceKeys.ServiceName);
            if (string.IsNullOrEmpty(serviceName))
            {
                await QuarantineAsync(item, $"missing {ResourceKeys.ServiceName}", claimedProjectKey: project.Key, ct);
                return false;
            }

            pending.Add((res, project, serviceName));
        }

        // Resolve discovered entities and stamp the telemetry, accumulating a batch for the sink.
        var spans = new List<IngestedSpan>();
        var logs = new List<IngestedLog>();
        var metrics = new List<IngestedMetric>();
        // Time-bucketed rollup maintained on admit (TOBS-25): one row per (service, signal, bucket) for this event.
        var rollup = new RollupAccumulator(clockSkew: _clockSkew);
        var receivedAtNano = ClockSkewTolerance.ReceivedNano(item.Envelope.ReceivedAt);
        // Admission time for the raw-bucket wait (received to queryable, TOBS-33). Taken once per raw item: the
        // whole item is committed in one transaction, so every event in it becomes queryable together.
        var admittedAtNano = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000L;

        foreach (var (res, project, serviceName) in pending)
        {
            var attrs = res.Attributes;

            var service = await resolver.ResolveServiceAsync(
                project.Id, serviceName, attrs.Get(ResourceKeys.ServiceNamespace), item.Envelope.ReceivedAt, ct);

            Guid? environmentId = null;
            var envName = attrs.Get(ResourceKeys.DeploymentEnvironment);
            if (!string.IsNullOrEmpty(envName))
            {
                var env = await resolver.ResolveEnvironmentAsync(project.Id, envName, item.Envelope.ReceivedAt, ct);
                environmentId = env.Id;
            }

            var version = await resolver.ResolveVersionAsync(
                project.Id, service.Id, attrs.Get(ResourceKeys.ServiceVersion), item.Envelope.ReceivedAt, ct);

            // An empty or blank service.instance.id names no instance, so it joins the unknown bucket (TOBS-137).
            var instanceId = InstanceId.ValueOrUnknown(attrs.Get(ResourceKeys.ServiceInstanceId));

            // An exception recorded the OTel way (a span event) is promoted onto the span's attributes before anything
            // reads them, so it fingerprints, projects and stores exactly like the attribute form (TOBS-91).
            var resSpans = res.Spans.Select(ExceptionEventPromotion.Promote).ToList();

            foreach (var s in resSpans)
            {
                // Stamp the Issue fingerprint onto error occurrences so an Issue links back to its latest span.
                var fingerprint = s.StatusCode == 2 ? IssueGrouping.ForSpan(s).Fingerprint(service.Id) : null;

                spans.Add(new IngestedSpan
                {
                    ProjectId = project.Id,
                    ServiceId = service.Id,
                    EnvironmentId = environmentId,
                    VersionId = version.Id,
                    TraceId = s.TraceId,
                    SpanId = s.SpanId,
                    ParentSpanId = s.ParentSpanId,
                    Name = s.Name,
                    Kind = s.Kind,
                    StartUnixNano = s.StartUnixNano,
                    EndUnixNano = s.EndUnixNano,
                    DurationNano = s.EndUnixNano - s.StartUnixNano,
                    StatusCode = s.StatusCode,
                    StatusMessage = s.StatusMessage,
                    InstanceId = instanceId,
                    // Gate credential-bearing attributes to "not captured" rather than dropping them (TOBS-28).
                    Attributes = AttributeRedaction.Redact(new Dictionary<string, string>(s.Attributes)),
                    Fingerprint = fingerprint,
                    ReceiptId = item.Envelope.ReceiptId,
                    ReceivedAt = item.Envelope.ReceivedAt,
                });
                rollup.AddSpan(project.Id, service.Id, s.Name, s.StartUnixNano, s.EndUnixNano - s.StartUnixNano,
                    s.StatusCode == 2, fingerprint, s.Attributes.GetValueOrDefault(ResourceKeys.SessionId), receivedAtNano, admittedAtNano);
            }

            foreach (var l in res.Logs)
            {
                var fingerprint = l.SeverityNumber >= 17 // OTLP SEVERITY_NUMBER_ERROR
                    ? IssueGrouping.ForLog(l).Fingerprint(service.Id)
                    : null;

                logs.Add(new IngestedLog
                {
                    ProjectId = project.Id,
                    ServiceId = service.Id,
                    EnvironmentId = environmentId,
                    VersionId = version.Id,
                    TimeUnixNano = l.TimeUnixNano,
                    SeverityNumber = l.SeverityNumber,
                    SeverityText = l.SeverityText,
                    Body = l.Body,
                    TraceId = l.TraceId,
                    SpanId = l.SpanId,
                    InstanceId = instanceId,
                    Attributes = AttributeRedaction.Redact(new Dictionary<string, string>(l.Attributes)),
                    Fingerprint = fingerprint,
                    ReceiptId = item.Envelope.ReceiptId,
                    ReceivedAt = item.Envelope.ReceivedAt,
                });
                rollup.AddLog(project.Id, service.Id, l.TimeUnixNano, l.SeverityNumber >= 17,
                    fingerprint, l.Attributes.GetValueOrDefault(ResourceKeys.SessionId), receivedAtNano, admittedAtNano);
            }

            foreach (var mp in res.Metrics)
            {
                metrics.Add(new IngestedMetric
                {
                    ProjectId = project.Id,
                    ServiceId = service.Id,
                    EnvironmentId = environmentId,
                    VersionId = version.Id,
                    Name = mp.Name,
                    Kind = mp.Kind,
                    Value = mp.Value,
                    TimeUnixNano = mp.TimeUnixNano,
                    InstanceId = instanceId,
                    Attributes = new Dictionary<string, string>(mp.Attributes),
                    ReceiptId = item.Envelope.ReceiptId,
                    ReceivedAt = item.Envelope.ReceivedAt,
                });
                rollup.AddMetric(project.Id, service.Id, mp.TimeUnixNano, receivedAtNano, admittedAtNano);
            }

            // Project error signals into Issues (ADR 0015): ERROR-status spans and error-severity logs.
            foreach (var s in resSpans)
            {
                if (s.StatusCode != 2)
                    continue;
                var key = IssueGrouping.ForSpan(s);
                await issueProjector.ProjectAsync(project.Id, service.Id, version.Sequence, key.ErrorType, key.Title, key.GroupingKey, item.Envelope.ReceivedAt, ct);
            }

            foreach (var l in res.Logs)
            {
                if (l.SeverityNumber < 17) // OTLP SEVERITY_NUMBER_ERROR
                    continue;
                var key = IssueGrouping.ForLog(l);
                await issueProjector.ProjectAsync(project.Id, service.Id, version.Sequence, key.ErrorType, key.Title, key.GroupingKey, item.Envelope.ReceivedAt, ct);
            }
        }

        rollup.AttributeBytes(item.Payload.Length);
        // New / regressed Issue alerts ride in the batch and are written to the alert outbox in the Issues' own
        // transaction (TOBS-128); the delivery worker sends them. Nothing slow sits between this write and the
        // acknowledgement that follows it: no channel, no settings read.
        var batch = new AdmittedBatch(
            resolver.NewServices, resolver.NewEnvironments, resolver.NewVersions, spans, logs,
            issueProjector.Touched.ToList(), rollup.Build(), metrics, issueProjector.Versions,
            BatchId: item.Envelope.ReceiptId,
            Alerts: issueProjector.AlertIntents(item.Envelope.ReceiptId));
        await _sink.WriteAsync(batch, ct);

        LogAdmitted(item.Envelope.ReceiptId, item.Envelope.Signal);
        return true;
    }

    private async Task QuarantineAsync(RawBucketItem item, string reason, string? claimedProjectKey, CancellationToken ct)
    {
        await using var session = _store.LightweightSession();
        session.Store(new QuarantinedEvent
        {
            ReceiptId = item.Envelope.ReceiptId,
            ReceivedAt = item.Envelope.ReceivedAt,
            QuarantinedAt = DateTimeOffset.UtcNow,
            Signal = item.Envelope.Signal,
            Source = item.Envelope.Source,
            Reason = reason,
            ClaimedProjectKey = claimedProjectKey,
            PayloadBytes = item.Payload.Length,
        });
        await session.SaveChangesAsync(ct);
        LogQuarantined(item.Envelope.ReceiptId, reason);
    }
}
