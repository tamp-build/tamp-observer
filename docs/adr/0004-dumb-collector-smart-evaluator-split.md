# ADR 0004: Dumb collector, smart .NET evaluator, with a transient raw bucket between them

* Status: Proposed
* Date: 2026-10-01
* Deciders: scott
* Tracking: TOBS-4

## Context and Problem Statement

ADR 0003 fixed that a Go OTel Collector terminates OTLP, proves it is well-formed, lands opaque bytes,
and acks, with no domain logic on that hot path. That leaves the other half of the pipeline unspecified:
where does all the intelligence go, and how does an event get from "landed raw bytes" to "a row in the
store" or "a rejected event with a reason"?

"Well-formed OTLP" says nothing about whether the data is wanted: whether it belongs to a supported
project, whether required fields are present, which Service / Environment / Version it resolves to. That
adjudication needs database access, entity resolution, and caching. It is domain logic, it is stateful,
and in a .NET house it belongs in .NET, not bolted onto the Go pipe.

This ADR decides the shape of the pipeline from the collector's hand-off onward: the seam between
collector and evaluator (the raw bucket), where domain logic lives (the .NET evaluator), the verdicts it
produces, and where rejected events go (quarantine). The storage engines that admitted events land in
are ADR 0005; the write/read abstraction over them is ADR 0006.

## Decision Drivers

* **The hot path must stay dumb (ADR 0003).** Anything the collector does is latency every event pays.
  Domain logic cannot live there without reintroducing the cost we just removed.
* **Domain logic is stateful and .NET-shaped.** Supported-project checks, field validation, and
  Project/Service/Environment/Version resolution all need the database and caches. That is the .NET side.
* **Untrusted input posture.** Everything that lands is well-formed-but-untrusted. The pipeline must be
  able to reject without crashing and without losing the rejected event.
* **Air-gap debuggability.** You cannot attach a live debugger to a customer's air-gapped site. Rejected
  events must be durable, queryable, and carry a reason, or a silent site is uninvestigable.
* **Backpressure without a filing cabinet.** The buffer between a bursty, fast collector and a stateful
  evaluator is a flow shock absorber, not storage. It must be chosen for flow, and it must not let
  events pile up indefinitely.

## Invariants

1. **Every event leaves raw for exactly one of {store, quarantine}.** Nothing lingers in raw. Raw is
   transient by definition; an event is either promoted or rejected, never parked.
2. **The collector stays dumb.** No domain logic migrates back onto the Go path. If something needs
   project context, field semantics, or entity state, it is evaluator work.
3. **A reject is never a crash and never a silent drop.** A rejected or unparseable event becomes a
   verdict that lands it in quarantine with a reason.

## Decision

### 1. The pipeline shape

```
agents -> Go OTel collector (receive + land raw) -> raw bucket (transient)
       -> .NET evaluator (classify / resolve / admit) -> tiered store
                                                   \-> quarantine / archive (rejects)
```

The collector (ADR 0003) lands opaque OTLP bytes plus a minimal envelope into the raw bucket and acks.
The evaluator consumes from the raw bucket. Admitted events are promoted to the store (ADR 0005);
rejected events go to quarantine. Nothing else sits on the hot path.

### 2. The raw bucket is a transient flow buffer, tiered upward-only

