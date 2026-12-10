using Marten;
using Microsoft.Extensions.Logging;
using Tamp.Observer.Domain;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Evaluator;

/// <summary>Outcome counts from draining the spool once. <paramref name="Admitted"/> counts raw items with at least one
/// resource admitted; <paramref name="Quarantined"/> counts quarantine records written: a whole item, or one rejected
/// resource of an item (TOBS-133). An item whose resources split counts once in each. <paramref name="AlreadyAdmitted"/>
/// counts items delivered again after they were admitted, which were acknowledged and nothing else (TOBS-134).</summary>
public readonly record struct DrainStats(int Admitted, int Quarantined, int AlreadyAdmitted = 0)
{
    public int Total => Admitted + Quarantined + AlreadyAdmitted;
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
/// <para>
/// Admission is idempotent by receipt (TOBS-134). The raw bucket delivers at least once: an item is removed only when
/// acknowledged, after its admission commits, so a crash or a failed acknowledgement in between delivers it again. The
/// sink records each receipt in the admission ledger in the admission's own transaction, and the evaluator looks each
/// batch of receipts up before projecting: an item already admitted is acknowledged and nothing else, and one whose
/// telemetry tier write never landed has only that write redone, never the projection. Issue counts, the rollup and
/// the stored telemetry are therefore counted once however often an item is delivered, for as long as the ledger
/// remembers the receipt.
/// </para>
/// <para><paramref name="clockSkew"/> decides when an agent's clock is too far off to chart its events at their own
/// time (TOBS-156); null takes <see cref="ClockSkewTolerance.Default"/>. <paramref name="ledger"/> is the admission
/// ledger; null takes the Postgres one in <paramref name="store"/>, which is what the sink writes to.
/// <paramref name="credentialScan"/> masks credential-shaped text in log bodies, span names and status messages, and
/// string attribute values (resource ones too, except the identity keys entities are resolved from), and in the bytes
/// kept for quarantine (TOBS-213, TOBS-227); null takes <see cref="CredentialScan.Off"/>, the default.
/// <paramref name="resolutionCache"/> bounds the cross-item entity resolution cache (TOBS-236, see
/// <see cref="EntityResolutionCache"/>); null takes <see cref="ResolutionCacheOptions.Default"/>.</para>
/// </summary>
public sealed partial class IngestEvaluator(
    IDocumentStore store,
    IRawBucketReader bucket,
    IEventSink sink,
    ILogger<IngestEvaluator> logger,
    ClockSkewTolerance? clockSkew = null,
    IAdmissionLedger? ledger = null,
    CredentialScan? credentialScan = null,
    ResolutionCacheOptions? resolutionCache = null)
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
    private readonly IAdmissionLedger _ledger = ledger ?? new PostgresAdmissionLedger(store);
    private readonly CredentialScan _credentialScan = credentialScan ?? CredentialScan.Off;

    // New versions take their sequence from the per-Service counter (TOBS-136).
    private readonly VersionSequenceAllocator _sequences = new(store);

    // Resolved Project, Service, Environment and Version identities, kept across items (ADR 0004/0008, TOBS-236).
    private readonly EntityResolutionCache _entities = new(resolutionCache);

    /// <summary>The cross-item entity resolution cache (TOBS-236), for its counters.</summary>
    public EntityResolutionCache ResolutionCache => _entities;

    // The raw-bucket fault last written to the store (TOBS-116, TOBS-118); written again only when it changes.
    private bool _faultReported;
    private RawBucketFault? _reportedFault;

    // The quarantine payload table (TOBS-133) is plain SQL, ensured the first time a whole item is quarantined here.
    private volatile bool _quarantineReady;

    // What one raw item came to: whether any of it was admitted, and how many quarantine records it produced; or that it
    // had been admitted before and was only acknowledged (TOBS-134).
    private readonly record struct ItemOutcome(bool Admitted, int Quarantined, bool AlreadyAdmitted = false)
    {
        public static ItemOutcome Redelivered => new(Admitted: false, Quarantined: 0, AlreadyAdmitted: true);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "admitted receipt {ReceiptId} ({Signal})")]
    private partial void LogAdmitted(string receiptId, string signal);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "receipt {ReceiptId} was delivered again after it was admitted; acknowledged without admitting it again")]
    private partial void LogAlreadyAdmitted(string receiptId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "receipt {ReceiptId} was admitted but its telemetry tier write was not confirmed; writing only the telemetry")]
    private partial void LogTelemetryPending(string receiptId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "receipt {ReceiptId} still owed its telemetry tier write, and this evaluator runs without the tier; "
            + "its telemetry is quarantined with its bytes instead (tier moves are upward only, so it is not written to the system of record)")]
    private partial void LogTelemetryAbandoned(string receiptId);

    [LoggerMessage(Level = LogLevel.Information, Message = "quarantined receipt {ReceiptId}: {Reason}")]
    private partial void LogQuarantined(string receiptId, string reason);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "quarantined resource {Index} of receipt {ReceiptId} ({Records} records): {Reason}")]
    private partial void LogQuarantinedResource(string receiptId, int index, int records, string reason);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "receipt {ReceiptId}: replaced {Chars} characters no store can hold with U+FFFD")]
    private partial void LogSanitized(string receiptId, int chars);

    [LoggerMessage(Level = LogLevel.Debug, Message = "receipt {ReceiptId}: an Issue it read changed, or another writer "
        + "created one of its new entities (attempt {Attempt}); re-projecting")]
    private partial void LogIssueWriteConflict(string receiptId, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "could not record the raw-bucket status; will retry on the next drain")]
    private partial void LogFaultReportFailed(Exception ex);

    /// <summary>Process every ready event currently in the raw bucket, in arrival order.</summary>
    public async Task<DrainStats> DrainAsync(CancellationToken ct = default)
    {
        int admitted = 0, quarantined = 0, alreadyAdmitted = 0;

        while (true)
        {
            var items = await _bucket.ReadReadyAsync(BatchSize, ct);
            if (items.Count == 0)
                break;

            // What the admission ledger already holds of this batch (TOBS-134), in one lookup: an item delivered again
            // after its admission committed is not projected again. Kept up to date as the batch is admitted, so the
            // same receipt twice in one batch is caught too.
            var ledger = new Dictionary<string, AdmissionState>(
                await _ledger.FindAsync(items.Select(i => i.Envelope.ReceiptId).Where(r => r.Length > 0).Distinct().ToList(), ct),
                StringComparer.Ordinal);

            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();
                var outcome = await ProcessAsync(item, ledger, ct);
                if (outcome.Admitted)
                    admitted++;
                if (outcome.AlreadyAdmitted)
                    alreadyAdmitted++;
                quarantined += outcome.Quarantined;

                // Acknowledge as soon as the item is committed (TOBS-128). The admit write is the last thing
                // ProcessAsync does (its alerts are in the outbox, committed with the Issues), so nothing slow sits
                // between commit and acknowledgement. A crash, or a failed acknowledgement, in that short gap delivers
                // the item again, and the admission ledger turns that delivery into an acknowledgement alone (TOBS-134).
                await _bucket.AcknowledgeAsync(item, ct);
            }

            if (items.Count < BatchSize)
                break;
        }

        await ReportBucketFaultAsync(ct);
        return new DrainStats(admitted, quarantined, alreadyAdmitted);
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

    private async Task<ItemOutcome> ProcessAsync(
        RawBucketItem item, Dictionary<string, AdmissionState> ledger, CancellationToken ct)
    {
        var receipt = item.Envelope.ReceiptId;
        var state = ledger.GetValueOrDefault(receipt);

        // Admitted before (TOBS-134): the acknowledgement that follows is all that was left to do.
        if (state == AdmissionState.Admitted)
        {
            LogAlreadyAdmitted(receipt);
            return ItemOutcome.Redelivered;
        }

        // The bucket gave up on this item (TOBS-132, TOBS-133): it failed the evaluator, other than transiently, on
        // every attempt, or it is malformed. Quarantine it whole, with its bytes and the bucket's reason, so it stops
        // blocking everything behind it. One whose system-of-record part committed and whose telemetry tier write kept
        // failing (TOBS-134) is not quarantined whole: its resources already have their outcome, so only the ones that
        // were admitted are recorded, for the telemetry they never got to the tier.
        if (item.QuarantineReason is { } givenUp)
        {
            if (state == AdmissionState.TelemetryPending)
                return new ItemOutcome(Admitted: false, Quarantined: await AbandonTelemetryAsync(item, givenUp, ct));
            await QuarantineItemAsync(item, givenUp, CountRecords(item), ct);
            return new ItemOutcome(Admitted: false, Quarantined: 1);
        }

        try
        {
            ItemOutcome outcome;
            try
            {
                outcome = state == AdmissionState.TelemetryPending
                    ? await FinishOwedTelemetryAsync(item, ct)
                    : await EvaluateAsync(item, ct);
            }
            catch (BatchAlreadyAdmittedException)
            {
                // The ledger refused the write: the receipt was admitted after the lookup above. Nothing was written;
                // look it up again and finish it the way a redelivery is finished.
                var now = await _ledger.FindAsync([receipt], ct);
                if (now.GetValueOrDefault(receipt) != AdmissionState.TelemetryPending)
                {
                    LogAlreadyAdmitted(receipt);
                    outcome = ItemOutcome.Redelivered;
                }
                else
                {
                    outcome = await FinishOwedTelemetryAsync(item, ct);
                }
            }
            if (receipt.Length > 0)
                ledger[receipt] = AdmissionState.Admitted;
            return outcome;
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
        // so re-projecting does not spend a second number on the same new version (TOBS-136). The same goes for a write
        // refused because another evaluator created one of its new entities first (TOBS-236): the next attempt resolves
        // that entity from the store and uses its id (a number reserved for a version it created is then left as a gap).
        // And for one refused because another evaluator created the same new Issue first (TOBS-238): the next attempt
        // reads that Issue and counts this event on it, raising no second NewIssue alert, and the rollup and admission
        // ledger rows of the refused attempt went back with its transaction.
        var reservedSequences = new Dictionary<(Guid Service, string Version), long>();
        return await WriteConflictRetry.RunAsync(
            token => AdmitAsync(item, resources, reservedSequences, telemetryOnly: false, token),
            ex => ex is IssueWriteConflictException or EntityProvisionConflictException,
            MaxIssueWriteAttempts,
            ct,
            (failedAttempt, token) =>
            {
                LogIssueWriteConflict(item.Envelope.ReceiptId, failedAttempt);
                return WriteConflictRetry.JitteredPause(failedAttempt, token);
            });
    }

    /// <summary>
    /// What an item still owing its telemetry tier write comes to (TOBS-134, TOBS-206): with the tier, that write is
    /// made now (<see cref="CompleteTelemetryAsync"/>). Without it (the tier was switched off while the item owed it),
    /// the telemetry is abandoned explicitly rather than acknowledged as if it had landed: tier moves are upward only
    /// (ADR 0005), so it is not written to the system of record, whose Issues and rollup already counted it, and each
    /// admitted resource is quarantined with its bytes, as when the tier gives up on an item (ADR 0004 section 8).
    /// </summary>
    private async Task<ItemOutcome> FinishOwedTelemetryAsync(RawBucketItem item, CancellationToken ct)
    {
        if (_sink.WritesTelemetryTier)
            return await CompleteTelemetryAsync(item, ct);
        LogTelemetryAbandoned(item.Envelope.ReceiptId);
        return new ItemOutcome(Admitted: false, Quarantined: await AbandonTelemetryAsync(item, TierSwitchedOffReason, ct));
    }

    /// <summary>Why the telemetry of an item that owed the tier is quarantined when the evaluator runs without it
    /// (TOBS-206).</summary>
    public const string TierSwitchedOffReason =
        "the evaluator now runs without the telemetry tier (OBSERVER_SINK=postgres), and tier moves are upward only";

    /// <summary>How the reason of every quarantine record for telemetry that never reached the telemetry tier begins
    /// (TOBS-134, TOBS-206): the rest is <see cref="TierSwitchedOffReason"/> or why the raw bucket gave up on the item.
    /// The only records <see cref="QuarantineReadmission"/> re-admits (TOBS-214).</summary>
    public const string TelemetryNeverReachedTierPrefix =
        "admitted to the system of record, but its telemetry never reached the telemetry tier: ";

    /// <summary>Quarantine the telemetry an item owed the tier (<see cref="QuarantineUnlandedTelemetryAsync"/>), then
    /// clear the receipt's mark (TOBS-206), so it no longer counts as owing and a later redelivery is acknowledged and
    /// nothing else. A crash in between delivers the item again, which quarantines nothing twice (the records are
    /// keyed by the receipt and resource) and clears the mark.</summary>
    private async Task<int> AbandonTelemetryAsync(RawBucketItem item, string why, CancellationToken ct)
    {
        var quarantined = await QuarantineUnlandedTelemetryAsync(item, why, ct);
        if (item.Envelope.ReceiptId.Length > 0)
            await _ledger.TelemetryAbandonedAsync(item.Envelope.ReceiptId, ct);
        return quarantined;
    }

    /// <summary>
    /// Finish an item whose system-of-record part committed and whose telemetry tier write was not confirmed
    /// (TOBS-134): rebuild its telemetry from the payload, on the entities that commit created, and write only that.
    /// No Issue is projected and nothing is written to the system of record, so nothing it counts is counted twice;
    /// the telemetry tier drops whatever part of the first write did land by its deduplication tokens, which derive
    /// from the receipt. Counted as admitted: this is where its admission completes.
    /// </summary>
    private async Task<ItemOutcome> CompleteTelemetryAsync(RawBucketItem item, CancellationToken ct)
    {
        LogTelemetryPending(item.Envelope.ReceiptId);
        var resources = OtlpParser.Parse(item.Envelope.Signal, item.Payload);
        return await AdmitAsync(item, resources, new Dictionary<(Guid Service, string Version), long>(),
            telemetryOnly: true, ct);
    }

    /// <summary>Validate, resolve, project and write one parsed event, resource by resource (TOBS-133): the resources
    /// with a known project and a service are admitted, and each other one is quarantined with its own reason, in the
    /// same sink write. Throws <see cref="IssueWriteConflictException"/> when an Issue changed under the
    /// projection. With <paramref name="telemetryOnly"/> (TOBS-134) the same telemetry is built and written as a
    /// <see cref="AdmittedBatch.TelemetryOnly"/> batch, with no Issue projected and nothing else in it.</summary>
    private async Task<ItemOutcome> AdmitAsync(
        RawBucketItem item, IReadOnlyList<ParsedResource> resources,
        IDictionary<(Guid Service, string Version), long> reservedSequences, bool telemetryOnly, CancellationToken ct,
        string? batchId = null, ICollection<int>? admittedIndexes = null)
    {
        // A lightweight session rather than a query-only one, used for reads only: it records the stored version of
        // each document it loads, which the Issue projection hands to the sink (TOBS-73). It is never saved.
        await using var read = _store.LightweightSession();
        var resolver = new BatchResolver(read, _sequences, reservedSequences, _entities);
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
            // Surrounding whitespace is not part of the key (TOBS-192), and a blank key names no project, exactly like
            // a missing one (TOBS-182).
            var key = Project.NormalizeKey(res.Attributes.Get(ResourceKeys.ProjectKey));
            var serviceName = res.Attributes.Get(ResourceKeys.ServiceName);
            if (key is null)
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
            // A whitespace-only service.name is rejected the same way (TOBS-177).
            if (string.IsNullOrWhiteSpace(serviceName))
            {
                rejected.Add(RejectResource(item, res, index, $"missing {ResourceKeys.ServiceName}", project.Key, null, quarantinedAt));
                continue;
            }

            pending.Add((res, project, serviceName));
            admittedIndexes?.Add(index);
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
        foreach (var (admittedRes, project, serviceName) in pending)
        {
            // An exception recorded the OTel way (a span event) is promoted onto the span's attributes before anything
            // reads them, so it fingerprints, projects and stores exactly like the attribute form (TOBS-91). Then, with
            // the credential scan on, credential-shaped text is masked before anything reads a record either, so no
            // Issue title or grouping key is built from it (TOBS-213): in a span's name, status message and string
            // attributes, a log body and string attributes, a metric point's string attributes, and the resource's
            // string attributes other than the identity keys resolved below, which the scan leaves as sent (TOBS-227).
            var res = CredentialMasking.Apply(_credentialScan,
                admittedRes with { Spans = [.. admittedRes.Spans.Select(ExceptionEventPromotion.Promote)] });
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

            foreach (var s in res.Spans)
            {
                // Stamp the Issue fingerprint onto error occurrences so an Issue links back to its latest span.
                var fingerprint = s.StatusCode == 2 ? IssueGrouping.ForSpan(s).Fingerprint(service.Id) : null;
                // A span with no start time (OTLP requires one, so the sender is broken) has no time of its own and
                // no duration: it is stored, and charted, when it was received, with no duration and no source delay,
                // rather than at Unix time 0 where no trace read would ever find it (TOBS-175).
                var (start, end) = s.StartUnixNano > 0 ? (s.StartUnixNano, s.EndUnixNano) : (receivedAtNano, receivedAtNano);
                // A span with a start but no end time, or one that ends before it starts, lasted 0, never a negative
                // duration (TOBS-189).
                var duration = s.StartUnixNano > 0 ? s.DurationNano : 0;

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
                    StartUnixNano = start,
                    EndUnixNano = end,
                    DurationNano = duration,
                    StatusCode = s.StatusCode,
                    StatusMessage = s.StatusMessage,
                    InstanceId = instanceId,
                    // Gate credential-bearing attributes to "not captured" rather than dropping them (TOBS-28).
                    Attributes = AttributeRedaction.Redact(Stamped(s.Attributes, s.SanitizedChars + res.SanitizedChars, ref sanitized)),
                    Fingerprint = fingerprint,
                    ReceiptId = item.Envelope.ReceiptId,
                    ReceivedAt = item.Envelope.ReceivedAt,
                });
                rollup.AddSpan(project.Id, service.Id, s.Name, s.StartUnixNano, duration,
                    s.StatusCode == 2, fingerprint, s.Attributes.GetValueOrDefault(ResourceKeys.SessionId), receivedAtNano, admittedAtNano,
                    environmentId, version.Id);
            }

            foreach (var l in res.Logs)
            {
                var fingerprint = l.SeverityNumber >= 17 // OTLP SEVERITY_NUMBER_ERROR
                    ? IssueGrouping.ForLog(l).Fingerprint(service.Id)
                    : null;
                // The record's own time, or its observed time when it has none (OTLP; TOBS-175). A record with
                // neither is stored when it was received, the time the rollup charts it at, so a log search over the
                // bucket that counts it finds it; stored at 0 it was charted but never findable.
                var eventTime = l.EventTimeUnixNano;

                logs.Add(new IngestedLog
                {
                    ProjectId = project.Id,
                    ServiceId = service.Id,
                    EnvironmentId = environmentId,
                    VersionId = version.Id,
                    TimeUnixNano = eventTime > 0 ? eventTime : receivedAtNano,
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
                rollup.AddLog(project.Id, service.Id, eventTime, l.SeverityNumber >= 17,
                    fingerprint, l.Attributes.GetValueOrDefault(ResourceKeys.SessionId), receivedAtNano, admittedAtNano,
                    environmentId, version.Id);
            }

            foreach (var mp in res.Metrics)
            {
                // OTLP requires a data point's time; one sent without it is stored when it was received, where the
                // rollup charts it, not at Unix time 0 (TOBS-175).
                metrics.Add(new IngestedMetric
                {
                    ProjectId = project.Id,
                    ServiceId = service.Id,
                    EnvironmentId = environmentId,
                    VersionId = version.Id,
                    Name = mp.Name,
                    Kind = mp.Kind,
                    Value = mp.Value,
                    TimeUnixNano = mp.TimeUnixNano > 0 ? mp.TimeUnixNano : receivedAtNano,
                    InstanceId = instanceId,
                    // Gated like span and log attributes (TOBS-28): a metric point's attributes are stored too (TOBS-169).
                    Attributes = AttributeRedaction.Redact(Stamped(mp.Attributes, mp.SanitizedChars + res.SanitizedChars, ref sanitized)),
                    ReceiptId = item.Envelope.ReceiptId,
                    ReceivedAt = item.Envelope.ReceivedAt,
                });
                rollup.AddMetric(project.Id, service.Id, mp.TimeUnixNano, receivedAtNano, admittedAtNano, environmentId, version.Id);
            }

            // Project error signals into Issues (ADR 0015): ERROR-status spans and error-severity logs. Not on a
            // telemetry-only redelivery (TOBS-134): its Issues already counted these.
            if (telemetryOnly)
                continue;
            foreach (var s in res.Spans)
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
        // Re-admitted quarantined telemetry (TOBS-214) has no raw item, only its resources: their bytes, likewise.
        rollup.AttributeBytes(rejected.Count == 0 && item.Payload.Length > 0
            ? item.Payload.Length
            : pending.Sum(p => (long)OtlpParser.EncodedSize(p.Res)));
        // New / regressed Issue alerts ride in the batch and are written to the alert outbox in the Issues' own
        // transaction (TOBS-128); the delivery worker sends them. Nothing slow sits between this write and the
        // acknowledgement that follows it: no channel, no settings read. The rejected resources ride in the same write
        // (TOBS-133), so the item's whole outcome commits together.
        // The receipt is the batch id: the sink records it in the admission ledger in the same transaction (TOBS-134),
        // and the telemetry tier derives its deduplication tokens from it (TOBS-85).
        var batch = telemetryOnly
            ? new AdmittedBatch([], [], [], spans, logs, [], rollup.Build(), BatchId: batchId ?? item.Envelope.ReceiptId, TelemetryOnly: true)
            : new AdmittedBatch(
                resolver.NewServices, resolver.NewEnvironments, resolver.NewVersions, spans, logs,
                issueProjector.Touched.ToList(), rollup.Build(), metrics, issueProjector.Versions,
                BatchId: item.Envelope.ReceiptId,
                Alerts: issueProjector.AlertIntents(item.Envelope.ReceiptId),
                Quarantined: rejected.Count == 0 ? null : rejected);
        await _sink.WriteAsync(batch, ct);
        if (telemetryOnly)
            return new ItemOutcome(Admitted: pending.Count > 0, Quarantined: 0);
        // The new entities are in the store now: from here on they resolve from the cache (TOBS-236). A telemetry-only
        // batch carries none, so whatever its resolver made up for an entity it did not find is never cached.
        resolver.Committed();

        if (sanitized > 0)
            LogSanitized(item.Envelope.ReceiptId, sanitized);
        foreach (var r in rejected)
            LogQuarantinedResource(item.Envelope.ReceiptId, r.Record.ResourceIndex ?? 0, r.Record.RecordCount, r.Record.Reason);
        if (pending.Count > 0)
            LogAdmitted(item.Envelope.ReceiptId, item.Envelope.Signal);
        return new ItemOutcome(Admitted: pending.Count > 0, Quarantined: rejected.Count);
    }

    /// <summary>
    /// Write to the telemetry tier, and nowhere else, the telemetry of resources that were admitted to the system of
    /// record and then quarantined because it never reached the tier (TOBS-214): the same telemetry
    /// <see cref="CompleteTelemetryAsync"/> writes for a receipt still owing it, built the same way on the entities the
    /// admission created, as one <see cref="AdmittedBatch.TelemetryOnly"/> batch through this evaluator's sink with
    /// <paramref name="batchId"/> as its id (the telemetry tier derives its deduplication tokens from it). No Issue is
    /// projected and nothing is written to the system of record, whose Issues and rollup counted it at admission.
    /// <paramref name="envelope"/> stands for the raw item, which is gone: its receipt and received time are the
    /// quarantine record's. Returns the positions in <paramref name="resources"/> that were written; one whose project
    /// no longer exists, or that names no service, is not.
    /// </summary>
    public async Task<IReadOnlyList<int>> ReadmitTelemetryAsync(
        RawEnvelope envelope, IReadOnlyList<ParsedResource> resources, string batchId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentException.ThrowIfNullOrEmpty(batchId);
        var admitted = new List<int>(resources.Count);
        await AdmitAsync(new RawBucketItem(envelope, [], Handle: batchId), resources,
            new Dictionary<(Guid Service, string Version), long>(), telemetryOnly: true, ct, batchId, admitted);
        return admitted;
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

    // One rejected resource of an item, with its bytes as a standalone payload of the item's signal (TOBS-133), its
    // sensitive attributes gated (TOBS-181) and its credential-shaped text masked (TOBS-213) as admitted telemetry's are.
    private QuarantinedResource RejectResource(
        RawBucketItem item, ParsedResource res, int index, string reason, string? claimedProjectKey, string? claimedService,
        DateTimeOffset quarantinedAt)
    {
        var payload = OtlpParser.Standalone(item.Envelope.Signal, res) is { } standalone
            ? OtlpRedaction.RedactPayload(item.Envelope.Signal, standalone, _credentialScan)
            : null;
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

    /// <summary>Quarantine a whole raw item, keeping its bytes for replay (TOBS-133) with their sensitive attributes
    /// gated (TOBS-181); bytes that do not parse are kept as they landed. Written straight to the system of record,
    /// never through the sink: the sink may be what keeps failing on it. Idempotent by receipt.</summary>
    private async Task QuarantineItemAsync(RawBucketItem item, string reason, int recordCount, CancellationToken ct)
    {
        await EnsureQuarantineAsync(ct);
        await using var session = _store.LightweightSession();
        var payload = OtlpRedaction.RedactPayload(item.Envelope.Signal, item.Payload, _credentialScan);
        var record = Record(item, reason, claimedProjectKey: null, claimedService: null, index: null, recordCount,
            payload.Length, DateTimeOffset.UtcNow);
        QuarantinePayloads.Enqueue(session, [new QuarantinedResource(record, payload)]);
        await session.SaveChangesAsync(ct);
        LogQuarantined(item.Envelope.ReceiptId, record.Reason);
    }

    /// <summary>
    /// Quarantine what an item admitted to the system of record never got to the telemetry tier (TOBS-134): the tier
    /// refused its write, other than transiently, until the raw bucket gave up. Its Issues, rollup and entities are
    /// committed and its rejected resources already have their quarantine records, written in the same transaction, so
    /// a whole-item record would count those resources twice. Instead each resource without a record yet (the ones that
    /// were admitted) gets one, under its own receipt-derived id, keeping its standalone bytes; every resource ends with
    /// at most one quarantine record, and writing this again keeps the same ones. Returns the records written.
    /// </summary>
    private async Task<int> QuarantineUnlandedTelemetryAsync(RawBucketItem item, string givenUp, CancellationToken ct)
    {
        IReadOnlyList<ParsedResource> resources;
        try
        {
            resources = OtlpParser.Parse(item.Envelope.Signal, item.Payload);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            resources = [];
        }
        var reason = TelemetryNeverReachedTierPrefix + givenUp;
        if (resources.Count == 0)
        {
            // Not reachable for an item that was admitted (it parsed then); kept so the item is never dropped silently.
            await QuarantineItemAsync(item, reason, recordCount: 0, ct);
            return 1;
        }

        await EnsureQuarantineAsync(ct);
        await using var session = _store.LightweightSession();
        var ids = Enumerable.Range(0, resources.Count).Select(i => QuarantineIds.For(item.Envelope.ReceiptId, i)).ToArray();
        var recorded = (await session.LoadManyAsync<QuarantinedEvent>(ct, ids)).Select(e => e.Id).ToHashSet();
        var at = DateTimeOffset.UtcNow;
        var kept = new List<QuarantinedResource>();
        for (var index = 0; index < resources.Count; index++)
        {
            if (recorded.Contains(ids[index]))
                continue;
            var res = resources[index];
            // The key as the admit path read it (TOBS-192, TOBS-195): trimmed, so the record names the project the
            // resource was admitted to.
            kept.Add(RejectResource(item, res, index, reason, Project.NormalizeKey(res.Attributes.Get(ResourceKeys.ProjectKey)),
                res.Attributes.Get(ResourceKeys.ServiceName), at));
        }
        if (kept.Count == 0)
            return 0;
        QuarantinePayloads.Enqueue(session, kept);
        await session.SaveChangesAsync(ct);
        foreach (var r in kept)
            LogQuarantinedResource(item.Envelope.ReceiptId, r.Record.ResourceIndex ?? 0, r.Record.RecordCount, r.Record.Reason);
        return kept.Count;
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
