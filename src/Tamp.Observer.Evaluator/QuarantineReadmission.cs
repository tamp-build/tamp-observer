using System.Globalization;
using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Tamp.Observer.Domain;
using Tamp.Observer.RawBucket.Abstractions;
using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;

namespace Tamp.Observer.Evaluator;

/// <summary>
/// What kind of failure a quarantine record's reason names (TOBS-214), read off the reasons the evaluator writes.
/// <para>
/// A tier failure is telemetry that was admitted to the system of record (its entities, Issues and Postgres rollup
/// committed) and never reached the telemetry tier: every such reason starts with
/// <see cref="IngestEvaluator.TelemetryNeverReachedTierPrefix"/>, followed either by
/// <see cref="IngestEvaluator.TierSwitchedOffReason"/> (the evaluator restarted without the tier while the item owed its
/// write, TOBS-206) or by why the raw bucket gave up on the item (the tier refused its write, other than transiently, up
/// to the attempt limit, TOBS-134). Only these can be re-admitted, and only to the telemetry tier.
/// </para>
/// <para>
/// Every other reason is about the content, and the item was never admitted: <c>missing tamp.project.key</c>,
/// <c>unknown project '...'</c> and <c>missing service.name</c> (one resource), <c>unparseable OTLP payload: ...</c> and
/// <c>no resource in payload</c> (a whole item), and a whole item the raw bucket gave up on before it was admitted
/// (<c>failed N times without being consumed ...</c> on the file spool, <c>delivered N times without being consumed
/// ...</c> on Valkey). Their bytes are for replaying through the collector once the cause is fixed, which admits them in
/// full; writing them to the telemetry tier alone would store telemetry no Issue or rollup ever counted. No reason
/// records a redaction failure: redaction gates attributes in place and keeps bytes that do not parse as they landed.
/// </para>
/// </summary>
public static class QuarantineReasons
{
    /// <summary>Telemetry owed to a telemetry tier the evaluator was switched off from (TOBS-206).</summary>
    public const string TierSwitchedOff = "tier-switched-off";

    /// <summary>Telemetry the telemetry tier kept refusing until the raw bucket gave up on its item (TOBS-134).</summary>
    public const string TierGaveUp = "tier-gave-up";

    /// <summary>Anything else: the content was refused, and nothing of it was admitted.</summary>
    public const string Content = "content";

    /// <summary>True when <paramref name="reason"/> is telemetry that never reached the telemetry tier.</summary>
    public static bool IsTierFailure(string reason) =>
        reason.StartsWith(IngestEvaluator.TelemetryNeverReachedTierPrefix, StringComparison.Ordinal);

    /// <summary><see cref="TierSwitchedOff"/>, <see cref="TierGaveUp"/> or <see cref="Content"/>.</summary>
    public static string Classify(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        if (!IsTierFailure(reason))
            return Content;
        return reason.AsSpan(IngestEvaluator.TelemetryNeverReachedTierPrefix.Length)
            .SequenceEqual(IngestEvaluator.TierSwitchedOffReason) ? TierSwitchedOff : TierGaveUp;
    }
}

/// <summary>
/// What a <c>quarantine-readmit</c> run covers (TOBS-214): with <see cref="DryRun"/> nothing is written or removed;
/// <see cref="Since"/> keeps records quarantined at or after it; <see cref="ProjectKey"/> keeps records of that project.
/// </summary>
public sealed record QuarantineReadmitOptions(bool DryRun = false, DateTimeOffset? Since = null, string? ProjectKey = null)
{
    /// <summary>The usage line the one-shot prints when its arguments do not parse.</summary>
    public const string Usage = "quarantine-readmit [--dry-run] [--since <date or ISO 8601 time, UTC unless it says>] [--project <key>]";

    /// <summary>Parse the one-shot's arguments (the ones after its name). False, with <paramref name="error"/> set,
    /// on an unknown flag, a flag without its value, a time that does not parse, or a blank project key.</summary>
    public static bool TryParse(IReadOnlyList<string> args, out QuarantineReadmitOptions options, out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);
        options = new QuarantineReadmitOptions();
        error = null;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--dry-run":
                    options = options with { DryRun = true };
                    break;
                case "--since":
                    if (i + 1 >= args.Count
                        || !DateTimeOffset.TryParse(args[++i], CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var since))
                    {
                        error = "--since needs a date or an ISO 8601 time, such as 2026-12-01 or 2026-12-01T08:00:00Z";
                        return false;
                    }
                    options = options with { Since = since };
                    break;
                case "--project":
                    // Trimmed as every project key is (TOBS-192); a blank one names no project.
                    if (i + 1 >= args.Count || Project.NormalizeKey(args[++i]) is not { } key)
                    {
                        error = "--project needs a project key";
                        return false;
                    }
                    options = options with { ProjectKey = key };
                    break;
                default:
                    error = $"unknown argument '{args[i]}'";
                    return false;
            }
        }
        return true;
    }
}