The raw bucket is the shock absorber between the bursty collector and the stateful evaluator. It is
chosen for flow, not custody (custody is quarantine's job, below). It is tiered on the same
upward-only principle as the store (ADR 0005), and like the store it is a **config dial behind a
concrete interface**, not a fork: the Go collector lands through a landing exporter, and the .NET
evaluator drains through an `IRawBucketReader` abstraction whose providers are selectable.

* **Floor / default tier (no new infra): a durable file spool.** The Go collector's thin exporter
  writes each event as opaque payload bytes plus a JSON envelope into a spool directory (atomic:
  temp -> fsync -> rename, envelope written last as the completeness marker); the evaluator drains the
  spool in arrival order and deletes on consume. This is what the floor install runs: nothing beyond
  the filesystem, forensic (original bytes on disk), and air-gap friendly. (The originally-sketched
  in-process `System.Threading.Channels` option does not apply once ingestion is a separate Go process,
  and a consumed-and-deleted Postgres "pending" table remains an alternative floor provider.)
* **High tier:** Valkey Streams as a durable fast landing buffer, drained with consumer-group ack
  (`XREADGROUP` / `XACK`). Valkey, not Redis, for the licensing reasons that run through this whole
  project (a drop-in BSD fork with no license gate to audit). Stream IDs are time-ordered, so arrival
  order (which the version sequence depends on, ADR 0008) is preserved by construction.

This subsumes what the handoff doc first described as a separate "buffering tier": there is no separate
buffer stage; the raw bucket **is** the buffer. Keeping it a config tier (not a fork in the code) is why
both the landing exporter (Go) and `IRawBucketReader` (.NET) are provider-selectable, mirroring ADR
0006's storage seams. The floor assembly must not drag in the Valkey client (ADR 0001 invariant); the
Valkey provider lives in its own assembly, loaded only when that tier is dialed on.

### 3. The .NET evaluator owns all domain intelligence

The evaluator consumes from the raw bucket and treats everything in it as well-formed-but-untrusted. It
performs:

* **supported-project check** (reject unknown projects to quarantine; Project is a human-granted trust
  root, so it is never auto-created here, see the entity-model ADR);
* **required-field validation;**
* **Project / Service / Environment / Version resolution and upsert** (Service and Version auto-register
  on first sight; resolution is cached so a Version seen a million times is not a DB round-trip per
  event).

This is the only place domain logic lives. The hot collector path has none of it.

### 4. Three verdicts

The evaluator emits exactly one of:

* **admit**: valid and supported; promote to the store.
* **reject**: invalid or unsupported; send to quarantine with a reason.
* **provision-then-admit**: valid but needs a side effect first (e.g. auto-create the Version), then
  admit. This is the path that makes Service/Version auto-registration work without a human in the loop.

### 5. Quarantine is a separate, durable, queryable custody store

Quarantine is distinct from the raw bucket: raw is transient flow, quarantine is durable custody.
Rejected events sit in quarantine with their reason, inspectable. The baseline implementation is a
Postgres table (with cheap object/file storage as an option for the raw bytes). This is the thing that
makes an air-gapped site you cannot interrogate live still debuggable after the fact.

### 6. One evaluator writes at a time; more evaluators are standbys, not throughput (TOBS-136)

Every evaluator of an installation takes the same session-level Postgres advisory lock on the observer database at
boot and keeps it on a dedicated connection for its whole life. Nothing that writes (the drain, retention, alert
delivery, the Issue short-id backfill) starts until the lock is held. (Schema DDL, and the version-sequence repair
that must run before it, is serialized separately by the startup schema apply, TOBS-152.) A second evaluator pointed at the same
database logs that it is standing by and waits; when the holder stops, or dies and its session ends, the standby takes
the lock and carries on. The holder re-checks its session every few seconds, and if the session is gone it stops with
a failing exit code instead of writing without the lock, so the restart policy brings it back as a standby.

Multiple concurrent evaluators are **not** supported, and the lock says so in code rather than only in the Helm
chart's `replicas: 1`:

* **The floor raw bucket has no claim.** The file spool is read, admitted and then deleted; two evaluators on one
  spool both admit the same event. Making it claimable is a new protocol, for a tier whose whole point is a single
  host.
* **Order comes from one drain.** The version sequence (ADR 0008) is "the order the server first saw versions in",
  which a single drain in arrival order gives by construction. Two drains interleave arbitrarily.
* **Several write paths assume it.** The retention pass and the raw-bucket status singleton are read-modify-write.
  Each could be made safe, but the evaluator is not the bottleneck the ingest tier is (ADR 0003): it batches, and it is
  one process per database. (A Service, Environment, Version or Issue first seen by two evaluators at once is already
  safe: the second collides on its natural-key index, its batch is refused whole, and it is re-projected on the first
  one's entity, TOBS-236 and TOBS-238.)

The paths that allocate numbers are safe on their own anyway, so the window between losing the lock and noticing it,
or a pre-TOBS-136 evaluator still running during an upgrade, cannot break them: the version sequence comes from an
atomic per-Service counter with a unique (ServiceId, Sequence) index behind it (ADR 0008), and Issue short ids from a
locked per-project counter and ledger (TOBS-65).

Scaling the evaluator out, if it is ever needed, is a successor decision: a claimable raw bucket (Valkey consumer
groups already are) and partitioning by Project so each Project has one writer (entity and Issue first sights already
retry on a unique violation). The lock is where that work would start: replace "one writer per database" with "one
writer per partition".

### 7. Verdicts are per resource, quarantine keeps the bytes, and a poison item cannot stall the bucket (TOBS-133)

One landed item is not one sender's request. The collector's `batch` processor merges requests that
arrive within its window, from any number of senders, into one item, so judging the item as a whole let one
sender's bad resource (an unknown project) quarantine another sender's valid data, which that sender had
already been told was accepted. So:

* **The verdict is per resource.** Each resource of an item is admitted or quarantined on its own, with its
  own reason. The admitted resources and the quarantined ones are written as one unit (one sink write, one
  Postgres transaction for the system of record), so an item's whole outcome commits together, and a later
  receipt ledger can wrap that single write. A whole item is quarantined only when it cannot be split: it
  does not parse, holds no resource, or the raw bucket gave up on it.
* **Quarantine keeps the bytes.** A quarantined resource keeps a standalone OTLP payload of the same signal
  holding just that resource, as the sender sent it; a quarantined whole item keeps the item. The bytes sit
  in a Postgres `bytea` table next to the record, under the record's id, pruned by the retention pass by age
  and then by a total size cap (oldest first); the record itself stays. Record ids derive from the receipt,
  so a retried write keeps one record per resource. Removing cross-request batching from the collector was
  the alternative; it was not chosen, because the batch processor is a real throughput win, and other paths
  (an agent's own batching, a relay) can still put several senders' resources into one request.
* **Strings the stores cannot hold are sanitized at ingest**, identically for every tier: U+0000 (refused by
  Postgres `text` and `jsonb`) and unpaired UTF-16 surrogates become U+FFFD while the payload is parsed, and
  each record that had something replaced carries `tamp.sanitized.chars` (how many). An attribute rather
  than a counter, because it travels with the record into every tier, shows on the record a person is
  looking at, and can be counted with an ordinary attribute query; a global counter would say only that it
  happened somewhere.
* **A poison item is quarantined after a bounded number of attempts, on every raw-bucket tier.** A write
  failure is classified: a transient one (the store unreachable, a timeout, a server asking to be retried)
  is retried for as long as it lasts and never counts; any other one counts, the item is retried with an
  exponential backoff (holding back what is behind it, so arrival order holds), and after the limit it is
  quarantined whole with its last error. Valkey counts through the stream's delivery count (which also
  catches an item that kills the evaluator); the file spool counts in memory (a restart starts again, and a
  crash is not counted).

Invariant 1 still holds: every resource of every item ends in exactly one of {store, quarantine}.

### 8. Delivery is at least once; admission is idempotent by receipt (TOBS-134)

Every raw-bucket tier delivers at least once: an item leaves the bucket only when the evaluator acknowledges it, and
it acknowledges only after the admission committed. A crash, a lost connection or a failed acknowledgement in that
gap delivers the item again: on the next drain (a failed acknowledgement, a Valkey entry still pending), or after the
next start (a spool file the evaluator could not delete, TOBS-116). Before this decision the second delivery was
admitted again: its spans and logs were stored twice under fresh ids, and its Issue counts and rollup rows counted it
twice. On the ClickHouse telemetry tier the same happened on every transient ClickHouse error, because the composite
sink commits the Postgres part first and the retry re-projected it.

So admission is made idempotent by receipt, with a processed-receipt ledger in the system of record:

* **The ledger is written in the admission's own transaction.** `observer.observer_admitted_receipt` holds one row
  per raw item admitted, keyed by the envelope's receipt id (the landing exporter gives every collector batch its own
  random 128-bit id, the same on every delivery of that item and on every landing attempt of that batch, see below).
  The system-of-record sink queues the row into the same
  Postgres transaction as the entities, the Issues, the rollup, the alerts and the item's quarantined resources, so
  the ledger holds a receipt exactly when its projection committed. An item's resources are admitted or quarantined
  in that one write (section 7), so one row per item is enough; nothing commits per resource.
* **It is checked before projecting.** The evaluator looks up each batch it reads in one query. An item the ledger
  holds is acknowledged and nothing else; no Issue is read or projected. The ledger's primary key is the backstop: a
  second admission of the same receipt fails its whole transaction, so even a lookup that missed it cannot count it
  twice.
* **On the ClickHouse tier only the ClickHouse write is retried.** The Postgres part of a tiered write records its
  receipt as still owing the telemetry write, and the mark is cleared once ClickHouse has taken it. An item delivered
  again while the mark is set is rebuilt from its bytes on the entities that already exist and written to ClickHouse
  alone: no Issue, Postgres rollup row, alert or entity is written again. ClickHouse drops whatever part of the first
  write did land by its deduplication tokens, which derive from the receipt (TOBS-85). Clearing the mark costs one
  small Postgres update per item on that tier; without it a redelivery long after the write (past ClickHouse's
  deduplication window) would duplicate the telemetry there. A ClickHouse failure that is not transient is retried this
  way up to the poison limit (section 7) and the item is then not quarantined whole, which would record its rejected
  resources twice and claim its admitted ones were never stored: each admitted resource gets one quarantine record,
  with its bytes, saying its telemetry never reached the tier.
* **A tier switched off with writes owed abandons them, the same way (TOBS-206).** The mark means something only while
  the raw bucket can deliver the item again, and the ledger row holds no bytes, so the owed writes are not kept for a
  tier that may return (that would leave the items in the raw bucket, which is transient, not custody, and the ledger
  forgets them after its window anyway). Nor is the telemetry written to Postgres instead: that is the downward move
  ADR 0005 refuses, and the item's Issues and rollup already counted it. An evaluator without the tier logs how many
  receipts owe a write as it starts, quarantines each such item's admitted resources with their bytes as the raw
  bucket delivers it again, and clears the mark; the count of receipts still owing is reported to the Storage and
  health page with every retention pass, which warns while any remain on an evaluator without the tier.
* **It is pruned by the retention pass**, by admission time, after `OBSERVER_ADMISSION_LEDGER_RETENTION_DAYS`
  (default 7). That window has to outlast every way an admitted item can be delivered again: the next drain after a
  failed acknowledgement takes seconds; a spool file the evaluator cannot delete is held and retried in process
  (TOBS-116), and only an evaluator restart reads it again, while the Storage and health page shows the fault. A
  receipt delivered again after its row is gone is admitted again. The row is small (the receipt, a timestamp and a
  flag) and there is one per raw item, not per span, so the window can be raised where a fault may go unattended for
  longer.

**The landing side is at least once too, under the same receipt (TOBS-190).** The landing exporters retry a failed
landing (the collector's standard `retry_on_failure`, bounded by default to about a minute) from a bounded in-memory
`sending_queue`, instead of dropping the batch on the first error. The receipt id is minted once per batch, in front of
the queue and the retry stage, and travels with the batch, so every attempt lands it under that one id. An attempt
whose write took effect but whose reply was lost (a Valkey `XADD` that timed out) and the retry after it therefore leave
two entries with the same receipt, and the ledger admits it once; on the file spool the retry writes the same two file
names and overwrites the first attempt. A persistent queue and queue-side batching are refused by the exporters'
config validation, because a request restored from storage or merged from several would lose its id. A landing that
still fails at the retry bound, or finds the queue full, is dropped and logged by the collector, as before. The id
identifies a batch, not its content: two batches with identical bytes are two receipts and are both admitted, and a
sender that resends a request it already delivered gets its data re-batched under a new receipt, which this ledger does
not catch (see the rejected alternatives).

Rejected alternatives: deriving the receipt id from a hash of the payload, so that a retried landing would match itself
(it would also merge two genuinely identical batches into one admission, and it catches nothing the id minted ahead of
the retry stage does not); deduplicating spans and logs by their content or by OTLP span id (a span id is the sender's
and is not unique across senders or retries, logs have no id at all, and neither covers the Issue counts or the
rollup, which are the real damage); making every write an upsert (it would still re-increment counters, the rollup
and Issue counts are sums by design); and acknowledging before committing (it turns a crash into a lost item).

## Consequences

### Positive

* The latency win from ADR 0003 holds: the hot path stays dumb, and all the expensive, stateful work is
  off it in .NET where the database and caches are.
* The floor install needs nothing but Postgres and a local filesystem: the default raw-bucket tier is the file
  spool of section 2 (`FileSpoolRawBucketReader`, `src/Tamp.Observer.RawBucket.FileSpool/`, fed by the collector's
  `src/collector/rawfileexporter`), and quarantine is a Postgres table. No Valkey until a site dials up. (This line
  once named an in-process channel or a Postgres pending table as the floor; neither was built.)
* Untrusted input is handled honestly: nothing crashes the pipeline, and nothing is dropped silently.
* Air-gapped sites stay investigable through queryable quarantine, which is the only debugging surface
  available when you cannot attach live.

### Negative / accepted costs

* **Two durable stores to reason about (raw and quarantine) beyond the system of record.** Accepted:
  they have genuinely different lifetimes (transient vs custody) and conflating them would either turn
  raw into a filing cabinet or make rejects ephemeral, both of which we explicitly reject.
* **The resolution cache is correctness-sensitive.** Caching Project/Service/Version resolution to avoid
  per-event DB round-trips means cache-invalidation on entity changes is now a real concern the
  evaluator owns. Accepted: the per-event round-trip alternative does not survive ingest volume.
* **One evaluator per database.** A second evaluator is a hot standby, not extra throughput (section 6). Accepted:
  the evaluator batches and is not the scaling bottleneck, and failover is what a second instance is useful for.
* **Idempotency is bounded by the ledger's window** (section 8). A receipt delivered again after the retention pass
  forgot it is admitted again. Accepted: every redelivery path is seconds long except a spool file the evaluator
  cannot delete, which is reported as a fault, and the window is a setting.

### Neutral / future-facing

* The evaluator's standing workloads (e.g. per-Service+Version error-rate baselines for capture
  triggers) attach here but are specified in the capture-policy ADR (TOBS-12), not this one.
* Whether Native AOT helps any evaluator sub-path is not pursued; with Go owning ingestion the hot-path
  AOT question is moot (ADR 0003), and the evaluator is reflection-friendly (Marten) anyway.

## Links

* The dumb collector this complements: ADR 0003 (TOBS-3).
* The tiered store that admitted events land in: storage-tiering ADR (TOBS-5, planned).
* The write/read abstraction that keeps raw-bucket and store tiers a config flag, not a fork: ADR 0006
  (TOBS-6, planned).
* Entity resolution rules (trust-root Project, auto-register Service/Version, dedup/cache): entity-model
  ADR (TOBS-7, planned).
* Standing baseline workloads that ride the evaluator: capture-policy ADR (TOBS-12, planned).
* Originating design note: `docs/holdfast-architecture.md`, "Pipeline", "Raw bucket", "Evaluator",
  "Quarantine / archive".
* The single-writer lock and how to run a standby: `docs/deployment.md`, "One evaluator at a time" (TOBS-136).
* What a redelivery does and the ledger's keep window: `docs/deployment.md`, "Redelivery and the admission ledger"
  (TOBS-134).
