# ADR 0024: Replay chunk-stream ingest: framing, idempotency, limits, retention, and a blob tier that can scale out

* Status: Proposed
* Date: 2026-12-09
* Deciders: scott
* Tracking: TOBS-39

## Context and Problem Statement

ADR 0009 gave the browser session archetype the one non-OTLP front door, and ADR 0010 fixed rrweb capture with a
metadata/blob split, naming "the chunk-stream ingestion path" as most of the build cost. A first version of that path
exists and works end to end. This ADR looks at what it does today, where it is not yet mature, and the options for
maturing it. It decides nothing on its own: every section ends in a recommendation for the deciders.

### What is built today

**The recorder** (`frontend/src/lib/replay/recorder.ts`, shared by the SPA and the Blazor connector) buffers rrweb
events in memory and flushes them every 5 s (`FLUSH_MS`) and on `beforeunload` (with `keepalive`). A chunk is one
JSON body: `{ sessionId, startUrl, userAgent, attributes, events }`, posted with the `X-Tamp-Project-Key` header.
There is no chunk id and no sequence number. On a thrown fetch (network failure) the whole batch is put back in front
of the buffer for the next flush. A `403` stops recording (the project's masking floor was raised mid-session,
TOBS-107). Any other non-2xx answer (`400`, `401`, `413`, `5xx`) is neither retried nor surfaced: that chunk is
gone. Under a persistent network failure the buffer is never capped, so it grows for as long as the tab records.

**The front door** (`POST /ingest/replay`, `src/Tamp.Observer.Api/Program.cs`) is anonymous and keyed by the project
key. It validates the chunk (`ReplayIngest.Validate`: the session id is a UUID, `events` is an array), resolves the
project and its enforcement gate in one round trip, refuses sub-strict masking under enforcement
(`ReplayMaskingPolicy.Refusal`, `src/Tamp.Observer.Api/ReplayMaskingPolicy.cs`), then calls
`ReplayIngest.AcceptAsync` (`src/Tamp.Observer.Api/ReplayIngest.cs`), which:

1. appends the chunk to the blob store,
2. reads the session's metadata (`FindAsync`), or builds a new `ReplaySession` with a fresh document id,
3. increments `ChunkCount`, `EventCount` and `PayloadBytes`, merges the first-write-wins attributes, and stores it.

All of this is synchronous inside the request; the endpoint answers `202 Accepted` afterwards. Replay does not pass
through the raw bucket or the evaluator (ADR 0004); the health page says so (`HealthLogic.ReplayNote`,
`src/Tamp.Observer.Api/HealthLogic.cs`).

**The blob store** is `IReplayBlobStore` (`src/Tamp.Observer.Storage.Abstractions/IReplayStore.cs`) with two
operations, `AppendChunkAsync` and `ReadChunksAsync`. Its only implementation, `FileReplayBlobStore`
(`src/Tamp.Observer.Replay.FileBlob/FileReplayBlobStore.cs`), writes each chunk to its own file under
`<root>/<projectId>/<sessionId>/`, named `<arrival ticks>-<guid>.json`, and reads them back sorted by name, so order
is the server's arrival order. There is no delete and no paged or streamed read.

**The metadata** is a Marten document (`src/Tamp.Observer.Domain/ReplaySession.cs`, stored by
`src/Tamp.Observer.Storage.Postgres/MartenReplaySessionStore.cs`) with a unique index on `(ProjectId, SessionId)`
and an index on `LastEventAtUtc` (`ObserverStoreConfiguration.cs`). `UpsertAsync` is a plain `Store`; there is no
concurrency check.

**The read path** (`GET /api/projects/{id}/sessions/{sessionId}/events`, `Program.cs`) loads every chunk of the session
into memory and concatenates the arrays, in stored order, into one response.

**Deployment.** The Helm chart gives the API a `ReadWriteOnce` PVC for replay (`deploy/helm/tamp-observer/templates/api.yaml`),
pins `replicas: 1` with the `Recreate` strategy, and says why in a comment and in `NOTES.txt`: "replay blobs are on a
ReadWriteOnce PVC and DuckDB runs in-process. Horizontal scale waits on an object-storage blob tier". Compose puts
the blobs on the named volume `observer-replay` (`docker-compose.yml`, TOBS-117).