/// <summary>What became of one receipt's quarantined resources of one project in a re-admission run (TOBS-214).</summary>
public enum ReadmitOutcome
{
    /// <summary>Written to the telemetry tier, and the quarantine records removed.</summary>
    Readmitted,

    /// <summary>A dry run: would be written to the telemetry tier.</summary>
    WouldReadmit,

    /// <summary>The telemetry tier already holds this receipt's rows for the project (its first write got that far, or
    /// an earlier run wrote them and stopped before removing the records): nothing is written, and the records are
    /// removed (in a dry run, would be).</summary>
    AlreadyInTier,

    /// <summary>The project no longer exists, so its entities cannot be resolved. Left in quarantine.</summary>
    ProjectGone,

    /// <summary>The bytes were removed by the quarantine payload retention. Left in quarantine.</summary>
    BytesGone,

    /// <summary>The kept bytes do not hold one resource of the record's signal, or the record is for a whole item.
    /// Left in quarantine.</summary>
    Unreadable,
}

/// <summary>One receipt's quarantined resources of one project, what kind of failure quarantined them
/// (<see cref="QuarantineReasons"/>), and what the run did with them.</summary>
public sealed record ReadmitGroup(
    string ReceiptId, string? ProjectKey, string Signal, string Category, int Resources, int Records, ReadmitOutcome Outcome);

/// <summary>The result of a re-admission run (TOBS-214): every tier-failure group it found, and how many records within
/// the same filters it left alone because they were quarantined for their content.</summary>
public sealed record QuarantineReadmitReport(bool DryRun, IReadOnlyList<ReadmitGroup> Groups, long ContentRecordsLeft)
{
    /// <summary>The records the run wrote to the telemetry tier (in a dry run, would have).</summary>
    public int RecordsReadmitted =>
        Groups.Where(g => g.Outcome is ReadmitOutcome.Readmitted or ReadmitOutcome.WouldReadmit).Sum(g => g.Resources);

    /// <summary>The lines the one-shot prints: one per group, then the totals per category and outcome.</summary>
    public IEnumerable<string> Lines()
    {
        var verb = DryRun ? "would " : "";
        foreach (var g in Groups)
            yield return string.Create(CultureInfo.InvariantCulture,
                $"{Describe(g.Outcome, DryRun)}: receipt {g.ReceiptId}, project '{g.ProjectKey}', {g.Signal}, "
                + $"{g.Resources} resource(s), {g.Records} record(s) [{g.Category}]");
        foreach (var category in new[] { QuarantineReasons.TierSwitchedOff, QuarantineReasons.TierGaveUp })
        {
            var of = Groups.Where(g => g.Category == category).ToList();
            if (of.Count == 0)
                continue;
            yield return string.Create(CultureInfo.InvariantCulture,
                $"{category}: {verb}re-admit {Count(of, ReadmitOutcome.Readmitted, ReadmitOutcome.WouldReadmit)} resource(s), "
                + $"{verb}remove {Count(of, ReadmitOutcome.AlreadyInTier)} already in the tier, "
                + $"left {Count(of, ReadmitOutcome.ProjectGone, ReadmitOutcome.BytesGone, ReadmitOutcome.Unreadable)} in quarantine");
        }
        yield return string.Create(CultureInfo.InvariantCulture,
            $"quarantine-readmit{(DryRun ? " (dry run)" : "")}: {verb}re-admit {RecordsReadmitted} quarantined resource(s) "
            + $"into the telemetry tier; {ContentRecordsLeft} record(s) quarantined for their content are not re-admitted");
    }

    private static int Count(IEnumerable<ReadmitGroup> groups, params ReadmitOutcome[] outcomes) =>
        groups.Where(g => outcomes.Contains(g.Outcome)).Sum(g => g.Resources);

