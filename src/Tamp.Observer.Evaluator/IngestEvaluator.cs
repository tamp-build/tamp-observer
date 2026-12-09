using Marten;
using Microsoft.Extensions.Logging;
using Tamp.Observer.Domain;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Evaluator;

/// <summary>Outcome counts from draining the spool once. <paramref name="Admitted"/> counts raw items with at least one
/// resource admitted; <paramref name="Quarantined"/> counts quarantine records written: a whole item, or one rejected
/// resource of an item (TOBS-133). An item whose resources split counts once in each.</summary>
public readonly record struct DrainStats(int Admitted, int Quarantined)
{
    public int Total => Admitted + Quarantined;
}

/// <summary>
/// The .NET evaluator (ADR 0004): consumes raw events from the spool, treats them as
/// well-formed-but-untrusted, adjudicates, and either admits (resolve + provision entities, then write
/// the batch through <see cref="IEventSink"/>) or rejects (quarantine with a reason). Every event leaves
/// the spool for exactly one of {store, quarantine}.
/// <para>
/// Judged per resource (TOBS-133). The collector's batch processor merges requests from different senders into one
/// raw item, so one item can hold a valid project's data next to a resource naming a project that does not exist.
/// Each resource is admitted or quarantined on its own, with its own reason, and a quarantined resource keeps its bytes
/// as a standalone OTLP payload for replay. The admitted part and the quarantined resources of an item are one sink
/// write. A whole item is quarantined only when it cannot be split: it does not parse, holds no resource, or the
/// raw bucket gave up on it after repeated failures. Strings no store can hold are sanitized while parsing.
/// </para>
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

    // The quarantine payload table (TOBS-133) is plain SQL, ensured the first time a whole item is quarantined here.
    private volatile bool _quarantineReady;

    // What one raw item came to: whether any of it was admitted, and how many quarantine records it produced.
    private readonly record struct ItemOutcome(bool Admitted, int Quarantined);

    [LoggerMessage(Level = LogLevel.Debug, Message = "admitted receipt {ReceiptId} ({Signal})")]
    private partial void LogAdmitted(string receiptId, string signal);

    [LoggerMessage(Level = LogLevel.Information, Message = "quarantined receipt {ReceiptId}: {Reason}")]
    private partial void LogQuarantined(string receiptId, string reason);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "quarantined resource {Index} of receipt {ReceiptId} ({Records} records): {Reason}")]
    private partial void LogQuarantinedResource(string receiptId, int index, int records, string reason);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "receipt {ReceiptId}: replaced {Chars} characters no store can hold with U+FFFD")]
    private partial void LogSanitized(string receiptId, int chars);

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
                var outcome = await ProcessAsync(item, ct);
                if (outcome.Admitted)
                    admitted++;
                quarantined += outcome.Quarantined;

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

    private async Task<ItemOutcome> ProcessAsync(RawBucketItem item, CancellationToken ct)
    {
        // The bucket gave up on this item (TOBS-132, TOBS-133): it failed the evaluator, other than transiently, on
        // every attempt, or it is malformed. Quarantine it whole, with its bytes and the bucket's reason, so it stops
        // blocking everything behind it.
        if (item.QuarantineReason is { } givenUp)
        {
            await QuarantineItemAsync(item, givenUp, CountRecords(item), ct);
            return new ItemOutcome(Admitted: false, Quarantined: 1);
        }

        try
        {
            return await EvaluateAsync(item, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && _bucket is IRawBucketFailureRecorder recorder)
        {
            // The item stays in the bucket and is delivered again; the bucket keeps the error for the quarantine reason
            // if the item never gets through (TOBS-132). A transient failure (the store unreachable or timed out) is
            // retried for as long as it lasts; any other counts towards quarantine (TOBS-133). Recording never
            // throws, so this exception is what propagates.
            await recorder.RecordFailureAsync(item, ex, IngestFailures.IsTransient(ex, ct), CancellationToken.None);
            throw;
        }
    }

    private async Task<ItemOutcome> EvaluateAsync(RawBucketItem item, CancellationToken ct)
    {
        IReadOnlyList<ParsedResource> resources;
        try
        {
            resources = OtlpParser.Parse(item.Envelope.Signal, item.Payload);
        }
        catch (Exception ex)
        {
            await QuarantineItemAsync(item, $"unparseable OTLP payload: {ex.Message}", recordCount: 0, ct);
            return new ItemOutcome(Admitted: false, Quarantined: 1);
        }

        if (resources.Count == 0)
        {
            await QuarantineItemAsync(item, "no resource in payload", recordCount: 0, ct);
            return new ItemOutcome(Admitted: false, Quarantined: 1);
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

    /// <summary>Validate, resolve, project and write one parsed event, resource by resource (TOBS-133): the resources
    /// with a known project and a service are admitted, and each other one is quarantined with its own reason, in the
    /// same sink write. Throws <see cref="IssueWriteConflictException"/> when an Issue changed under the
    /// projection.</summary>
    private async Task<ItemOutcome> AdmitAsync(
        RawBucketItem item, IReadOnlyList<ParsedResource> resources,
        IDictionary<(Guid Service, string Version), long> reservedSequences, CancellationToken ct)
    {
        // A lightweight session rather than a query-only one, used for reads only: it records the stored version of
        // each document it loads, which the Issue projection hands to the sink (TOBS-73). It is never saved.
        await using var read = _store.LightweightSession();
        var resolver = new BatchResolver(read, _sequences, reservedSequences);
        var issueProjector = new IssueProjector(read);

        // Validate the trust-root Project and service grain of each resource. One that fails is quarantined on its
        // own; the rest of the item is still admitted (TOBS-133). Nothing is written until the single sink write
        // below, which carries both.
        var pending = new List<(ParsedResource Res, Project Project, string ServiceName)>(resources.Count);
        var rejected = new List<QuarantinedResource>();
        var quarantinedAt = DateTimeOffset.UtcNow;
        for (var index = 0; index < resources.Count; index++)
        {
            var res = resources[index];
            var key = res.Attributes.Get(ResourceKeys.ProjectKey);
            var serviceName = res.Attributes.Get(ResourceKeys.ServiceName);
            if (string.IsNullOrEmpty(key))
            {
                rejected.Add(RejectResource(item, res, index, $"missing {ResourceKeys.ProjectKey}", null, serviceName, quarantinedAt));
                continue;
            }

            var project = await resolver.FindProjectByKeyAsync(key, ct);
            if (project is null)
            {
                rejected.Add(RejectResource(item, res, index, $"unknown project '{key}'", key, serviceName, quarantinedAt));
                continue;
            }

            // A blank service.name names no service, as a blank instance id or version names none (TOBS-137, TOBS-156).
            // Whitespace service.name follow-up (ticket id pending).
            if (string.IsNullOrWhiteSpace(serviceName))
            {
                rejected.Add(RejectResource(item, res, index, $"missing {ResourceKeys.ServiceName}", project.Key, null, quarantinedAt));
                continue;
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

        var sanitized = 0;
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
                    Attributes = AttributeRedaction.Redact(Stamped(s.Attributes, s.SanitizedChars + res.SanitizedChars, ref sanitized)),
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
                    Attributes = AttributeRedaction.Redact(Stamped(l.Attributes, l.SanitizedChars + res.SanitizedChars, ref sanitized)),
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
                    // Gated like span and log attributes (TOBS-28): a metric point's attributes are stored too (TOBS-169).
                    Attributes = AttributeRedaction.Redact(Stamped(mp.Attributes, mp.SanitizedChars + res.SanitizedChars, ref sanitized)),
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

        // The bytes of the admitted resources only: those of a rejected resource are kept with its quarantine record.
        rollup.AttributeBytes(rejected.Count == 0
            ? item.Payload.Length
            : pending.Sum(p => (long)OtlpParser.EncodedSize(p.Res)));
        // New / regressed Issue alerts ride in the batch and are written to the alert outbox in the Issues' own
        // transaction (TOBS-128); the delivery worker sends them. Nothing slow sits between this write and the
        // acknowledgement that follows it: no channel, no settings read. The rejected resources ride in the same write
        // (TOBS-133), so the item's whole outcome commits together.
        var batch = new AdmittedBatch(
            resolver.NewServices, resolver.NewEnvironments, resolver.NewVersions, spans, logs,
            issueProjector.Touched.ToList(), rollup.Build(), metrics, issueProjector.Versions,
            BatchId: item.Envelope.ReceiptId,
            Alerts: issueProjector.AlertIntents(item.Envelope.ReceiptId),
            Quarantined: rejected.Count == 0 ? null : rejected);
        await _sink.WriteAsync(batch, ct);

        if (sanitized > 0)
            LogSanitized(item.Envelope.ReceiptId, sanitized);
        foreach (var r in rejected)
            LogQuarantinedResource(item.Envelope.ReceiptId, r.Record.ResourceIndex ?? 0, r.Record.RecordCount, r.Record.Reason);
        if (pending.Count > 0)
            LogAdmitted(item.Envelope.ReceiptId, item.Envelope.Signal);
        return new ItemOutcome(Admitted: pending.Count > 0, Quarantined: rejected.Count);
    }

    // A copy of a record's attributes, stamped with how many of its characters were sanitized when there were any.
    private static Dictionary<string, string> Stamped(IReadOnlyDictionary<string, string> attributes, int sanitizedChars, ref int total)
    {
        var copy = new Dictionary<string, string>(attributes);
        if (sanitizedChars > 0)
        {
            copy[ResourceKeys.SanitizedChars] = sanitizedChars.ToString(System.Globalization.CultureInfo.InvariantCulture);
            total += sanitizedChars;
        }
        return copy;
    }

    // One rejected resource of an item, with its bytes as a standalone payload of the item's signal (TOBS-133).
    private static QuarantinedResource RejectResource(
        RawBucketItem item, ParsedResource res, int index, string reason, string? claimedProjectKey, string? claimedService,
        DateTimeOffset quarantinedAt)
    {
        var payload = OtlpParser.Standalone(item.Envelope.Signal, res);
        return new QuarantinedResource(
            Record(item, reason, claimedProjectKey, claimedService, index, res.RecordCount, payload?.Length ?? 0, quarantinedAt),
            payload);
    }

    // Every string is sanitized: a claimed key or an error message can carry the characters the store refuses, and a
    // quarantine record that cannot be written would block the bucket as surely as the item it is meant to clear.
    private static QuarantinedEvent Record(
        RawBucketItem item, string reason, string? claimedProjectKey, string? claimedService, int? index, int records,
        int payloadBytes, DateTimeOffset quarantinedAt) => new()
    {
        Id = QuarantineIds.For(item.Envelope.ReceiptId, index),
        ReceiptId = TextSanitizer.Clean(item.Envelope.ReceiptId)!,
        ReceivedAt = item.Envelope.ReceivedAt,
        QuarantinedAt = quarantinedAt,
        Signal = TextSanitizer.Clean(item.Envelope.Signal)!,
        Source = TextSanitizer.Clean(item.Envelope.Source),
        Reason = TextSanitizer.Clean(reason)!,
        ClaimedProjectKey = TextSanitizer.Clean(claimedProjectKey),
        ClaimedServiceName = TextSanitizer.Clean(claimedService),
        PayloadBytes = payloadBytes,
        ResourceIndex = index,
        RecordCount = records,
    };

    // The records in an item the bucket gave up on, for its quarantine record; 0 when it does not parse.
    private static int CountRecords(RawBucketItem item)
    {
        try
        {
            return OtlpParser.Parse(item.Envelope.Signal, item.Payload).Sum(r => r.RecordCount);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return 0;
        }
    }

    /// <summary>Quarantine a whole raw item, keeping its bytes for replay (TOBS-133). Written straight to the system of
    /// record, never through the sink: the sink may be what keeps failing on it. Idempotent by receipt.</summary>
    private async Task QuarantineItemAsync(RawBucketItem item, string reason, int recordCount, CancellationToken ct)
    {
        await EnsureQuarantineAsync(ct);
        await using var session = _store.LightweightSession();
        var record = Record(item, reason, claimedProjectKey: null, claimedService: null, index: null, recordCount,
            item.Payload.Length, DateTimeOffset.UtcNow);
        QuarantinePayloads.Enqueue(session, [new QuarantinedResource(record, item.Payload)]);
        await session.SaveChangesAsync(ct);
        LogQuarantined(item.Envelope.ReceiptId, record.Reason);
    }

    private async Task EnsureQuarantineAsync(CancellationToken ct)
    {
        if (_quarantineReady)
            return;
        await using var conn = _store.Storage.Database.CreateConnection();
        await conn.OpenAsync(ct);
        await QuarantinePayloadSchema.EnsureAsync(conn, ct);
        _quarantineReady = true;
    }
}

/// <summary>
/// Quarantine record ids derived from the raw item's receipt (TOBS-133): the whole item, or one resource of it by
/// position. A retried write of the same outcome therefore keeps one record (and one payload) rather than adding
/// another, which is what lets an item's outcome be written again safely.
/// </summary>
public static class QuarantineIds
{
    /// <summary>The id of the quarantine record for receipt <paramref name="receiptId"/>: the whole item when
    /// <paramref name="resourceIndex"/> is null, else that resource.</summary>
    public static Guid For(string receiptId, int? resourceIndex)
    {
        var key = resourceIndex is { } i
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"quarantine|{receiptId}|resource|{i}")
            : $"quarantine|{receiptId}|item";
        Span<byte> digest = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key), digest);
        return new Guid(digest[..16]);
    }
}