**Retention.** The evaluator's retention pass (`src/Tamp.Observer.Storage.Postgres/RetentionRunner.cs`) prunes raw
telemetry, the rollup, health events and alert history. Nothing prunes replay sessions or their blobs, and the
retention inventory (`RetentionInventory.cs`) has no replay row. Replay grows without bound. (Since closed by TOBS-126: see the
note under section 6.)

**Limits.** `/ingest/replay` sets no body limit of its own, so Kestrel's default (30,000,000 bytes) applies. The
body is bound whole into a `JsonElement`, then copied again by `GetRawText` and `Encoding.UTF8.GetBytes` before it is
written. The symbol upload already shows the per-request cap pattern (`IHttpMaxRequestBodySizeFeature`,
`src/Tamp.Observer.Api/SymbolUpload.cs`).

> **Note (TOBS-244, code named above that has since changed):** this section describes the code as of the ADR's
> date. Since then `ReplayIngest.AcceptAsync` no longer reads with `FindAsync` and stores with `UpsertAsync`; it
> advances the session through `IReplaySessionStore.AdvanceAsync`, which retries against a concurrent chunk of the
> same session (TOBS-125; both in `src/Tamp.Observer.Storage.Abstractions/IReplayStore.cs`). `IReplayBlobStore`
> gained `DeleteChunkAsync`, `DeleteChunksAsync` and `ListSessionsAsync` (TOBS-125, TOBS-126). `/ingest/replay` has a
> body cap of its own, `OBSERVER_REPLAY_MAX_CHUNK_MB` (`IngestLimits`, `src/Tamp.Observer.Api/IngestLimits.cs`,
> TOBS-125). The recorder sends chunks one at a time, retries a failed one with backoff and holds at most
> `MAX_PENDING_CHUNKS` while delivery fails (`frontend/src/lib/replay/recorder.ts`, TOBS-125).

### Where that falls short

Found by reading the code above; none of these was reproduced against a running stack.

* **Order is arrival order, not capture order.** The 5 s timer does not wait for the previous flush. If flush A is
  slow and fails after flush B has been sent, A's events are requeued and land after B. The events endpoint
  concatenates in that order and does not sort.
* **No idempotency.** A retry after a lost response (the server stored the chunk, the client saw a network error)
  stores the chunk twice: duplicated events in the replay, doubled counts in the list.
* **Lost updates on the metadata.** Two chunks of one session processed concurrently each read the session, increment
  and store it; the last writer wins and the counts come out short. Two concurrent *first* chunks each build a new
  document id; the second save violates the `(ProjectId, SessionId)` unique index and fails with `500`, after its blob
  was already written. The recorder then drops that chunk, but its events are still served by the read path.
  Single-replica traffic makes this rare (one tab rarely has two chunks in flight). Multiple replicas make it normal.
* **No limits or backpressure.** There is no per-chunk cap below 30 MB, no per-session or per-project cap, and no
  signal that tells a recorder to slow down. The recorder's buffer is unbounded on failure. (Abuse limits for a
  public key are ADR 0025's subject. This ADR needs limits for honest senders.)
