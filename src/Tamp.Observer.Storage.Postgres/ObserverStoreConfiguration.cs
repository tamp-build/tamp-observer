using Marten;
using Tamp.Observer.Domain;

namespace Tamp.Observer.Storage.Postgres;

/// <summary>
/// Configures the Marten <see cref="StoreOptions"/> for the Postgres baseline tier (ADR 0005): the
/// document registrations and the natural-key unique indexes that back the evaluator's
/// upsert-by-natural-key dedup (ADR 0008). This is the per-engine translation for the Postgres
/// provider in the capability-based abstraction (ADR 0006); other tiers get their own configuration.
/// </summary>
public static class ObserverStoreConfiguration
{
    /// <summary>The Postgres schema all observer entity documents live in.</summary>
    public const string SchemaName = "observer";

    /// <summary>
    /// Apply the observer schema (connection, document registrations, indexes) to a Marten
    /// <see cref="StoreOptions"/>.
    /// </summary>
    public static void Configure(StoreOptions options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        options.Connection(connectionString);
        options.DatabaseSchemaName = SchemaName;

        // Project is the trust root: its Key is the unique, human-granted ingestion identity (ADR 0007).
        options.Schema.For<Project>()
            .UniqueIndex(x => x.Key);

        // Service identity is service.name scoped within a Project (ADR 0007). service.namespace
        // participation is still open (ADR 0007 §4), so it is not part of this index yet.
        options.Schema.For<Service>()
            .UniqueIndex(x => x.ProjectId, x => x.ServiceName);

        // Environment is unique by name within a Project (ADR 0007); it is the capture-policy scope.
        options.Schema.For<DeploymentEnvironment>()
            .UniqueIndex(x => x.ProjectId, x => x.Name);

        // Version is unique per-Service by its (free-form) string, and ordered by the server-assigned
        // monotonic Sequence (ADR 0008), which gets its own index for ordered scans. The sequence is unique per Service
        // too (TOBS-136): the counter (VersionSequences) guarantees it, and this index is the backstop that makes a
        // duplicate fail loudly rather than quietly break the order. A database written by concurrent evaluators before
        // the counter existed may hold duplicates, which would stop this index being built: the startup schema apply
        // renumbers them before Marten builds it (ObserverSchema.ApplyAsync, VersionSequences.RenumberDuplicatesAsync).
        options.Schema.For<ServiceVersion>()
            .UniqueIndex(x => x.ServiceId, x => x.VersionString)
            .UniqueIndex(Marten.Schema.UniqueIndexType.Computed, "uq_service_version_sequence", x => x.ServiceId, x => x.Sequence)
            .Index(x => x.Sequence);

        // Area is a per-project managed vocabulary; names are unique within a Project (ADR 0007).
        options.Schema.For<Area>()
            .UniqueIndex(x => x.ProjectId, x => x.Name);

        // Quarantine custody store (ADR 0004 section 5): queryable by receipt and arrival time.
        options.Schema.For<QuarantinedEvent>()
            .Index(x => x.ReceiptId)
            .Index(x => x.QuarantinedAt);

        // Promoted telemetry (ADR 0004 admit path). Indexed for the common slice/correlation reads:
        // by entity (Service, Version), by trace, and by time. ReceivedAt is indexed for retention (TOBS-137): the
        // prune and the oldest-record read key on when a row was received, never on the agent's clock, and use
        // TelemetryRetention.ReceivedAtExpr, the expression of this index. The reads that select one project's spans (in
        // a window, or by fingerprint or session) are served by the indexes TelemetryIndexes builds concurrently (TOBS-201),
        // which Marten's migration is told to leave alone.
        options.Schema.For<IngestedSpan>()
            .Index(x => x.ServiceId)
            .Index(x => x.VersionId)
            .Index(x => x.TraceId)
            .Index(x => x.StartUnixNano)
            .Index(x => x.ReceivedAt)
            .IgnoreIndex(TelemetryIndexes.SpanProjectStartIndex)
            .IgnoreIndex(TelemetryIndexes.SpanProjectReceivedIndex)
            .IgnoreIndex(TelemetryIndexes.SpanFingerprintIndex)
            .IgnoreIndex(TelemetryIndexes.SpanSessionIndex);

        // Logs are also read in received order: live tail follows ReceivedAt (TOBS-150), so a row carrying an old
        // event time still shows when it arrives. A poll is one project's rows, so it walks the (project, received) index
        // (TOBS-188) rather than this one, which every project shares; that one is built concurrently by TelemetryIndexes,
        // as the metric (project, time) index is, and Marten's migration is told to leave it alone. So are the log
        // table's (project, time), fingerprint and session indexes (TOBS-201).
        options.Schema.For<IngestedLog>()
            .Index(x => x.ServiceId)
            .Index(x => x.VersionId)
            .Index(x => x.TraceId)
            .Index(x => x.TimeUnixNano)
            .Index(x => x.ReceivedAt)
            .IgnoreIndex(TelemetryIndexes.LogProjectReceivedIndex)
            .IgnoreIndex(TelemetryIndexes.LogProjectTimeIndex)
            .IgnoreIndex(TelemetryIndexes.LogFingerprintIndex)
            .IgnoreIndex(TelemetryIndexes.LogSessionIndex);

        // Gauge/sum metric points (ADR 0004 admit path, TOBS-43): queried by name over a time window. Both metric reads
        // select one project's points in a window, which the (project, time) index serves (TOBS-167). That one is built
        // concurrently by TelemetryIndexes, not by Marten (whose plain CREATE INDEX would block metric writes for the
        // whole build on an existing install), so Marten's migration is told to leave it alone.
        options.Schema.For<IngestedMetric>()
            .Index(x => x.ServiceId)
            .Index(x => x.Name)
            .Index(x => x.TimeUnixNano)
            .Index(x => x.ReceivedAt)
            .IgnoreIndex(TelemetryIndexes.MetricProjectTimeIndex);

        // Issue model (ADR 0015): one Issue per (Project, Service, Fingerprint); queried by status/recency.
        // Optimistic concurrency (TOBS-73): the evaluator's projection and a human status change both write the whole
        // Issue, so each writes only on top of the version it read and re-reads on a conflict. Without it, a
        // projection that loaded the Issue just before a Resolve/Ignore stored the old status straight back.
        options.Schema.For<Issue>()
            .UniqueIndex(x => x.ProjectId, x => x.ServiceId, x => x.Fingerprint)
            // The short number (TOBS-65) is unique per Project. The counter and ledger guarantee it (IssueShortIds);
            // this index is the backstop that makes a duplicate fail loudly, and serves ISS-n lookups. Issues not yet
            // numbered hold null, which a unique index never treats as a duplicate.
            .UniqueIndex(Marten.Schema.UniqueIndexType.Computed, "uq_issue_short_id", x => x.ProjectId, x => x.ShortId!)
            .Index(x => x.Status)
            .Index(x => x.LastSeenAtUtc)
            .UseOptimisticConcurrency(true);

        // Issue triage (TOBS-26): assignee + Area tags, one document per Issue, apart from the Issue so the
        // evaluator's whole-document projection can never overwrite it. Optimistic concurrency so concurrent edits
        // to one Issue retry rather than lose each other.
        // The issue filter's area: term (TOBS-124) tests the Area tags with containment inside the Issue query, which
        // the GIN index over (data -> 'AreaIds') serves.
        options.Schema.For<IssueTriage>()
            .Index(x => x.ProjectId)
            .GinIndexJsonDataMember(x => x.AreaIds)
            .UseOptimisticConcurrency(true);

        // Installation-wide settings singleton, incl. enforcement posture (ADR 0002).
        options.Schema.For<InstanceSettings>();

        // Notification channel configuration singleton (ADR 0016, TOBS-29): per-channel config, routing matrix,
        // last send-test. Shared by the admin API and the evaluator's live dispatch.
        options.Schema.For<ChannelSettings>();

        // Retention scheduler status singleton (TOBS-33): written by the evaluator after each pass, read by the
        // Storage and health page for keep windows, last purge and next purge.
        options.Schema.For<RetentionStatus>();

        // Replay retention status singleton (TOBS-126): written by the API's replay retention pass, which owns the
        // replay blobs, and read by the same page for the replay row.
        options.Schema.For<ReplayRetentionStatus>();

        // Raw-bucket removal fault singleton (TOBS-116): written by the evaluator when consumed events cannot be
        // removed from the bucket, read by the Storage and health page and the health watcher.
        options.Schema.For<RawBucketStatus>();

        // Native RBAC grants (ADR 0013): looked up by subject.
        options.Schema.For<RoleAssignment>()
            .Index(x => x.SubjectId);

        // Admission list (ADR 0013): pre-registered identities, unique by normalized email.
        options.Schema.For<AllowedIdentity>()
            .UniqueIndex(x => x.Email);

        // Replay session metadata (ADR 0010): one per (Project, client SessionId); listed by recency. The
        // payload firehose is NOT here; it lives in the blob store. Optimistic concurrency so concurrent chunks of one
        // session retry rather than lose each other's counts (TOBS-125).
        options.Schema.For<ReplaySession>()
            .UniqueIndex(x => x.ProjectId, x => x.SessionId)
            .Index(x => x.LastEventAtUtc)
            .UseOptimisticConcurrency(true);

        // Symbol artifacts (ADR 0017): one per (Project, Service, Version, generated file). Explicit index
        // name because the auto-generated one exceeds Postgres's 63-char identifier limit.
        // Every field but the content is duplicated into its own column (TOBS-228). The map is inline in the same
        // jsonb, and Postgres decompresses all of a TOASTed jsonb to read any one field out of it, once per field read:
        // listing a release's maps on every stack-trace view cost about 350 ms per 20 MB map, with no map loaded.
        // With the columns, the listing, the lookups and the unique index never touch the document; only loading a
        // map reads it.
        options.Schema.For<SymbolArtifact>()
            .Duplicate(x => x.ProjectId)
            .Duplicate(x => x.ServiceId)
            .Duplicate(x => x.VersionId)
            .Duplicate(x => x.GeneratedFile)
            .Duplicate(x => x.Bytes)
            .Duplicate(x => x.UploadedAtUtc)
            .Duplicate(x => x.UploadedBy)
            .UniqueIndex(Marten.Schema.UniqueIndexType.Computed, "uq_symbol_artifact", x => x.ProjectId, x => x.ServiceId, x => x.VersionId, x => x.GeneratedFile);
    }
}