    private static string Describe(ReadmitOutcome outcome, bool dryRun) => outcome switch
    {
        ReadmitOutcome.Readmitted => "re-admitted",
        ReadmitOutcome.WouldReadmit => "would re-admit",
        ReadmitOutcome.AlreadyInTier => dryRun ? "already in the tier, would remove the record(s)" : "already in the tier, removed the record(s)",
        ReadmitOutcome.ProjectGone => "left: the project no longer exists",
        ReadmitOutcome.BytesGone => "left: the bytes are no longer kept",
        _ => "left: the kept bytes cannot be read back",
    };
}

/// <summary>
/// Re-admits into the telemetry tier the telemetry quarantined because it never reached it (TOBS-214, ADR 0004
/// section 8): the quarantine records whose reason is a tier failure (<see cref="QuarantineReasons"/>), never those
/// quarantined for their content.
/// <para>
/// Each receipt's records are taken a project at a time. The kept bytes (a standalone payload per resource) are parsed
/// and their telemetry built as the evaluator builds the telemetry a receipt still owes the tier
/// (<see cref="IngestEvaluator.ReadmitTelemetryAsync"/>): spans, logs and the tier's copy of the rollup, on the entities
/// the admission created, written to <paramref name="tier"/> alone. Nothing is written to the system of record, whose
/// Issues and rollup counted this telemetry at admission, and the admission ledger is not touched: the receipt already
/// reads as admitted, which is what keeps a redelivery of its item from counting anything again. Once the tier has
/// taken a group, its records and bytes are removed in one Postgres transaction.
/// </para>
/// <para>
/// A second run re-admits nothing, as the records are gone. A run interrupted between the tier write and the removal
/// does not write twice: before writing, it asks the tier which receipts it holds rows for (<paramref name="landed"/>),
/// and a group whose rows are there is only removed from quarantine. The same check covers a first write that landed
/// before the item was quarantined, which the tier's insert deduplication remembers only briefly. Each group's write
/// also carries its own deduplication id, so a retry soon after one that landed is dropped by the tier as well. A run
/// that writes holds a Postgres advisory lock for its length, so a second one started meanwhile is refused rather than
/// writing the same receipts.
/// </para>
/// </summary>
/// <param name="store">The system of record: the quarantine records, the projects and their entities.</param>
/// <param name="connectionString">The same database, for the kept bytes.</param>
/// <param name="tier">The telemetry tier's own sink (not the tiered composite, which would confirm in the ledger).</param>
/// <param name="landed">The (receipt, project) pairs among the receipts given, with their received times, that the
/// tier holds span or log rows for.</param>
/// <param name="clockSkew">As the evaluator's (TOBS-156), so the rollup buckets match the ones admission used.</param>
public sealed class QuarantineReadmission(
    IDocumentStore store,
    string connectionString,
    IEventSink tier,
    Func<IReadOnlyCollection<(string ReceiptId, DateTimeOffset ReceivedAt)>, CancellationToken, Task<IReadOnlySet<(string ReceiptId, Guid ProjectId)>>> landed,
    ClockSkewTolerance? clockSkew = null)
{
    // Groups handled per round: one read of their bytes and one question to the tier.
    private const int Round = 200;

    // Held for a run that writes (TOBS-214), so two runs at once cannot both find a receipt missing from the tier and
    // both write it. Session-level: released at the end of the run, and by Postgres if the process dies.
    private const long RunLockKey = 0x746F62735F726D31; // "tobs_rm1"

    private readonly IngestEvaluator _evaluator =
        new(store, NoRawBucket.Instance, tier, NullLogger<IngestEvaluator>.Instance, clockSkew);

    /// <summary>Re-admit what <paramref name="options"/> selects, or with <see cref="QuarantineReadmitOptions.DryRun"/>
    /// only say what would be.</summary>
    public async Task<QuarantineReadmitReport> RunAsync(QuarantineReadmitOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        await using var runLock = options.DryRun ? null : await TakeRunLockAsync(ct);
        if (!options.DryRun)
            await QuarantinePayloadSchema.EnsureAsync(connectionString, ct);

        List<QuarantinedEvent> records;
        long contentLeft;
        await using (var q = store.QuerySession())
        {
            var prefix = IngestEvaluator.TelemetryNeverReachedTierPrefix;
            records = (await Filtered(q, options).Where(e => e.Reason.StartsWith(prefix)).ToListAsync(ct)).ToList();
            contentLeft = await Filtered(q, options).Where(e => !e.Reason.StartsWith(prefix)).LongCountAsync(ct);
        }
        // Belt and braces over the database's own prefix match.
        records = records.Where(r => QuarantineReasons.IsTierFailure(r.Reason)).ToList();

        var groups = new List<ReadmitGroup>();
        // A record for a whole item is written only for an item that did not parse; there is nothing to re-admit.
        foreach (var whole in records.Where(r => r.ResourceIndex is null))
            groups.Add(new ReadmitGroup(whole.ReceiptId, whole.ClaimedProjectKey, whole.Signal,
                QuarantineReasons.Classify(whole.Reason), 1, whole.RecordCount, ReadmitOutcome.Unreadable));

        var byGroup = records.Where(r => r.ResourceIndex is not null)
            .GroupBy(r => (r.ReceiptId, r.ClaimedProjectKey))
            .Select(g => g.OrderBy(r => r.ResourceIndex).ToList())
            .OrderBy(g => g[0].QuarantinedAt).ThenBy(g => g[0].ReceiptId, StringComparer.Ordinal)
            .ToList();
        var projects = await ProjectsAsync(byGroup.Select(g => g[0].ClaimedProjectKey), ct);

        foreach (var round in byGroup.Chunk(Round))
        {
            var payloads = await QuarantinePayloads.ReadManyAsync(
                connectionString, round.SelectMany(g => g).Select(r => r.Id).ToArray(), ct);
            var inTier = await landed(round.Select(g => (g[0].ReceiptId, g[0].ReceivedAt)).ToArray(), ct);
            foreach (var group in round)
                groups.AddRange(await HandleAsync(group, projects, payloads, inTier, options.DryRun, ct));
        }
        return new QuarantineReadmitReport(options.DryRun, groups, contentLeft);
    }

    // Unpooled and unlocked on release (HeldAdvisoryLock), so the lock never outlives the run in a pooled session.
    private async Task<HeldAdvisoryLock> TakeRunLockAsync(CancellationToken ct)
    {
        var held = new HeldAdvisoryLock(connectionString, RunLockKey);
        if ((await held.TryHoldAsync(ct)).Held)
            return held;
        await held.DisposeAsync();
        throw new ReadmitInProgressException();
    }

    private static IQueryable<QuarantinedEvent> Filtered(IQuerySession q, QuarantineReadmitOptions options)
    {
        IQueryable<QuarantinedEvent> query = q.Query<QuarantinedEvent>();
        if (options.Since is { } since)
            query = query.Where(e => e.QuarantinedAt >= since);
        if (options.ProjectKey is { } key)
            query = query.Where(e => e.ClaimedProjectKey == key);
        return query;
    }

    private async Task<Dictionary<string, Project>> ProjectsAsync(IEnumerable<string?> keys, CancellationToken ct)
    {
        var wanted = keys.OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (wanted.Length == 0)
            return new Dictionary<string, Project>(StringComparer.Ordinal);
        await using var q = store.QuerySession();
        return (await q.Query<Project>().Where(p => wanted.Contains(p.Key)).ToListAsync(ct))
            .ToDictionary(p => p.Key, StringComparer.Ordinal);
    }

    // One receipt's records of one project: what is left in quarantine, and what is re-admitted or found in the tier.
    private async Task<List<ReadmitGroup>> HandleAsync(
        List<QuarantinedEvent> records, Dictionary<string, Project> projects, IReadOnlyDictionary<Guid, QuarantinePayload> payloads,
        IReadOnlySet<(string ReceiptId, Guid ProjectId)> inTier, bool dryRun, CancellationToken ct)
    {
        var first = records[0];
        var outcomes = new List<ReadmitGroup>();
        ReadmitGroup Group(IReadOnlyCollection<QuarantinedEvent> of, ReadmitOutcome outcome) => new(
            first.ReceiptId, first.ClaimedProjectKey, first.Signal, QuarantineReasons.Classify(first.Reason),
            of.Count, of.Sum(r => r.RecordCount), outcome);

        // Bytes past the payload retention cannot come back; those records stay until the record retention removes them.
        var gone = records.Where(r => !payloads.ContainsKey(r.Id)).ToList();
        if (gone.Count > 0)
            outcomes.Add(Group(gone, ReadmitOutcome.BytesGone));
        var kept = records.Where(r => payloads.ContainsKey(r.Id)).ToList();
        if (kept.Count == 0)
            return outcomes;

        if (first.ClaimedProjectKey is not { } key || !projects.TryGetValue(key, out var project))
        {
            outcomes.Add(Group(kept, ReadmitOutcome.ProjectGone));
            return outcomes;
        }

        if (inTier.Contains((first.ReceiptId, project.Id)))
        {
            if (!dryRun)
                await RemoveAsync(kept, ct);
            outcomes.Add(Group(kept, ReadmitOutcome.AlreadyInTier));
            return outcomes;
        }

        // Each kept payload is a standalone one holding just its resource (TOBS-133).
        var readable = new List<(QuarantinedEvent Record, ParsedResource Resource)>(kept.Count);
        var unreadable = new List<QuarantinedEvent>();
        foreach (var r in kept)
        {
            var parsed = Parse(r.Signal, payloads[r.Id].Payload);
            if (parsed is { Count: 1 })
                readable.Add((r, parsed[0]));
            else
                unreadable.Add(r);
        }
        if (unreadable.Count > 0)
            outcomes.Add(Group(unreadable, ReadmitOutcome.Unreadable));
        if (readable.Count == 0)
            return outcomes;

        if (dryRun)
        {
            outcomes.Add(Group(readable.Select(r => r.Record).ToList(), ReadmitOutcome.WouldReadmit));
            return outcomes;
        }

        var envelope = new RawEnvelope
        {
            ReceiptId = first.ReceiptId, ReceivedAt = first.ReceivedAt, Source = first.Source, Signal = first.Signal,
        };
        var written = await _evaluator.ReadmitTelemetryAsync(
            envelope, readable.Select(r => r.Resource).ToList(), BatchId(first.ReceiptId, project.Id), ct);
        var done = written.Select(i => readable[i].Record).ToList();
        if (done.Count > 0)
        {
            await RemoveAsync(done, ct);
            outcomes.Add(Group(done, ReadmitOutcome.Readmitted));
        }
        // Not reachable for a resource that was admitted once (its project resolves, and it named a service then).
        var left = readable.Select(r => r.Record).Except(done).ToList();
        if (left.Count > 0)
            outcomes.Add(Group(left, ReadmitOutcome.ProjectGone));
        return outcomes;
    }

    /// <summary>Why the one-shot refuses to run on an evaluator whose sink dial (<see cref="TierDials.SinkVariable"/>) reads
    /// <paramref name="sinkTier"/>, or null when it has the ClickHouse telemetry tier to re-admit into. Without it there
    /// is nowhere to put the telemetry: it is never written to Postgres instead (tier moves are upward only, ADR 0005).
    /// </summary>
    public static string? Refusal(string sinkTier) => sinkTier == "clickhouse"
        ? null
        : $"this evaluator is configured without the ClickHouse telemetry tier ({TierDials.SinkVariable}={sinkTier}), so there is "
            + "no tier to re-admit into; quarantined telemetry is never written to Postgres (tier moves are upward only)";

    /// <summary>The id a group's telemetry tier write carries (the tier derives its deduplication tokens from it): its
    /// own, apart from the original admission's, which covered every project of the receipt in one write.</summary>
    public static string BatchId(string receiptId, Guid projectId) =>
        string.Create(CultureInfo.InvariantCulture, $"readmit:{receiptId}:{projectId:N}");

    private static IReadOnlyList<ParsedResource>? Parse(string signal, byte[] payload)
    {
        try
        {
            return OtlpParser.Parse(signal, payload);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private async Task RemoveAsync(IReadOnlyCollection<QuarantinedEvent> records, CancellationToken ct)
    {
        await using var session = store.LightweightSession();
        QuarantinePayloads.Remove(session, records.Select(r => r.Id).ToArray());
        await session.SaveChangesAsync(ct);
    }

    // The evaluator here only builds and writes telemetry; it never drains.
    private sealed class NoRawBucket : IRawBucketReader
    {
        public static readonly NoRawBucket Instance = new();

        public Task<IReadOnlyList<RawBucketItem>> ReadReadyAsync(int maxItems, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<RawBucketItem>>([]);

        public Task AcknowledgeAsync(RawBucketItem item, CancellationToken ct = default) => Task.CompletedTask;
    }
}

/// <summary>Another re-admission run is writing to the same database (TOBS-214); this one wrote nothing.</summary>
public sealed class ReadmitInProgressException()
    : InvalidOperationException("another quarantine-readmit run is in progress on this database; run it again once that one ends");