* **Partial sessions are undefined.** There is no "ended" state, only `LastEventAtUtc`. A session whose first chunk
  (which carries rrweb's full snapshot) is lost cannot be replayed, but is listed as if it could.
* **No retention, and the blobs live where the retention pass cannot reach them** (the API's volume, not the
  evaluator's).
* **The API cannot scale out** while blobs sit on a `ReadWriteOnce` volume.

## Decision Drivers

* **Loss and duplication must be bounded and visible, never silent.** A replay that quietly misses a minute is worse
  than one that shows a gap.
* **The floor stays a filesystem.** `docker compose up` with nothing configured keeps working (ADR 0001 floor-first).
* **Scale-out must be possible without changing the front door's contract** once storage allows it.
* **The firehose stays out of the analytical store** (ADR 0010 section 3, ADR 0005).
* **The masking gate stays in front of every stored byte** (TOBS-107): nothing in this ADR may store a chunk before
  `ReplayMaskingPolicy.Refusal` has passed it.
* **Every limit must also hold against a hostile sender**, because the key is public (ADR 0025).

## Considered Options

The questions are separable, so each has its own options and a recommendation. Section 9 collects the recommendations.

### 1. Chunk framing and ordering

| Option | What it is | Trade-off |
|---|---|---|
| 1a. Arrival order (status quo) | The server orders by when chunks arrive. | Nothing to build. Reorders on retry; gaps are undetectable. |
| 1b. Client sequence | The recorder stamps each chunk with a **segment** (a UUID minted each time the recorder starts, so a page load in the same tab, which keeps the session id in the Blazor connector, starts a new segment) and a **seq** (0, 1, 2 ... within the segment). The server keys the chunk by `(session, segment, seq)`; the read path orders by segment start, then seq. | Small wire change; makes gaps detectable and order exact. Old recorders without the fields fall back to arrival order. |
| 1c. Sort by event timestamp at read time | The read path sorts all events by their rrweb `timestamp`. | No wire change, but it hides gaps, needs the whole session in memory to sort, and relies on the browser clock being monotonic. |

The recorder should also keep at most one flush in flight (serialize flushes), which removes the reordering cause on
the client side; seq then exists to detect gaps and to key idempotency.

**Recommended: 1b, plus serialized flushes.** The fields are optional on the wire, so the change is additive.

### 2. Idempotency, retries, and the metadata race

**Server side.**

| Option | What it is | Trade-off |
|---|---|---|
| 2a. None (status quo) | Every delivery is a new chunk. | Duplicates on retry. |
| 2b. Natural key | The chunk's `(project, session, segment, seq)` is its identity. A **chunk ledger** in Postgres (one small row per chunk: key, bytes, event count, received at) with a unique constraint decides "new or duplicate"; the blob key is derived from the same tuple. A duplicate answers success without counting twice. | One small table. Gives dedupe, gap detection, accurate counts, a manifest for retention, and a list of chunks that does not need the blob store to list anything. |
| 2c. `Idempotency-Key` header | Client sends an opaque key; the server keeps a dedupe table with a TTL. | Generic, but a second identity beside seq, and a table that has to expire. |

Write order for 2b: blob first, then the ledger. The blob write is create-if-absent where the store supports it
(`FileMode.CreateNew` on the filesystem; a conditional put on object storage, which some S3-compatible targets do
not support), otherwise an overwrite of the same key, which is harmless for an honest retry. The ledger insert is the
authority on whether the chunk counts. A crash between the two leaves a blob with no ledger row; the retry rewrites
it and inserts the row, and the retention sweep (section 6) removes any orphan that is never retried.

The session summary must then be updated atomically: either an increment in one statement (an SQL upsert, or Marten's
patch API if the store version supports it), optimistic concurrency with a retry, or summary counts computed from the
ledger when read. Any of these closes the lost-update and duplicate-first-chunk races; **a fix here is a prerequisite
for more than one replica, independent of where blobs live.**

**Client side.** Retry `5xx`, `429` and network failures with exponential backoff and jitter, honouring
`Retry-After`; never retry `400`, `401`, `403` or `413` (stop on `401`/`403`, drop or split on `413`). Bound the
buffer (by events and bytes). When the bound is hit, stop buffering and, once delivery recovers, start a new segment
with a fresh full snapshot (rrweb can take one on demand), so the replay shows a gap rather than garbage.

**Recommended: 2b with an atomic summary update, plus the client retry policy and a bounded buffer.**

### 3. Size limits and backpressure

* **Per-chunk cap.** A configurable cap, applied per request the way `SymbolUpload.cs` does, answering `413`. A
  starting value of a few MiB is suggested; the number needs measuring against real full snapshots, which are the
  largest chunks (strict masking makes them smaller).
* **Per-session cap.** A configurable ceiling on bytes and on duration; beyond it the front door answers with a
  problem body the recorder reads as "stop this session", not as "retry".
* **Per-project quotas and rate limits** are shared with the abuse controls in ADR 0025 and decided there.
* **Backpressure signal.** `429` and `503` with `Retry-After`; the client policy in section 2 obeys it. Without this,
  the only backpressure is dropped requests.
* **The unload flush.** The Fetch standard caps the bytes of in-flight `keepalive` requests at 64 KiB, so a final
  flush larger than that is refused by the browser and lost. Flushing on `visibilitychange` to hidden (as the error
  sink already does, `frontend/src/lib/sink.ts`) keeps the tail small; the final flush should be capped to fit.
* **Memory on the server.** Binding the whole body into a `JsonElement` and copying it twice costs about three times
  the chunk size per request. Options: validate with a forward-only reader over a capped body and write the raw bytes;
  or move the envelope (session, segment, seq, attributes) into headers or a small first part so the events body
  streams straight to the blob. The first keeps the wire format; the second is a breaking change.
* **Compression.** rrweb JSON compresses well, and browsers can gzip a body before sending (`CompressionStream`).
  Accepting `Content-Encoding: gzip` would cut bytes on the wire and help the keepalive limit, at the cost of a
  decompressed-size cap on the server (a compression bomb is otherwise cheap). Worth a spike; not a first step.

**Recommended:** per-chunk and per-session caps with distinct answers, `Retry-After` backpressure, the
`visibilitychange` flush, and the forward-only validation that keeps today's wire format. Compression later.

### 4. Partial sessions

* **Ended is inferred, not announced.** Unload is unreliable, so a session is "live" while chunks arrive and "ended"
  after an idle window since `LastEventAtUtc` (a configurable read-side rule). An optional `final` flag on the last
  chunk of a deliberate `stop()` can end it early; it is a hint, never required.
* **Gaps are shown.** With the ledger (section 2), missing seq numbers are known; the player marks the gap rather than
  jumping silently.
* **Unplayable sessions are labelled.** A segment whose first chunk (with rrweb's full snapshot) never arrived cannot
  be replayed until the next full snapshot. The list should mark such a session "incomplete" instead of opening a
  broken player.
* **Smart capture (ADR 0011)** flushes a rolling buffer when triggered, so a session can begin mid-stream. The ring
  buffer must therefore always begin with a full snapshot (rrweb's periodic checkout), or the first flushed chunk is
  unplayable by construction. This ADR only notes the dependency.

**Recommended:** all four, in that order of value.

### 5. The blob store interface and its implementations

The interface needs, beyond today's append and read:

* **Put by key, create-if-absent, reporting created or existed**, keyed by `(project, session, segment, seq)`.
* **Paged or streamed read** of a session's chunks in order, so a long session is not loaded whole into memory (the
  events endpoint does that today).
* **Delete a session**, for retention and for erasure on request.
* **No listing.** The ledger is the manifest; object-store listing is slow and paged, and the filesystem should not
  be walked to find chunks either.

A key layout of `<project>/<session>/<segment>/<seq>.json` works for both kinds of store.

| Option | What it is | Trade-off |
|---|---|---|
| 5a. Filesystem on a local or `ReadWriteOnce` volume (status quo) | One writer node. | The floor: zero dependencies, works in Compose and air-gapped. Cannot scale out (section 8). |
| 5b. Filesystem on a `ReadWriteMany` volume (NFS and similar) | Shared by several API pods. | Scales without new code, but RWX is not available on every cluster, small-file performance and NFS semantics vary, and volume types like NFS ignore `fsGroup` (the chart's `values.yaml` already warns), so permissions become the operator's problem. |
| 5c. S3-compatible object storage | A bucket per installation; any S3-compatible service, including ones that run inside an enclave. | Stateless API pods, lifecycle rules, scales out. A new dependency and credential (a Secret or workload identity), per-request cost, and many small objects at a 5 s cadence (which argues for larger chunks or compaction later). Conditional put support varies by target, which is why the ledger, not the store, decides duplicates. |
| 5d. Postgres (`bytea` or large objects) | Payload beside the metadata. | Rejected by ADR 0010 section 3 and ADR 0005: the firehose would load the analytical store. |

**Recommended: keep 5a as the floor, add 5c behind the reshaped interface as the scale tier; document 5b as
possible but unsupported.**

### 6. Retention

| Option | What it is | Trade-off |
|---|---|---|
| 6a. A sweep owned by the API | A periodic pass, single-writer across replicas through a Postgres advisory lock (as the health watcher does, `src/Tamp.Observer.Api/HealthWatcher.cs`), that selects sessions whose `LastEventAtUtc` is past the window, deletes their blobs, then their ledger rows and metadata, last. | Deletes a session as a unit; a crash mid-sweep leaves something the next pass finishes. It has to run in the API because the blobs live on the API's volume; the evaluator's `RetentionRunner` cannot reach them. |
| 6b. Object-store lifecycle rules | Expire objects by age under a prefix. | Free to run, but expiry is per object by creation time, so a long session loses its beginning first, and Postgres metadata is not touched. Usable only as a backstop. |
| 6c. Per-environment windows | "QA sessions 7 days, prod 30" (ADR 0012's neutral note). | The right end state; needs the capture-policy surface first. |

The pass should report through the existing retention view (add a replay row to `RetentionInventory` and a window to
`RetentionStatus`) so the Storage and health page shows it like every other type.

**Recommended: 6a with one installation-wide window first, 6c later, 6b optional as a backstop with a longer window.**

> **Note (TOBS-126, implemented ahead of the decision):** 6a with one installation-wide window is built, as the floor
> needed it now. The API runs an hourly pass (`src/Tamp.Observer.Storage.Postgres/ReplayRetention.cs`, hosted by
> `src/Tamp.Observer.Api/ReplayRetentionService.cs`) under a Postgres advisory lock, with
> `OBSERVER_REPLAY_RETENTION_DAYS` (default 30, the raw telemetry default). Two points differ from the option as
> written above:
>
> * **Order is metadata first, then blobs**, not blobs first. There is no ledger yet, so a pass that stops between
>   the steps would otherwise leave metadata listing a session whose payload is gone. Metadata first leaves only
>   orphan blobs, and the same pass removes blobs that have no metadata and whose newest chunk is older than the
>   window. Metadata is deleted in batches of at most 500 sessions per transaction.
> * **The blob store lists sessions** (`IReplayBlobStore.ListSessionsAsync`) to find those orphans, against section
>   5's "no listing". With the ledger of 2b, the ledger becomes the manifest and the listing can go.
>
> Age is the server's receive time on both sides: `ReplaySession.LastEventAtUtc` is stamped by the front door, and
> the file store reads each chunk's arrival from its key. A blob delete removes only chunks received before the
> cutoff, so a chunk that arrives while its session is being removed survives. The status is a
> `ReplayRetentionStatus` document of its own rather than fields on `RetentionStatus`, because the evaluator rewrites
> that document whole on every pass; the retention inventory has a replay row. This ADR stays Proposed.

### 7. Who writes: the API, or the evaluator

| Option | What it is | Trade-off |
|---|---|---|
| 7a. The API writes blob, ledger and summary in the request (status quo shape, with sections 2 and 3 applied) | One hop; the chunk is durable before the answer. | The API does the work, so the API carries the load. |
| 7b. The API spools the chunk to the raw bucket; the evaluator writes it (ADR 0004's shape) | Absorbs bursts; one ingest model for everything. | The raw bucket is sized for telemetry, and replay payloads are far larger (Valkey memory on that tier); the evaluator would have to reach the blob store, which it cannot while blobs sit on the API's volume; replay becomes visible later; two places to fail. |
| 7c. Hybrid | The API writes the blob and ledger row in the request; the evaluator later derives searchable session metadata (clicks, rage clicks, console errors) from the ledger. | Keeps payload durability simple and adds search over replay contents when wanted. |

How chunks link to sessions does not change in any option: the key is `(project, session id)`, the project comes from
the front door's key, and a backend error links to the replay by its `tamp.session.id` attribute
(`CorrelationBuilder.cs` looks the session up by that id).

**Recommended: 7a now; 7c when replay-content search is wanted. Reject 7b for the payload.**

### 8. More than one API replica

What a filesystem blob store on a `ReadWriteOnce` volume implies:

* **`ReadWriteOnce` is one node, not one pod.** Two pods on the same node could both mount it, so `replicas: 2` might
  appear to work when both happen to schedule together. That is neither high availability nor safe, which is why the
  chart pins one replica.
* **No rolling updates.** The `Recreate` strategy means every deploy is a short window in which `/ingest/replay`
  refuses connections. Only the client retry policy (section 2) carries a session across it, so that policy matters
  even with one replica.
* **No failover.** If the node is lost, ingest and replay reads are down until the volume reattaches elsewhere.
* **Sticky routing does not help.** Any chunk of a session can arrive at any replica, and a read needs every chunk.
* **Storage is not the only blocker.** The chart's comment also names DuckDB running inside the API process; an
  installation on the DuckDB tier stays single-replica whatever the blob store is. And the metadata race (section 2)
  must be closed before any second replica writes.

Options once those are dealt with:

* **8a. Scale the API as a whole** on the Postgres or ClickHouse tier with object storage.
* **8b. A separate ingest role:** the same image deployed a second time, serving only `/ingest/*`, stateless with
  object storage, scaled on its own, while the read API stays as it is. It also gives a smaller surface to expose
  publicly if ADR 0025's cross-origin path is used.

**Recommended:** keep the single-replica pin until sections 2 and 5c land; then 8a for the Postgres and ClickHouse
tiers, and consider 8b if ingest load and read load diverge.

### 9. Summary of the recommendations

In order, each step independent of the next:

1. **Correctness, no new dependencies:** segment and seq on the wire (optional), the chunk ledger with dedupe, an
   atomic summary update, serialized flushes, the client retry policy, and a bounded client buffer.
2. **Limits and lifecycle:** per-chunk and per-session caps, `Retry-After` backpressure, the `visibilitychange`
   flush, forward-only validation, partial-session states, and the API-owned retention sweep.
3. **Scale:** the reshaped blob interface, an S3-compatible implementation, and lifting the single-replica pin for
   the Postgres and ClickHouse tiers.

Left open for the deciders: the default numbers (chunk cap, session cap, idle window, retention window), whether to
support RWX volumes at all, and whether compression is worth its server-side cap.

## Consequences

If the recommendations are taken:

### Positive

* A replay is either complete or shows exactly where it is not; duplicates and lost updates stop.
* The floor is unchanged: a filesystem, no new services.
* Object storage removes the storage blocker to scale-out without touching the front door's contract.
* Replay gets a retention window, shown on the Storage and health page like every other type.

### Negative

* One more Postgres table (the ledger) and a sweep the API owns.
* A wire change to the recorder (optional fields), so old recorders get the old, weaker guarantees until updated.
* An object-storage tier is a new dependency to configure, secure and test, and its conditional-write support varies.
* Limits mean some honest sessions will be cut short; the defaults need measuring.

### Neutral

* The DuckDB tier stays single-replica regardless; that is a storage-tier constraint, not a replay one.
* ADR 0011's ring buffer has to start with a full snapshot; noted here, decided there.

## Links

* The front door this matures: ADR 0009 (TOBS-9). The capture technology and split: ADR 0010 (TOBS-10).
* Raw bucket and evaluator split, which replay does not use: ADR 0004 (TOBS-4).
* Storage tiers the blob tier sits beside: ADR 0005 (TOBS-5), ADR 0006 (TOBS-6).
* Rolling buffer and server-triggered capture: ADR 0011 (TOBS-11). Per-environment policy: ADR 0012 (TOBS-12).
* Abuse limits for the public browser key and cross-origin delivery: ADR 0025 (TOBS-105).
* Code: `src/Tamp.Observer.Api/ReplayIngest.cs`, `src/Tamp.Observer.Api/Program.cs` (`/ingest/replay`, session
  events), `src/Tamp.Observer.Replay.FileBlob/FileReplayBlobStore.cs`,
  `src/Tamp.Observer.Storage.Abstractions/IReplayStore.cs`, `frontend/src/lib/replay/recorder.ts`,
  `deploy/helm/tamp-observer/templates/api.yaml`, `docker-compose.yml`.
