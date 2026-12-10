# Deployment

tamp-observer ships a single-host Docker Compose stack that scales by dialing tiers up, not by rewriting the
deployment (ADR 0001 floor-first; ADR 0005 storage tiering; ADR 0004 raw-bucket tier). The floor is `.NET +
Postgres + the Go collector`; every higher tier is additive and independently omittable.

## Quick start (the floor)

```
docker compose up --build
docker compose run --rm evaluator create-project my-app              # create a trust-root Project (ADR 0007)
docker compose run --rm evaluator allow-user dev@tamp.local admin    # admit the first user (ADR 0013)
```

Sign-in is external (ADR 0013) and admission is an explicit list: a signed-in identity whose email is not on it
sees "Not on the admission list". `allow-user <email> [viewer|editor|admin]` adds one (the role defaults to
viewer); the bundled Dex dev user is `dev@tamp.local` (see [Authentication](#authentication)). Admit your first
admin this way; further users can then be managed under **Users & roles**.

Then point your app's OTLP exporter at `localhost:4317` (gRPC) or `:4318` (HTTP) and open `http://localhost:8080`.
Telemetry must carry a `tamp.project.key` resource attribute matching the Project key, or it is quarantined,
not admitted (ADR 0004/0007). Each resource is judged on its own, so one sender's bad resource never takes
another's data with it; see [Quarantine and poison items](#quarantine-and-poison-items).

The collector ports are published on `127.0.0.1` only and ingest is unauthenticated until you set a token. To
accept OTLP from another host, read [Ingest authentication](#ingest-authentication) first.

### Session replay (rrweb)

The observer UI can record its own sessions with rrweb (at the strict masking level) and ship them to the replay
front door, under the project named by `OBSERVER_SELF_PROJECT` (default `tamp-observer`). It records only when the
API's own telemetry is turned on (`OBSERVER_SELF_OTLP`, or `OBSERVER_SELF_OTLP_HTTP` for the browser relay alone);
otherwise the UI records nothing. To try it, create that project, set `OBSERVER_SELF_OTLP` for the api (in compose,
`OBSERVER_SELF_OTLP=http://collector:4317` in `.env`; in the chart, `api.selfTelemetry.enabled`), then open the app,
sign in, and use the **Session replay** panel to list and play sessions:

```
docker compose run --rm evaluator create-project tamp-observer "tamp-observer"
```

Replay metadata lives in Postgres; the DOM-event firehose is stored as a blob under `OBSERVER_REPLAY_BLOB`
(a filesystem path by default). Consent and smart-capture (ADR 0011) are not wired yet.

#### Replay retention

The API removes replay sessions whose last chunk arrived more than `OBSERVER_REPLAY_RETENTION_DAYS` ago (default 30,
the same as raw telemetry), once an hour (TOBS-126). Age is the time the server received each chunk, never a time the
browser stated, so a session that is still receiving chunks is kept however long ago it started. The pass runs in the
API, not in the evaluator's retention pass, because the blobs are on the API's volume (ADR 0024 section 6); with more
than one API replica, a Postgres advisory lock lets one of them run it at a time.

Each pass removes session metadata first, in batches of at most 500 sessions per transaction, and then those
sessions' blobs. A pass that stops in between leaves only blobs with no metadata, never a listed session whose
recording is gone, and every pass also removes such orphan blobs once their newest chunk is older than the window. A
blob with no metadata whose chunk is recent is a chunk still being recorded, and is kept.

The Storage & health page lists replay in the retention section as "Session replay (metadata + blobs)": its keep
window, its size (the metadata table plus the payload bytes its sessions recorded, not a reading of the volume), its
oldest session by last chunk, and a warning when the last replay pass failed or none ran for two hours.
`OBSERVER_REPLAY_RETENTION_ENABLED=0` turns the pass off, and the replay volume then grows without bound. In the
chart these are `api.replayBlob.retentionDays` (empty follows `evaluator.retention.telemetryDays`) and
`api.replayBlob.retentionEnabled`:

```
helm upgrade --install observer deploy/helm/tamp-observer --set api.replayBlob.retentionDays=14
```

#### Browser ingest limits

The two browser front doors have explicit caps (TOBS-125). Each is read once at startup; a missing or invalid value
falls back to the default, so a typo never fails startup.

* **Replay chunks** (`POST /ingest/replay`): `OBSERVER_REPLAY_MAX_CHUNK_MB` (default 16, 1 to 256). A chunk over the
  cap is refused with **413** and a problem body that states the limit, before anything is stored; one that
  declares its length is refused before the body is read, and one sent without a length as soon as it passes the
  cap. The largest chunks are the first ones of a page (rrweb's full snapshot), so raise the cap rather than lower it
  if pages with large inline styles or many nodes are refused. The recorder does not retry a 413: it drops that
  chunk and counts it.
* **Browser telemetry** (`POST /ingest/client`): the batch body is capped by `OBSERVER_CLIENT_MAX_BATCH_KB` (default
  1024) and the number of events in it by `OBSERVER_CLIENT_MAX_EVENTS` (default 100); either over the cap is refused
  with **413**. The SPA and the Blazor connector send at most 25 events a batch. A string in a batch longer than
  `OBSERVER_CLIENT_MAX_FIELD_CHARS` (default 16384: an event's message, stack, URL, kind or level, and the batch's
  session id and user agent) is cut to the cap, ending in an ellipsis, and the batch is still accepted, so one long
  stack never costs the errors around it.

A proxy or ingress in front of the API needs a body limit at least as large as the replay cap; the chart's nginx
ingress follows the larger of the replay and source-map caps (see "Source-map limits"). In the chart these are
`api.ingest.replayMaxChunkMb`, `api.ingest.clientMaxBatchKb`, `api.ingest.clientMaxEvents` and
`api.ingest.clientMaxFieldChars`; in compose, set the variables in `.env`.

Concurrent chunks of one session are each counted once: the session's metadata is versioned and a chunk that loses
a race is recounted on top of the winner. If a session stays contended past the retry bound, the chunk is refused
with **503** and `Retry-After: 1`, and nothing is kept for it. The recorder retries network failures, `408`, `429`
and `5xx` with capped exponential backoff (honouring `Retry-After`), sends one chunk at a time in capture order, and
keeps at most two minutes of undelivered chunks while delivery fails, dropping the oldest and counting them.

The floor is Postgres-only: no Valkey, no ClickHouse. The collector lands OTLP to a file spool, the evaluator
drains it to Postgres, and the API serves both the read interface and the built Svelte SPA (ADR 0014) from one
container.

### The spool volume and its permissions

The file spool is the `observer-spool` named volume, shared by the collector (writes, renames) and the evaluator
(reads, deletes). Neither runs as root: the collector is uid 65532 and the evaluator uid 1654. Docker creates a
named volume root-owned `0755`, which neither could write, so a one-shot `spool-init` service (busybox, root, no
network, only the `CHOWN` and `FSETID` capabilities) runs before both on every `up` and sets the volume to
`root:10001` mode `2770`. The collector and evaluator join group 10001 through `group_add`, and the setgid bit keeps
every file in the spool in that group. Nothing runs as root after `spool-init` exits.

This needs no manual step, and it repairs a spool volume left root-owned by an older release on the next `up`;
events already waiting in it are drained as normal. The group id is set once, as `x-spool-gid` at the top of
`docker-compose.yml`. If you mount your own directory as the spool, `spool-init` applies the same owner and mode to
it.

Two build targets guard this: `ComposeLint` (every PR) resolves the stack alone and with each overlay and fails if
any service mounting the spool does not wait for `spool-init` or does not join its group, and `ComposeSmoke`
(nightly) installs the whole floor as a first install would: it builds the images, starts every service under its own
project name from a root-owned spool volume, creates a project and admits the dev user with the evaluator one-shots,
signs in at the bundled Dex with the authorization code flow the UI uses, sends one OTLP span and one log, reads both
back through the api as that user, and checks the log reached Postgres and left the spool empty. It prints how long
each step took (TOBS-229):

```
dotnet run --project build -- ComposeLint
dotnet run --project build -- ComposeSmoke
```

`ComposeSmoke` uses the project `tobs-smoke` and the loopback ports 34318 (collector), 38080 (api) and 35556 (Dex)
(`--compose-smoke-project`, `--compose-smoke-otlp-port`, `--compose-smoke-api-port`, `--compose-smoke-dex-port`), so it
runs beside a stack already on the default ports. Inside its project the api reaches the smoke's own Dex as
`id.localhost`, the issuer name, instead of through the host. `--compose-smoke-no-cache` builds without the layer cache,
to time a first build. `ComposeSmokeTeardown` runs after it whether it passed, failed or was interrupted, and removes
its containers, volumes and built images; after Ctrl+C it has Tamp's shutdown grace period (`--shutdown-timeout`,
default 10 s), and anything a forced exit leaves behind is removed when the next `ComposeSmoke` starts. If the collector
log shows `rawfile: land payload: ... permission denied`, the spool is not writable: check that `spool-init` exited 0
(`docker compose ps -a`).

The evaluator keeps the spool clean of orphans: an envelope whose payload is gone, a payload no envelope refers to,
and a `.tmp` file the collector abandoned mid-write. Each is removed once its last write is older than the grace
period, `OBSERVER_SPOOL_ORPHAN_GRACE_SEC` on the evaluator (default 600, at least 60). The collector writes a pair
within moments, so nothing still being written is ever old enough. Removed orphans are counted on the Evaluator stage
of the Storage and health page. An orphan the evaluator cannot remove, or a spool file it cannot read, degrades the
page and raises a `raw-bucket-fault` health event; the rest of the spool keeps draining either way.

#### Replay masking and enforcement

Masking is client-side, at record time, before any chunk ships (ADR 0010 section 5). The recorder has three
levels:

* `strict`: every visible character of page text and HTML comments is replaced by `*`; images, video, audio,
  canvas, SVG and iframes are replaced by placeholders; console breadcrumb text is masked; all inputs are masked.
  Attributes are an allowlist: only those replay needs for layout survive (`class`, `id`, `style`, keyword and
  numeric layout attributes, boolean state, ARIA state), each only in its expected shape; every other attribute
  value is masked, URL-valued attributes (`src`, `srcset`, `action`, `poster` and the like) are removed, and a link's
  `href` keeps only its origin. Every URL in recorded CSS (inline styles, stylesheets, `@import`, `@font-face`) is
  replaced by an empty data URI, so the replay viewer fetches nothing the page named. The page URL and network rows
  record each path segment masked (`/*********/********`). The only hard guarantee.
* `default`: all inputs masked; page text, text-bearing attributes and console text scrubbed of pattern-matched
  PII (emails, long numbers, tokens, secret-shaped values). Best effort: it misses names and anything that is not
  text.
* `inputs`: input values masked; page text and images recorded as they are.

Pages can mask more with the `tamp-mask` (text masked), `tamp-block` (element replaced by a placeholder) and
`tamp-ignore` (input events not recorded) classes, at any level. Canvas recording and network bodies and headers are
never recorded. Each session states the level it was recorded at (`tamp.masking.level`).

Masking below strict is a loosening under the enforcement mode (ADR 0002). For each project the front door answers
`GET /ingest/replay/policy` (anonymous, keyed by the `X-Tamp-Project-Key` header like `/ingest/replay`):

```json
{ "minimumMaskingLevel": "strict", "enforced": true }
```

`strict` / `true` when the project's effective mode is enforcing (its own override, the instance mode, or a locked
instance floor a project cannot lower), otherwise `inputs` / `false`. The recorder reads it before it records and
records at the stricter of that and the level it was configured with; if it cannot read it, it records at strict.
Under enforcement `POST /ingest/replay` also refuses, with `403` and a problem body, any chunk that does not state
`tamp.masking.level = strict` (a lower level, an unknown one, or none), so a client that ignores the policy cannot
store a weaker replay. Advisory accepts every chunk, as before.

The observer UI records its own sessions at `strict` whatever the policy says: what it renders is other projects'
telemetry, and a replay of it would copy that data into the UI's own project, outside the source project's access and
masking policy. The Blazor connector defaults to `default` and takes a `MaskingLevel` option; see its README.

### Backfilling the rollup

The series charts (sparklines, error-rate series, occurrence histograms) are served from a time-bucketed rollup
the evaluator maintains as it admits telemetry. Telemetry stored before that rollup existed is folded in by an
evaluator one-shot:

```
docker compose run --rm evaluator rollup-backfill
```

It never touches the live rollup. It writes into separate backfill tables, which every series read adds to the
live rollup, and it only writes what the live rollup has not already counted, so:

* it is idempotent: each run rebuilds the backfill tables from scratch, so running it twice gives exactly the
  same series as running it once, and a window that is part backfilled and part live comes out the same as a
  clean run;
* it is safe to run while the evaluator is admitting, and telemetry admitted after a run is never counted twice;
* it does not count again what an earlier release's evaluator counted. Releases from before agent clocks were
  checked (see [Agent clocks and the charts](#agent-clocks-and-the-charts)) counted an event from an agent whose
  clock was far off at the agent's time, where it stays; today the same event charts when it was received. On the
  Postgres floor the backfill treats such a live count as covering the event where it charts now, as far as the live
  row at the agent's time holds more than the events charted there, so the event (its count, slowest span and
  session sighting alike) is not written a second time; on ClickHouse the backfill never reads an event the live
  rollup counted. The one case the floor cannot tell apart is a minute holding both such an event and an event
  stored before the rollup existed, from the same service: the read total stays right, but the two can each show in
  the other's minute;
* a run is a single Postgres transaction: one that fails or is interrupted leaves the previous result in place,
  and a second run started while one is in progress is refused.

It covers events inside the rollup retention (`OBSERVER_ROLLUP_RETENTION_DAYS`, default 90) whose raw spans and
logs are still stored (`OBSERVER_TELEMETRY_RETENTION_DAYS`, default 30). Because every run rebuilds from the raw
telemetry, a re-run after raw retention has pruned older events drops the backfilled history for them; run it
once soon after an upgrade, and re-run it only as needed. On the ClickHouse tier, run it with
`OBSERVER_SINK=clickhouse` (below).

Releases before this one added the backfill straight into the live rollup. History folded in that way stays as it
is (including any doubling from running the old one-shot more than once), and the current one-shot adds nothing on
top of it, since the live rollup already covers those events.

### Environment and version on the rollup

The rollup is keyed by each event's Environment and Version as well as its service and minute, so the filter bar's
environment and version narrow every chart: the span and operation series, the top operations, the issue trends, the
Overview's "sessions hit an error" and the Releases rail (the environment narrows a release's before and after error
rates, the version picks the release). Releases before this one had neither column, so the API refused a scoped read
of those panels and the UI marked them "all environments".

Upgrading adds the two columns in place; no history is rewritten:

* on Postgres every process adds `environment_id` and `version_id` (the all-zero id by default, a catalog-only change)
  to the rollup tables and their backfill twins on start. The evaluator, while it holds the writer lock and before it
  writes, then widens each live table's primary key to include them: the new key is built as a unique index
  concurrently, so admission and reads carry on meanwhile, and swapped in with one short `ALTER TABLE`. The
  `rollup-backfill` one-shot does the same for the backfill tables it owns. Running an older evaluator against an
  upgraded database is not supported: its upserts name the old key;
* on ClickHouse the evaluator (the sole writer) adds the two columns to each rollup table and its input, extends each
  table's sorting key with them (`ALTER TABLE ... MODIFY ORDER BY`, a metadata change on new trailing columns) and
  rewrites the materialized views to group by them, as it rewrites any changed view (see
  [One evaluator at a time](#one-evaluator-at-a-time));
* DuckDB groups its raw minute grid by them, and reads the Postgres floor's operation rollup by them.

History rolled up before the upgrade has no Environment or Version, so it stays unscoped: it reads as the unknown
environment and version (the all-zero id). An unscoped chart counts it as before; a chart scoped to an environment or a
version never matches it, so a scoped trend starts at the upgrade. The rollup is not backfilled by dimension. Running
the `rollup-backfill` one-shot again does key what it rebuilds (events stored before the rollup existed, still inside
raw retention) by their Environment and Version; it reconciles against live history at the service and minute, so a
pre-upgrade live count is never written a second time. Where one minute holds both events the live rollup counted
before the upgrade and events it never counted, from the same service, the remainder the backfill writes is given to
the environments and versions of that minute's raw events in a fixed order, so the unscoped total is exact but the
split between them can differ from the raw events. One count differs between the tiers after such a run: the Postgres
floor's backfill restates every stored session sighting with its Environment and Version (the session set is a dedup,
so this changes nothing unscoped), so a scoped "sessions hit an error" and per-issue session count there also find
pre-upgrade sessions whose raw events are still stored; the ClickHouse backfill folds only the events its live rollup
never counted, so it does not.

The session list's version filter matches a session by the Version's own service as well as the version string,
since two services can ship the same string: the browser capture stamps `service.name` beside `service.version`. A
session from an older capture that stamped no service matches the version string alone only when no other service
of the project has a version with that string.

### Agent clocks and the charts

Every chart (span, operation and issue series, top operations, the Overview's request and error-rate tiles) is drawn
by when each event happened, as long as the agent's clock can be believed. The evaluator compares each event's own
timestamp with the time the collector received it: within `OBSERVER_CLOCK_SKEW_PAST_MINUTES` (default 1440, a day)
before receipt and `OBSERVER_CLOCK_SKEW_FUTURE_MINUTES` (default 15) after it, the event is charted at its own time,
so telemetry an exporter queued through an outage or a browser sent after being offline still lands where it
happened. Outside those bounds the agent's clock is taken to be wrong and the event is charted when it was received:
an agent a year slow shows up now, not in a bucket that retention deletes on its next pass, and one a day fast shows
up now, not in the future. Traces, logs and the percentile read (the Overview latency tile) still show each event's
own timestamp. A timestamp that is unset (0), or past the largest the stores can hold (OTLP sends an unsigned 64-bit
value; anything after the year 2262 is no real time), counts as no timestamp: a log record then takes its observed
time, and a span, a log record with neither and a metric point are stored and charted when they were received.

Rollup retention allows the past bound on top of `OBSERVER_ROLLUP_RETENTION_DAYS` (Postgres prune and ClickHouse TTL
alike), so a rollup row is kept at least that long after its events were received, the same clock raw retention
uses. The DuckDB tier charts the span and issue series from raw events itself, so the API must be given the same
two values as the evaluator; Helm sets both from `clockSkew`. The Storage & health page judges the rollup row against
the same allowance (the evaluator reports it with each retention pass), so a rollup a day older than its keep window is
on schedule, not overdue. A value that is not a whole number of minutes from 0 to
5256000 (ten years) fails startup rather than charting differently from what was meant. Changing them applies to
events admitted afterwards, and to backfilled history the next time the rollup is backfilled; what the live rollup
already counted stays where it was charted. After narrowing them, the backfill reconciles those live counts as it does
an earlier release's (see [Backfilling the rollup](#backfilling-the-rollup)). After widening them it does not: an event
the live rollup counted at its received time that now charts at its own time would be written there again, so do not
run the backfill over a window admitted under narrower bounds.

### Metric readings and the staleness window

A gauge or sum metric is made of time series: one per service, environment, instance (`service.instance.id`) and
data point attribute set. A metric reading (the latest value, and each bucket of a metric chart) combines the latest
point of every series that is still reporting at the moment the reading is taken: a sum adds them, a gauge averages
them. The moment is the service's newest point in the window for the latest value, and the newest point in the bucket
for a chart.

A series counts as still reporting for **5 minutes** after its latest point, the lookback Prometheus applies to an
instant query and five export intervals of the OpenTelemetry SDKs' 60 second default. An instance that stops reporting
drops out of readings taken more than 5 minutes after its last point, rather than adding its last value forever. A
sender that exports less often than every 5 minutes only counts in readings taken within 5 minutes of its last point,
so set its export interval below that. A chart looks back the same 5 minutes before its window, so its first buckets
count every series that was reporting when the window opened. The window is fixed; it is not a setting.

Senders that do not set `service.instance.id` are all filed under one synthetic `unknown-instance`, so within one
service, environment and attribute set they are a single series: the reading takes whichever of them reported last
(their average when they report at the same instant), not their sum. Set `service.instance.id` (the OpenTelemetry
SDKs' resource detectors usually can) on every process that reports the same metric with the same attributes.

Every tier reads metrics the same way: the database selects only the latest point of each series (per bucket, for a
chart), so the cost of a reading grows with the number of series and buckets, not with how many points were reported.

### Indexes on the telemetry tables

Besides the indexes Marten builds on the span, log and metric tables (service, release, trace, event time and received
time), the startup schema step builds these itself, with `CREATE INDEX CONCURRENTLY`, so on an upgraded install the
first start builds them while ingest and reads carry on. A build takes time and I/O in proportion to the table, and
an interrupted one (a process stopped mid-build) is dropped and rebuilt on the next start. Each one leads with the
project, so a read of one project visits that project's rows only, however many other projects share the table:

| Index (table)                                    | Serves                                                                 | Write cost                         |
|--------------------------------------------------|------------------------------------------------------------------------|------------------------------------|
| `..._idx_project_time` (metrics)                 | the latest metric values and metric charts                             | every metric point                 |
| `..._idx_project_received` (logs)                | the live tail                                                          | every log row                      |
| `..._idx_project_time` (logs)                    | the log explorer's window and its paging                               | every log row                      |
| `..._idx_project_start` (spans)                  | the latency percentiles and operation issues                           | every span                         |
| `..._idx_project_received` (spans)               | the DuckDB tier's span and issue charts only                           | every span                         |
| `..._idx_project_fingerprint` (spans, logs)      | an Issue's latest occurrence and exception, its environments (DuckDB)  | error spans and logs only          |
| `..._idx_project_session` (spans, logs)          | a session's errors: replay timeline, latest error, session list counts | error spans and logs from browsers |

"Write cost" is which rows pay one more index insert when they are stored; the fingerprint and session indexes are
partial, so a span or log that is not an error (or, for the session index, not sent from a browser) is not in them and
costs nothing extra. The four full indexes each add about as much disk and write work as one of Marten's own indexes on
the same table; expect the span and log tables' indexes to grow by roughly that much on top of what they take today.
The span table's `(project, received)` index is only read by the DuckDB tier; the floor reads its charts from the
rollup, but builds it on every install so a tier switch never starts with a scan.

The same step also creates one statistics object per table on the span and log tables' fingerprint
(`..._stat_fingerprint`, `CREATE STATISTICS` over `data ->> 'Fingerprint'`). Postgres has no statistics of its own on
that expression, so without them it cannot tell that "has a fingerprint" keeps only the error occurrences, and reads
like an environment's fingerprint counts or the operation issues visit every row of the project (or of its window)
instead of going through the fingerprint index to its errors. Creating one is a catalog change only; a start that finds
them in place sends nothing.

Statistics only take effect once the table is analyzed. In production autovacuum does this on its own: it analyzes a
table once about a tenth of it has changed since the last analyze (`autovacuum_analyze_scale_factor`, 0.1 by default),
which the continuous inserts into these tables reach in time. On an upgraded install with large tables, run
`ANALYZE observer.mt_doc_ingestedspan; ANALYZE observer.mt_doc_ingestedlog;` once to apply them at once rather than
waiting. Their cost falls on ANALYZE only, never on a write: each analyze of the table evaluates the expression once
for every row it samples (at most 30,000 at the default statistics target) and stores its most common values and
histogram, a few kilobytes, on top of the column statistics it gathers anyway. An `ANALYZE` takes a lock that blocks
neither reads nor writes.

## Variants (overlays)

Each variant is a compose overlay layered on the floor; they are orthogonal and stack. The raw-bucket tier
(how raw bytes are buffered before admit) and the storage tier (where telemetry is written/read) dial
independently.

| Variant          | Command (added to `-f docker-compose.yml`)      | Raw-bucket tier | Telemetry storage                         | Extra container |
|------------------|-------------------------------------------------|-----------------|-------------------------------------------|-----------------|
| Floor (default)  | (none)                                          | file spool      | Postgres                                  | none            |
| Valkey buffer    | `-f deploy/compose.valkey.yml`                  | Valkey stream   | Postgres                                  | `valkey`        |
| ClickHouse tier  | `-f deploy/compose.clickhouse.yml`              | file spool      | ClickHouse (entities stay in Postgres)    | `clickhouse`    |
| DuckDB tier      | `-f deploy/compose.duckdb.yml`                  | file spool      | DuckDB reads Postgres (in-process)        | none            |

Overlays stack, for example the Valkey buffer with the ClickHouse tier:

```
docker compose -f docker-compose.yml -f deploy/compose.valkey.yml -f deploy/compose.clickhouse.yml up --build
```

The two storage overlays are alternatives, not a stack: `compose.duckdb.yml` sets only the API's read tier, so layered
on `compose.clickhouse.yml` it points the API back at Postgres while the evaluator keeps writing spans and logs to
ClickHouse, and nothing new is shown (TOBS-208). The API must always read where the evaluator writes; the valid pairs
are in [Storage tiers on Kubernetes](#storage-tiers-on-kubernetes). `ComposeLint` checks the pair, and the ClickHouse
connection on both services, for every stacking it lints, and fails if it does not catch the DuckDB-on-ClickHouse one.

### What each tier is

* **Valkey buffer** (ADR 0004): the raw-bucket high tier. The collector `XADD`s raw OTLP to a Valkey stream;
  the evaluator drains it with a consumer group. Valkey is a buffer, not storage, but it is durable: see
  [Valkey durability](#valkey-durability).
* **ClickHouse tier** (ADR 0005): the analytical telemetry tier. Spans and logs are written to and read from
  ClickHouse; entities, issues, auth, and symbols stay in Postgres (the system of record). The evaluator uses
  a composite sink to fan the one admitted batch across both engines. The time-bucketed rollup behind the
  series charts is kept in both: Postgres holds the canonical copy, and ClickHouse keeps its own materialized
  copy (AggregatingMergeTree / SummingMergeTree, native TTL from `OBSERVER_ROLLUP_RETENTION_DAYS`) so its
  series reads never fall back to a raw scan. Telemetry stored before the rollup existed is folded in by the
  evaluator one-shot `rollup-backfill` run with `OBSERVER_SINK=clickhouse`: like the floor's (see
  [Backfilling the rollup](#backfilling-the-rollup)) it is idempotent (each run rebuilds the backfilled history
  and never refolds what the live rollup already counted) and bounded by the rollup retention, so it is safe to
  re-run after an upgrade.
  The Postgres `_backfill` tables are created by the startup schema step that the API and the evaluator both run
  (see [Configuration dials](#configuration-dials-env)); the ClickHouse ones only by the evaluator's ClickHouse
  schema ensure step, which the evaluator runs once it holds the writer lock (see
  [One evaluator at a time](#one-evaluator-at-a-time)), before it drains, and which the ClickHouse `rollup-backfill`
  also runs. An API upgraded before the evaluator has created the ClickHouse twins reads the live
  ClickHouse rollup alone (charts keep drawing, minus any not-yet-backfilled history), and a tier with no rollup
  tables at all reads as empty, so the roll order of the two does not matter.
  With `OBSERVER_CLICKHOUSE` set on the API, the Storage & health retention section reads spans, logs and the
  rollup copy from ClickHouse itself: size and rows from its active parts (`system.parts`), the oldest row by the
  column each TTL keys on. Their keep windows are the evaluator's, applied there as TTL, which ClickHouse enforces
  in a background merge at most every `merge_with_ttl_timeout` (4 hours by default), so the page allows two of
  those before calling a row overdue. Postgres's own spans and logs rows are listed beside them only while
  Postgres still holds rows from before the tier was dialed up; the Postgres rollup, metrics and everything else
  Postgres keeps are listed as Postgres's. Each row then names the store it is held in.
* **DuckDB tier** (ADR 0005): an in-process read accelerator, not a service. The API spins an embedded DuckDB
  per query, attaches the same Postgres via DuckDB's postgres extension, runs the columnar aggregation there,
  and goes idle. DuckDB downloads that extension on first use (needs network); an air-gapped install
  pre-bundles it.

## Persistent dogfood instance

For dogfooding (and to give the connectors a stable target), run a long-lived instance that exercises the
higher tiers, Valkey raw-bucket plus ClickHouse telemetry, with persistent storage:

```
TAMP_API_PORT=8088 docker compose \
  -f docker-compose.yml \
  -f deploy/compose.valkey.yml \
  -f deploy/compose.clickhouse.yml \
  -f deploy/compose.dogfood.yml \
  up -d --build
```

`deploy/compose.dogfood.yml` adds `restart: always` and a parameterized API host port (`TAMP_API_PORT`,
default 8080; set it when 8080 is taken). Data lives in the `pgdata` and `chdata` named volumes and survives
restarts, so manage this instance with `stop`/`up`, never `down -v`. Valkey's not-yet-drained entries live in the
`observer-valkey` volume, which `down -v` deletes too.
Send OTLP to `localhost:4317`/`:4318` and open the UI on your chosen port. (The bundled Dex dev client already
allows the 8080, 8088, and 5173 origins.)

### Valkey durability

The collector tells a sender its data is accepted as soon as the `XADD` succeeds, so until the evaluator drains an
entry, Valkey holds the only copy. Two things keep it (TOBS-132):

* **Valkey persists the stream.** The overlay and the Helm chart run Valkey with the append-only file on
  (`--appendonly yes --appendfsync everysec`) on a volume: `observer-valkey` in compose, a PersistentVolumeClaim in
  Helm (`valkey.persistence`, on by default). A restart or a crash loses at most the last second of writes, instead
  of every entry not yet drained. RDB snapshots stay off; the append-only file is the record.

  The trade-off: Valkey now writes every `XADD`, `XACK` and `XDEL` to disk, so it needs a volume (size it for the
  backlog you want to survive an evaluator outage; Valkey rewrites the file as it grows, so it stays within about
  twice that), costs some disk bandwidth, and replays the file on start, which takes longer with a large backlog. The
  one-second window remains: `appendfsync always` would close it at a large cost in write throughput, so it is not
  the default. Helm installs that would rather keep the old memory-only buffer set `valkey.persistence.enabled=false`;
  every Valkey restart then drops whatever was not yet drained.

* **The evaluator redelivers what it did not finish.** Every read first hands back the entries this evaluator was
  given and never acknowledged (it failed part way through a batch, or was killed), oldest first, before reading new
  ones. It reads under one fixed consumer name (`evaluator`, or `OBSERVER_VALKEY_CONSUMER`), so a restarted or
  recreated evaluator picks them up at once. Entries another consumer has left pending longer than
  `OBSERVER_VALKEY_CLAIM_IDLE_SEC` are claimed, which covers the per-host consumer names older releases used, and a
  consumer that holds nothing and has been idle as long is removed from the group. The Helm chart runs the evaluator
  with the `Recreate` strategy, so two pods never read under the same name.

  In compose the Valkey overlay passes `OBSERVER_VALKEY_CONSUMER`, `OBSERVER_VALKEY_CLAIM_IDLE_SEC` and
  `OBSERVER_VALKEY_MAX_DELIVERIES` through from `.env`. In the chart they are `evaluator.valkey.consumer` (default
  `evaluator`), `evaluator.valkey.claimIdleSec` (300) and `evaluator.valkey.maxDeliveries` (10), the evaluator's own
  defaults. The consumer name is a fixed value on purpose, not the pod name: a recreated pod gets a new name, and
  under it the old pod's pending entries would wait out the claim idle time instead of being handed over at once.

  An entry that keeps failing is retried with a backoff (1 s, doubling to 1 min). Once it has been delivered more
  than `OBSERVER_VALKEY_MAX_DELIVERIES` times it is quarantined, with its bytes, and the last error the evaluator hit
  on it (or a note that the evaluator stopped while handling it, when it was killed), so it stops holding back the
  entries behind it. A transient failure (the store unreachable, a timeout) does not count (TOBS-133): the entry is
  redelivered without raising its delivery count, so an outage of any length quarantines nothing. An entry that is
  malformed (no envelope, or one that is not JSON) is quarantined on its first delivery. See
  [Quarantine and poison items](#quarantine-and-poison-items) for the file spool's equivalent.

### Quarantine and poison items

What the evaluator cannot admit goes to quarantine, a durable record with a reason (ADR 0004). Since TOBS-133:

* **Judged per resource.** The collector's `batch` processor merges requests that arrive within about 200 ms,
  from any senders, into one landed item. Each resource in it is admitted or quarantined on its own, with its
  own reason (`unknown project 'x'`, `missing service.name`, `missing tamp.project.key`; an empty or blank
  `service.name` or `tamp.project.key` counts as missing, and whitespace around a `tamp.project.key` is ignored),
  so a valid project's data is never quarantined because another sender's resource shared its item. A whole item is quarantined only when it does not parse, holds no resource, or keeps
  failing (below). The Storage & health page counts each quarantined resource or item once under **rejected**,
  with the spans, logs and metric points in them beside it.
* **The bytes are kept for replay.** A quarantined resource keeps a standalone OTLP payload of its signal
  (`TracesData`, `LogsData` or `MetricsData`, protobuf, as the collector lands them) holding just that resource,
  as the sender sent it; a quarantined whole item keeps the item. Credential-bearing attributes are gated in the
  kept bytes as in admitted telemetry (TOBS-181): the key stays and the value becomes `[tamp:not-captured]`, in
  every attribute list of the payload (resource, instrumentation scope, span, span event, span link and log record
  attributes, every kind of metric data point, exemplars and metric metadata), and in key-value lists nested in an
  attribute value at any depth (TOBS-191). A log record's body that is a key-value list (or an array of them) is
  gated the same way (TOBS-195); a string body names no key and is kept as sent (unless the opt-in credential scan
  masks credential-shaped text in it, see [Masking credentials in free text](#masking-credentials-in-free-text-opt-in)),
  and so is an item whose bytes do not parse: nothing in it can be found to gate. The payloads live in the Postgres table
  `observer.observer_quarantine_payload`, keyed by the quarantine record's id. The retention pass removes them
  after `OBSERVER_QUARANTINE_PAYLOAD_RETENTION_DAYS` (default 30), and then, oldest first, while they hold more
  than `OBSERVER_QUARANTINE_PAYLOAD_MAX_MB` (default 1024). The quarantine records stay longer (below). To take one
  out for inspection or replay:

  ```
  psql "$DB" -c "\copy (SELECT encode(payload, 'base64') FROM observer.observer_quarantine_payload WHERE id = '<id>') TO 'item.b64'"
  ```

  There is no replay command yet; a payload can be resent to the collector's OTLP/HTTP endpoint
  (`/v1/traces`, `/v1/logs` or `/v1/metrics`, `Content-Type: application/x-protobuf`) once its cause is fixed.
* **Strings the stores cannot hold are sanitized.** OTLP allows U+0000 in a string, which Postgres refuses in
  `text` and `jsonb`; an unpaired UTF-16 surrogate cannot be stored anywhere. Both become U+FFFD as the payload
  is parsed, the same for every tier, and each span, log record or metric point that had something replaced
  (in its own strings or its resource's) carries the attribute `tamp.sanitized.chars` with how many. Search
  for that attribute to find them.
* **A poison item stops nothing for long.** A write the store refuses every time (a data error, not an outage)
  is retried with a backoff (1 s, doubling to 1 min) while the items behind it wait, so arrival order holds, and
  after the limit it is quarantined whole with its last error and ingest carries on. On the file spool the limit
  is `OBSERVER_SPOOL_MAX_ATTEMPTS` (default 10, about 4 minutes of retries); on Valkey it is
  `OBSERVER_VALKEY_MAX_DELIVERIES`. A transient failure (Postgres or ClickHouse unreachable or timing out, a
  ClickHouse server overloaded) is never counted on either tier and is retried for as long as it lasts. The file
  spool keeps its counts in memory: a restart starts them again, and an item that kills the evaluator outright
  is not counted there (Valkey counts that too).
* **The records are kept for a window too** (TOBS-154), so a misconfigured sender that keeps sending to an
  unknown project cannot grow the quarantine without bound. The retention pass removes a record once it was
  quarantined more than `OBSERVER_QUARANTINE_RETENTION_DAYS` ago (default 90, longer than the bytes' 30), with
  any bytes still kept for it, so a payload never outlives its record. A window under a day is taken as a day,
  so the **rejected** count of the last 24 hours is never cut short; **quarantined** counts the records held,
  so it falls as old ones are removed. The delete runs in batches of at most 5,000 records per statement, off
  the index on the quarantine time, so a first pass over a large backlog holds no long lock. The Storage &
  health retention inventory lists the records as "Quarantine records" (their keep window, size and oldest
  record) and the bytes kept for them as a row of their own, "Quarantine kept bytes" (their keep window, the
  size cap from `OBSERVER_QUARANTINE_PAYLOAD_MAX_MB`, their size and oldest kept payload). With the Helm chart, set it as
  `evaluator.retention.quarantineDays`, and the bytes' window and cap as
  `evaluator.retention.quarantinePayloadDays` and `evaluator.retention.quarantinePayloadMaxMb`. The bytes' age
  delete is batched the same way, off the index on their quarantine time.

### Redelivery and the admission ledger

Both raw-bucket tiers deliver at least once: an item leaves the spool or the stream only when the evaluator
acknowledges it, after its admission committed. If the evaluator dies, loses its connection or fails to acknowledge in
between, the item comes back: on the next drain, or, for a spool file the evaluator could not delete (it is held in
memory and the delete retried, TOBS-116), after the next restart. Since TOBS-134 that delivery admits nothing twice
(ADR 0004 section 8):

* Each admitted raw item's receipt id is written to `observer.observer_admitted_receipt` in the same Postgres
  transaction as the item's entities, Issues, rollup rows and alerts. The evaluator looks each batch up before
  projecting it; an item already there is acknowledged and nothing else. Its spans and logs are not stored again, and
  no Issue count, rollup count or alert grows. The evaluator logs `receipt ... was delivered again after it was
  admitted` at Information when that happens, and the drain line counts them as `already admitted`.
* With the ClickHouse telemetry tier (`OBSERVER_SINK=clickhouse`), the Postgres commit records the receipt as owing
  its ClickHouse write, and the mark is cleared once ClickHouse has taken it. If ClickHouse refuses the write (an
  outage or an overload, retried for as long as it lasts) or the evaluator dies in between, the next delivery writes
  only the ClickHouse part again (`its telemetry tier write was not confirmed; writing only the telemetry`), and
  ClickHouse drops any part of the first write that did land. An item whose ClickHouse write keeps failing with an
  error that is not transient is retried up to the attempt limit, each time on ClickHouse alone, so its Issues and
  Postgres rollup stay counted once. At the limit it is not quarantined whole: each resource that was admitted gets
  one quarantine record, with its bytes, whose reason starts with `admitted to the system of record, but its telemetry
  never reached the telemetry tier` (a resource rejected on the first attempt keeps the record it got then). Those
  bytes are for putting the telemetry into ClickHouse, with the `quarantine-readmit` one-shot (see
  [Re-admitting quarantined telemetry](#re-admitting-quarantined-telemetry)); resending them to the collector would
  count their Issues and rollup a second time.
* Switching the telemetry tier off (an evaluator restarted without `OBSERVER_SINK=clickhouse`) while items still owe
  their ClickHouse write abandons that telemetry, explicitly (TOBS-206). It is not written to Postgres instead: tier
  moves are upward only (ADR 0005), and the item's Issues and Postgres rollup already counted it. At start the
  evaluator logs `... admitted receipt(s) still owe their telemetry tier write, and this evaluator runs without the
  tier` with the count. Each such item the raw bucket still holds is quarantined as it is delivered again, one record
  per admitted resource, with its bytes, whose reason ends `the evaluator now runs without the telemetry tier
  (OBSERVER_SINK=postgres), and tier moves are upward only`; the receipt then owes nothing. Every retention pass reports
  how many receipts still owe a write, and the Storage & health page's Evaluator card (and a health event) warns while
  any do on an evaluator without the tier. A receipt whose item is gone from the raw bucket has no bytes left to
  quarantine; it stays counted until the ledger forgets it (below). Turning the tier back on later does not bring that
  telemetry back by itself; the `quarantine-readmit` one-shot does, from the kept bytes (see
  [Re-admitting quarantined telemetry](#re-admitting-quarantined-telemetry)).
* The retention pass forgets a receipt `OBSERVER_ADMISSION_LEDGER_RETENTION_DAYS` (default 7) after it was admitted
  (`evaluator.retention.admissionLedgerDays` in the chart).
  An item delivered again after that is admitted again. The only path that can take that long is a spool file the
  evaluator cannot delete, which the Storage & health page reports as a raw-bucket fault; fix the permissions within
  the window, or raise it. The table holds one small row per raw item admitted in the window (a raw item is one
  collector batch, not one span).

### Re-admitting quarantined telemetry

Telemetry quarantined because it never reached the ClickHouse tier (the two cases above: the tier refused the write
until the attempt limit, or the evaluator ran without the tier while the item owed its write) is put into ClickHouse by
an evaluator one-shot, once the tier is back and taking writes (TOBS-214). Run it with the ClickHouse overlay, which
sets `OBSERVER_SINK=clickhouse` and `OBSERVER_CLICKHOUSE` on the evaluator:

```
docker compose -f docker-compose.yml -f deploy/compose.clickhouse.yml run --rm evaluator quarantine-readmit --dry-run
docker compose -f docker-compose.yml -f deploy/compose.clickhouse.yml run --rm evaluator quarantine-readmit
```

* **Only tier failures.** It takes the quarantine records whose reason starts with `admitted to the system of record,
  but its telemetry never reached the telemetry tier`, and never one quarantined for its content (`missing
  tamp.project.key`, `unknown project '...'`, `missing service.name`, `unparseable OTLP payload: ...`, `no resource in
  payload`, or an item the raw bucket gave up on before it was admitted, `failed N times without being consumed ...` /
  `delivered N times ...`). Those were never admitted; replay their bytes through the collector once the cause is fixed.
* **Only the telemetry tier is written.** The spans or logs and ClickHouse's copy of the rollup are rebuilt from the
  kept bytes, on the entities the admission created, and written to ClickHouse alone. The Issues, the Postgres rollup,
  the alerts and the admission ledger counted the item when it was admitted and are not touched, so nothing is counted
  twice. Metric points live in Postgres and were stored at admission; for a metrics item only the rollup copy is
  written.
* **Each record re-admitted leaves quarantine**, with its bytes, in one Postgres transaction after ClickHouse has taken
  the write, so a second run re-admits nothing. Before writing, it looks up the receipt's rows in ClickHouse (every
  span and log row carries its receipt): rows already there, from a first write that landed before the item was
  quarantined or from a run interrupted before it removed the records, are not written again, and the records are
  removed. ClickHouse's own insert deduplication remembers only the last 1000 blocks of each table, too few to rely on
  for telemetry quarantined days ago. A second run started while one is writing is refused (a Postgres advisory
  lock); a dry run takes no lock.
* **What is left in quarantine**, and said so in the output: records whose bytes the payload retention has already
  removed (`OBSERVER_QUARANTINE_PAYLOAD_RETENTION_DAYS`, default 30; re-admit before then), records of a project that
  no longer exists, and bytes that do not read back as one resource.
* `--dry-run` writes and removes nothing, and lists each receipt and project it would re-admit, then the totals per
  reason (`tier-switched-off`, `tier-gave-up`) and how many records within the same filters were quarantined for their
  content. `--since <time>` takes only records quarantined at or after it (a date or an ISO 8601 time, UTC unless it
  gives an offset); `--project <key>` only that project's. A receipt's records are re-admitted a project at a time, so
  the filters never split a write.
* It refuses to run (exit code 2) without `OBSERVER_SINK=clickhouse`, and stops at start, as the evaluator does, when
  `OBSERVER_CLICKHOUSE` is unset: quarantined telemetry is never written to Postgres instead, as tier moves are upward
  only (ADR 0005).
* Two limits. Where the receipt's rows were already in ClickHouse, the rollup copy is not written either: the first
  write puts the rollup after the spans and logs, so it most likely landed with them, but if that write failed between
  the two the ClickHouse series charts undercount those events (the Postgres rollup does not). And the re-admitted rows
  are charted as admitted now, so the raw-bucket wait on the ClickHouse rollup copy shows how long they were in
  quarantine. Data older than the telemetry retention is re-admitted and then expires with the next TTL merge, like
  any other.

Like the other one-shots it does not take the writer lock and may run beside a running evaluator, which never writes a
receipt whose telemetry is in quarantine (the ledger reads it as admitted). It applies the Postgres schema and ensures
the ClickHouse one as the ClickHouse `rollup-backfill` does.

### Landing retries in the collector

The collector's raw-bucket exporters (`rawfile` for the spool, `valkeystream` for Valkey) retry a landing that fails,
instead of dropping the batch on the first error (TOBS-190). They take the collector's standard exporter settings,
with these defaults:

| Setting | Default | Meaning |
|---|---|---|
| `timeout` | `5s` | Limit on one landing attempt. |
| `retry_on_failure` | on, `initial_interval: 1s`, `max_interval: 10s`, `max_elapsed_time: 60s` | Backoff between attempts, and when to give up on a batch. |
| `sending_queue` | on, in memory, `queue_size: 100` batches, `num_consumers: 1` | Holds batches while one is being retried, so the batch processor is not blocked. One consumer keeps batches landing one at a time and in order. |

Every attempt at one batch carries the same receipt id, so a batch landed twice (a Valkey write that timed out after
it took effect, then its retry) is admitted once by the ledger above. A timed-out Valkey write is logged as
`XADD outcome unknown`, not as a failure, for that reason. `sending_queue.storage` (a persistent queue) and
`sending_queue.batch` are refused at startup: both would lose the receipt id. A batch that still fails after
`max_elapsed_time` is dropped and logged (`Exporting failed. Dropping data.`), and one that arrives while the queue
is full is dropped by the batch processor (`Sender failed` with `sending queue is full`).
Raise `max_elapsed_time` or `queue_size` to ride out a longer raw-bucket outage, at the cost of memory in the collector.

## One evaluator at a time

One evaluator writes to an installation's database at a time (TOBS-136, ADR 0004 section 6). At boot each evaluator
takes a Postgres advisory lock on the observer database and holds it on a dedicated connection for as long as it runs;
nothing that writes (draining the raw bucket, retention, alert delivery, the Issue short-id backfill) starts before it
has the lock. The holder logs

```
evaluator writer lock acquired; this evaluator is the one writing to the database
```

and a second evaluator on the same database logs, and then waits:

```
another evaluator holds the writer lock on this database; standing by until it stops (one evaluator writes at a time, TOBS-136)
```

repeating `still standing by for the evaluator writer lock` every five minutes. When the holder stops, it releases the
lock last, after its workers have finished, and the standby takes over within about five seconds (`evaluator writer
lock acquired after standing by for ...; taking over`). A holder that is killed releases it when Postgres notices its
connection is gone: at once for a killed process or deleted pod, but for a host that vanished without closing its
connections only after Postgres's TCP keepalive gives up (`tcp_keepalives_idle` and friends; the operating system
default is two hours). Lower those on the Postgres server if a standby must take over from a lost node quickly.

The holder confirms its session every five seconds. If the session is gone (Postgres restarted, the connection was cut)
the lock went with it, so the evaluator logs `lost the evaluator writer lock` at critical level and exits with code 1
rather than write without it; compose (`restart: unless-stopped`) and Kubernetes restart it, and it comes back as a
standby or the holder.

So a second evaluator is a hot standby, not extra throughput. Running several at once is not supported: the file spool
has no claim (two evaluators would admit the same event twice), and version ordering, entity creation and the
retention pass all assume one writer. The Helm chart keeps `replicas: 1` with the `Recreate` strategy; the lock is what
makes a mistake there, or a stray `docker compose run evaluator`, safe. On the ClickHouse tier the evaluator also
ensures the ClickHouse schema only once it holds the lock, so a standby never changes it under the running
evaluator's writes. An upgrade that changes a rollup materialized view rewrites it in place, which ClickHouse does
atomically; on a server that refuses to alter a view's query, the view is dropped and recreated, and only the
evaluator holding the lock does that, before it writes, because rollup rows inserted between the two would be lost.
Admin one-shots (`create-project`, `allow-user`, `rollup-backfill`, `quarantine-readmit`) do not take the lock and run
beside a running evaluator as before; the ClickHouse `rollup-backfill` leaves a view it cannot alter in place to the evaluator. Advisory locks
belong to a database, so two installations sharing one Postgres server do not wait on each other.

**Version sequences.** A new version's sequence (ADR 0008) comes from a per-Service counter,
`observer.observer_version_counter`, taken in one atomic statement, and a unique index on (ServiceId, Sequence)
(`uq_service_version_sequence`) refuses a duplicate. Sequences can have gaps (a batch that failed after taking its
number); they order versions and are not counts.

Before TOBS-136, two evaluators running at once could store two versions of one Service under the same sequence. A
database that only ever had one evaluator has none of these, and the first start on this release checks and changes
nothing. Where there are duplicates, the startup schema apply (TOBS-152) repairs them in one transaction, under the
schema-apply lock and before Marten builds the unique index, in whichever process starts first: the API, the
evaluator, or one of the evaluator's admin one-shots (`create-project`, `allow-user`, `rollup-backfill`,
`quarantine-readmit`), which apply
the schema too. The check reads the versions without locking them, so a start with nothing to repair never holds up
a version write:

* versions that share a sequence take consecutive numbers starting at the shared one, ordered by first seen, then id;
  every later sequence of that Service moves up by the number of extra versions below it, so existing order and gaps
  are kept, and Services without a duplicate are not touched;
* Issues naming a shared sequence take the reading that changes no verdict: first seen becomes the earliest of the
  versions that shared it, last seen and resolved-in the latest (a recurrence in any of them still does not regress an
  Issue resolved in one of them, exactly as before), and the affected list names all of them; a rewritten Issue gets
  a new concurrency version, so a status change that read it before the repair is retried rather than lost;
* recorded alerts (`observer.observer_alert`) take the earliest; alerts still waiting in the outbox keep the old number
  in their text;
* the Service's counter row is reset, so its next version continues above the new highest.

Whichever process did it logs what it changed, the one-shots included: `version sequences: renumbered N version(s) of M service(s) that shared a sequence, and
rewrote I issue(s) and A recorded alert(s) to match`. Stop any evaluator older than this release before upgrading:
one still running can store a fresh duplicate after the repair, and the next start then repairs it again.

## Masking credentials in free text (opt-in)

Attribute redaction works by key: a value under a key such as `authorization`, `db.password` or `access_token` is
stored as `[tamp:not-captured]` (TOBS-28). A credential written into free text is not under such a key: a plain-text
log body (`login failed with eyJhbGciOi...`) or a string attribute under an ordinary key
(`db.url = postgres://app:s3cr3t@db/app`) is stored as sent. The credential scan (TOBS-213) closes that gap. It is
**off by default**: it changes stored text and costs ingest time, so turning it on is the operator's decision.

Set `OBSERVER_CREDENTIAL_SCAN_ENABLED=1` on the evaluator and the API (`true`, `on` and `yes` work too; unset, blank,
`0`, `false`, `off` and `no` leave it off; any other value fails startup on either host, so a typo cannot leave it
silently off). Both read the same two variables the same way, and must be given the same values: in compose set them
in `.env`, and with the Helm chart set `credentialScan.enabled` (see "Setting it in compose and on Kubernetes" below).
The API's part is the replay front door (see "The replay front door" below). When it is on, the evaluator scans the free-text fields in the table
below, and replaces each credential-shaped substring with `[tamp:not-captured]`, keeping the text around it. A value
under a key that is itself sensitive is not scanned: it is gated whole, as before.

| Field | Admitted telemetry | Quarantined bytes |
|-------|--------------------|-------------------|
| Log record body (string) | scanned | scanned |
| Log record, span and metric point attribute values (string) | scanned | scanned, at any depth in key-value lists and arrays |
| Span name | scanned (TOBS-227) | scanned (TOBS-227) |
| Span status message | scanned (TOBS-227) | scanned (TOBS-227) |
| Span event name | not stored | scanned (TOBS-227) |
| Span event attribute values (string) | an `exception` event's values are copied onto the span's attributes and scanned there; no event is stored | scanned |
| Span link attribute values (string) | not stored | scanned |
| Instrumentation scope attribute values, exemplar attributes, metric metadata (string) | not stored | scanned |
| Resource attribute values (string), except the identity keys below | scanned (TOBS-227); not stored, but counted on every record under the resource | scanned |
| Resource identity keys: `tamp.project.key`, `service.name`, `service.namespace`, `service.version`, `deployment.environment`, `service.instance.id` | **not scanned** | **not scanned** |

The identity keys are exempt on purpose. The evaluator resolves the Project, Service, Environment, Version and instance
from them and stores each as that entity's name, so masking one would change where telemetry lands: two services whose
`service.name` held different tokens would merge into one Service named `[tamp:not-captured]`, and a masked project key
would name no Project and send the resource to quarantine. They are configuration the operator controls rather than
free text a request writes, so a credential there is a deployment mistake to fix at the sender. The quarantined bytes
keep them as sent for the same reason: a replay resolves the same entities the original would have.

It masks:

| Pattern | What is masked | Example (masked part in brackets) |
|---------|----------------|-----------------------------------|
| JWT | the whole token: `eyJ` and at least 8 more base64url characters, `.`, a base64url segment, `.`, and an optional signature segment | `session [eyJhbGciOi....eyJzdWIi....dozjgN...]` |
| Sensitive key, `key=value` or `key: value` | the value, when the key is sensitive by the same rules attribute keys are judged by (the list in `AttributeRedaction`, including the whole-segment rule for `token`, so `input_tokens=512` is kept). The key may be quoted (`"key":`, `'key'=`, JSON-escaped `\"key\":`); the value is a double-quoted, single-quoted or JSON-escaped string (its content is masked), or a bare run that ends at whitespace or one of `" ' , ; & < > ( ) { } [ ]`. A leading `Bearer` or `Basic` scheme word before a bare value is kept | `password=[hunter2]`, `{"client_secret":"[abc]"}`, `Authorization: Bearer [abc123]` |
| Standalone `Bearer` token | the token after `Bearer` (any case) and spaces: 16 or more token68 characters (`A-Z a-z 0-9 - . _ ~ + /`, then optional `=`), holding a digit, one of those symbols, or an upper-case letter after its first character, so prose such as "the bearer of bad news" is kept | `retrying with Bearer [9f8e7d6c5b4a3928...]` |
| AWS access key id | `AKIA` or `ASIA` and 16 upper-case letters or digits, as a whole word | `uploading with [AKIAIOSFODNN7EXAMPLE]` |
| Private key PEM block | from `-----BEGIN ... PRIVATE KEY-----` through `-----END ... PRIVATE KEY-----` (RSA, EC, OPENSSH, ENCRYPTED or none), including legacy `Proc-Type`/`DEK-Info` headers and JSON-escaped `\n` line breaks; a block with no END line is masked through the end of its body | `[-----BEGIN RSA PRIVATE KEY----- ... -----END RSA PRIVATE KEY-----]` |
| URL credentials | the `user:password` of `scheme://user:password@host` (the password runs to the last `@` before the host; the user may be empty, as in `redis://:pw@host`) | `postgres://[app:s3cr3t]@db:5432/app` |

Overlapping finds (a JWT that is also the value of `token=`) become one mask. A record that had anything masked carries
the attribute `tamp.redaction.masked` with the number of substrings masked, its own plus its resource's (a resource has
no record of its own, so what was masked in its attributes is counted on every span, log record and metric point under
it, as `tamp.sanitized.chars` is); search for it to find them. Masking runs before the record is read for anything
else, so an Issue created from an error log, or from a span's name, status message or exception message, is titled,
grouped and fingerprinted from the masked text. Turning the scan on can therefore start new Issues for errors whose
message carried a credential, and group occurrences that differed only by the credential into one. Masked span names
are also what the per-operation rollup counts. The bytes kept for a quarantined resource or item are scanned the same
way (the right-hand column above), so a replay admits what the original would have stored. Fields the evaluator's
OTLP schema does not model (a span's or link's `trace_state`, a scope's name and version, `schema_url`) are kept in
the quarantined bytes as sent, and anything already stored before the scan was turned on is not scanned.

What it deliberately does not do:

* **No entropy guessing.** A UUID, a hex hash in prose, a git commit id or base64 data (an image as a `data:` URL under
  an ordinary key, for example) is kept: none of the shapes above matches it. The trade-off is that a credential with no
  recognisable shape and no sensitive key in front of it (a bare API key in a sentence) is not caught. Send such values
  under a sensitive attribute key instead.
* **No partial cookies or multi-word values.** A bare value ends at the first delimiter, so `Cookie: sid=abc; theme=dark`
  masks `sid=abc` and keeps `theme=dark`, and a password containing a space is masked only up to the space unless it is
  quoted. Prose such as `reset password: done` masks `done`; the cost of a false positive is one masked word.

Ingest cannot be slowed by hostile input. Every pattern runs on .NET's non-backtracking regular expression engine
(`RegexOptions.NonBacktracking`), whose time is linear in the text, and each is shaped so a match attempt never looks
past the run of characters it could consume; a pass whose literal anchor (`eyJ`, `PRIVATE KEY`, `AKIA`/`ASIA`, `://`,
`bearer`, or a sensitive key word next to `:` or `=`) is absent from the value is skipped after a vectorized search.
Only the first `OBSERVER_CREDENTIAL_SCAN_MAX_CHARS` characters of each value are scanned (1024 to 16777216, default
1048576); the rest is kept as sent and the record carries `tamp.redaction.unscanned.chars` with how many characters went
unscanned. Measured on one core of a development workstation (Release build, each value 1 MiB):

| Input | Time per 1 MiB value |
|-------|----------------------|
| ordinary log text with no trigger word | 1.4 ms |
| base64 image data | 2.6 ms |
| log text with a JWT, a bearer header, a `password=`, a URL password and an AWS key id every ~1 KB (3,688 masked) | 13.6 ms |
| text mentioning `token` and `password` with many `key: value` pairs and nothing to mask | 36 ms |
| hostile: `secret="` repeated (65,536 masks) | 46 ms |
| hostile: the trigger of every pattern repeated together | 26 ms |
| hostile: `password=`, `-----BEGIN PRIVATE KEY-----`, `a://b:`, `eyJ` or `bearer ` repeated, or one unterminated match over the whole value | 0.7 to 10 ms |

### Setting it in compose and on Kubernetes

The evaluator and the API run as separate services (pods on Kubernetes) and each reads the two variables itself, so a
value given to one alone makes them disagree with nothing failing: telemetry masked but replay session fields stored as
sent, or the other way round, or the two scanning different lengths (TOBS-235). Both deployments therefore set them in
one place for both:

* **Compose.** `docker-compose.yml` holds them once, in the `x-credential-scan` block, which the `evaluator` and `api`
  services both merge into their environment. Set `OBSERVER_CREDENTIAL_SCAN_ENABLED=1` (and, if you want a different
  cap, `OBSERVER_CREDENTIAL_SCAN_MAX_CHARS`) in `.env` or the shell; do not add either to one service in an override
  file. `ComposeLint` resolves every supported stacking and fails if the two services resolve to different settings
  (compared as the hosts read them, so `1` and `true` agree), or if either holds a value its host would refuse at
  startup. It also renders an overlay that gives the two services different values and fails unless both variables
  are reported.
* **Helm.** The chart has one value block, rendered into both the api and the evaluator pods:

  ```yaml
  credentialScan:
    enabled: true       # OBSERVER_CREDENTIAL_SCAN_ENABLED, "1" or "0" on both pods; default false
    maxChars: 2097152   # OBSERVER_CREDENTIAL_SCAN_MAX_CHARS on both pods; default empty
  ```

  `enabled` must be `true` or `false`. `maxChars` must be a whole number from 1024 to 16777216, the range the hosts
  accept; empty (the default) leaves the variable unset on both pods, and both use the built-in 1048576. Anything else
  fails `helm install`, `helm upgrade` and `helm template` with the reason. An `api.extraEnv` or `evaluator.extraEnv`
  entry that sets either variable is refused the same way, pointing at `credentialScan.*`: `extraEnv` renders after the
  chart's own variables, so it would change one pod only. An install that turned the scan on through both `extraEnv`
  lists has to move the setting to `credentialScan` before upgrading. `HelmLint` renders each refusal and fails if it
  renders, renders the scan on with a `maxChars` (from `--set` and from a values file) and fails unless both pods carry
  the same two values, once each, and checks every other mode renders the scan off on both with no cap set.

### The replay front door

`POST /ingest/replay` does not go through the evaluator: its chunks go to the replay metadata and blob stores (ADR
0009 section 2, ADR 0010). With the scan on, the API runs the same scan, with the same patterns and the same
`OBSERVER_CREDENTIAL_SCAN_MAX_CHARS` cap, over the two free-text fields a session stores about itself, before storing
them:

| Field | With the scan on | With it off (the default) |
|-------|------------------|---------------------------|
| `startUrl` (the page the recording started on) | masked: a URL `user:password`, the value of a query or fragment parameter under a sensitive key (`access_token=`, `id_token=`, `api_key=`, `password=`), a JWT, a bearer token | stored as sent |
| `userAgent` | masked the same way | stored as sent |
| `events` (the rrweb events) | **stored as sent** | stored as sent |
| `attributes` | kept only for known keys with well-formed values, as before (`tamp.masking.level`, `service.name`, `browser.viewport` and the like); none of them can hold free text | the same |

For example `https://app:s3cr3t@app.example/start?access_token=abc123&tab=2` is stored as
`https://[tamp:not-captured]@app.example/start?access_token=[tamp:not-captured]&tab=2`. Only the chunk that starts a
session sets these two fields, so only its values are scanned; a later chunk's are ignored, as before. Sessions stored
before the scan was turned on are not rewritten, and a replay session carries no `tamp.redaction.masked` count: the
masked text is the record.

The server never scans or rewrites the recorded events. What they hold is decided in the browser, at record time, by
the recorder's masking level (see "Replay masking and enforcement"): `strict` masks page text, inputs and every
attribute value outside a layout allowlist and records the page URL with each path segment masked, `default` scrubs
pattern-matched secrets on a best-effort basis, and `inputs` records page text as it is. An instance that needs a
guarantee for the events enforces `strict` (ADR 0002); the credential scan covers the session's own fields only. The
recorders in this repository (the SPA's and the Blazor connector's) already send the start URL without its query,
fragment or user information, so the scan of `startUrl` matters for any other sender: the project key a recorder holds
is public.

`POST /ingest/client` needs no step of its own: it relays browser errors to the collector as OTLP logs (ADR 0026), so
the evaluator's scan, set as above, covers their messages, stacks, URLs and user agent.

## Configuration dials (env)

The overlays set these; you can also set them directly.

Compose passes every tunable setting below through from `.env` (or the shell), with the default shown; the tier dials,
addresses and connection strings are fixed by `docker-compose.yml` and the overlays. Two are not passed through:
`OBSERVER_SCHEMA_APPLY` (leave it on) and `OBSERVER_SELF_OTLP_HTTP`, since a set but empty value turns the relay off
instead of following `OBSERVER_SELF_OTLP`; set either in a `docker-compose.override.yml` if you need it. On Kubernetes,
each row names its chart value where there is one; anything else goes in the workload's `extraEnv` (see
[Extra environment and image pull secrets on Kubernetes](#extra-environment-and-image-pull-secrets-on-kubernetes)).

| Variable            | Host      | Values                          | Default    | Meaning                                              |
|---------------------|-----------|---------------------------------|------------|------------------------------------------------------|
| `OBSERVER_RAWBUCKET`| evaluator | `file` \| `valkey`              | `file`     | Raw-bucket tier the evaluator drains (ADR 0004). Helm: always `valkey` (`collector.rawBucket`). |
| `OBSERVER_VALKEY`   | evaluator, api | `host:port` (StackExchange.Redis conn string) | evaluator `localhost:6379`; api (unset) | The Valkey the evaluator drains, and the one the API reads stream length and lag from for Storage & health. Unset on the API reads as "not configured" (the file spool floor). Set both to the same address. Helm: the chart's Valkey, on both. |
| `OBSERVER_VALKEY_ADDR` | collector | `host:port`                  | (none)     | The Valkey the collector `XADD`s into, in its Valkey config (`collector.valkey.yaml`). Required by that config. Helm: the chart's Valkey. |
| `OBSERVER_VALKEY_CONSUMER` | evaluator | a name                  | `evaluator`| Valkey consumer name; keep it fixed across restarts. A standby evaluator can share it: it reads only once it holds the writer lock (see "One evaluator at a time"). Helm: `evaluator.valkey.consumer`. |
| `OBSERVER_VALKEY_CLAIM_IDLE_SEC` | evaluator | seconds (> 0)     | `300`      | Claim another consumer's entries left pending this long. Keep it above one batch's processing time. Helm: `evaluator.valkey.claimIdleSec`. |
| `OBSERVER_VALKEY_MAX_DELIVERIES` | evaluator | count (> 0)       | `10`       | Deliveries before an entry that keeps failing is quarantined. See "Valkey durability". Helm: `evaluator.valkey.maxDeliveries`. |
| `OBSERVER_SPOOL`    | evaluator | a directory                     | `./_spool` | File spool: where the collector lands raw items (compose mounts the shared volume at `/spool`). Not used on Kubernetes. |
| `OBSERVER_SPOOL_ORPHAN_GRACE_SEC` | evaluator | seconds (>= 60)  | `600`      | File spool: an unpaired spool file is removed once its last write is this old. See "The spool volume and its permissions". Not used on Kubernetes. |
| `OBSERVER_SPOOL_MAX_ATTEMPTS` | evaluator | count (> 0)          | `10`       | File spool: failures, not counting transient ones, before an event is quarantined. See "Quarantine and poison items". Not used on Kubernetes. |
| `OBSERVER_TELEMETRY_RETENTION_DAYS` | evaluator | days (> 0)     | `30`       | Keep window for raw spans, logs and metrics, pruned hourly (ClickHouse: native TTL). Helm: `evaluator.retention.telemetryDays`. |
| `OBSERVER_ROLLUP_RETENTION_DAYS` | evaluator | days (> 0)        | `90`       | Keep window for the rollup behind the series charts. Helm: `evaluator.retention.rollupDays`. |
| `OBSERVER_QUARANTINE_PAYLOAD_RETENTION_DAYS` | evaluator | days (> 0) | `30`   | How long quarantined bytes are kept for replay; the records stay longer (`OBSERVER_QUARANTINE_RETENTION_DAYS`). Helm: `evaluator.retention.quarantinePayloadDays`. |
| `OBSERVER_QUARANTINE_PAYLOAD_MAX_MB` | evaluator | MB (> 0)      | `1024`     | Most quarantined bytes kept; past it the oldest are removed first. Helm: `evaluator.retention.quarantinePayloadMaxMb`. |
| `OBSERVER_QUARANTINE_RETENTION_DAYS` | evaluator | days (> 0)    | `90`       | How long quarantine records are kept, with any bytes still kept for them. Helm: `evaluator.retention.quarantineDays`. |
| `OBSERVER_ADMISSION_LEDGER_RETENTION_DAYS` | evaluator | days (> 0) | `7`      | How long an admitted receipt is remembered, so a redelivery of it is not admitted twice. See "Redelivery and the admission ledger". Helm: `evaluator.retention.admissionLedgerDays`. |
| `OBSERVER_SINK`     | evaluator | `postgres` \| `clickhouse`      | `postgres` | Where admitted telemetry is written (ADR 0006). Helm: `evaluator.sink`. |
| `OBSERVER_STORE`    | api       | `postgres` \| `duckdb` \| `clickhouse` | `postgres` | Which engine answers read queries (ADR 0006). Must read where `OBSERVER_SINK` writes (see [Storage tiers on Kubernetes](#storage-tiers-on-kubernetes)). Helm: `api.store`, which follows `evaluator.sink` when empty. |
| `OBSERVER_CLICKHOUSE`| both     | ClickHouse.Client conn string  | (unset)    | Required when sink/store is `clickhouse`; empty or whitespace counts as unset. Helm: `clickhouse.enabled` and the Secret's `observer-clickhouse` key. |
| `OBSERVER_DB`       | both      | Npgsql conn string             | local dev  | The Postgres system of record. Helm: the Secret's `observer-db` key. |
| `OBSERVER_CLOCK_SKEW_PAST_MINUTES` | both | minutes (0 to 5256000) | `1440` | How far before receipt an event may say it happened and still chart at its own time. Set the same on both. See "Agent clocks and the charts". Helm: `clockSkew.pastMinutes`. |
| `OBSERVER_CLOCK_SKEW_FUTURE_MINUTES` | both | minutes (0 to 5256000) | `15` | How far after receipt an event may say it happened and still chart at its own time. Set the same on both. Helm: `clockSkew.futureMinutes`. |
| `OBSERVER_CREDENTIAL_SCAN_ENABLED` | both | `1` \| `0` (also `true`/`false`, `on`/`off`, `yes`/`no`) | `0` | Mask credential-shaped text in log bodies, span names and status messages, and string attribute values (resource identity keys excepted), on the evaluator; and in a replay session's start URL and user agent, on the API. Set the same on both. Any other value fails startup. See "Masking credentials in free text". Helm: `credentialScan.enabled`, on both pods; `extraEnv` may not set it. |
| `OBSERVER_CREDENTIAL_SCAN_MAX_CHARS` | both | characters (1024 to 16777216) | `1048576` | Most characters of one value the credential scan reads; the rest is kept as sent (on the evaluator, counted in `tamp.redaction.unscanned.chars`). Set the same on both. Helm: `credentialScan.maxChars`, on both pods; `extraEnv` may not set it. |
| `OBSERVER_SCHEMA_APPLY` | api   | `1` \| `0`                     | `1`        | Create the Postgres schema at startup. Leave on; see below. Helm: no value (`api.extraEnv`). |
| `OBSERVER_HEALTH_FRESHNESS_TARGET_SEC` | api | seconds (> 0)       | `10`       | Freshness p95 target on the Storage & health page. Helm: `api.health.freshnessTargetSec`. |
| `OBSERVER_HEALTH_LAG_THRESHOLD_SEC`    | api | seconds (> 0)       | `30`       | Raw-bucket wait threshold on the Storage & health page. Helm: `api.health.lagThresholdSec`. |
| `OBSERVER_OIDC_AUTHORITY` | api | issuer URL               | (unset)    | The OIDC issuer tokens are validated against (ADR 0013). Unset, every `/api` route answers 401. Helm: `api.oidc.authority`. |
| `OBSERVER_OIDC_AUDIENCE`  | api | audience                 | (unset)    | The audience tokens must carry. Helm: `api.oidc.audience`. |
| `OBSERVER_OIDC_CLIENT_ID` | api | client id                | `tamp-observer` | The SPA's public PKCE client at the IdP, served to the browser; CI upload clients may not reuse it. Helm: `api.oidc.clientId`. |
| `OBSERVER_OIDC_ALLOW_HTTP` | api | `1` \| unset              | (unset)    | `1` fetches IdP metadata and signing keys over plain HTTP. Development only; refused at startup on an enforcing or locked instance. See "Authentication". Helm: `api.oidc.allowHttp`. |
| `OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED` | api | `true` \| `false` | `true` | Refuse admission by email when the token has no `email_verified` claim. `false` (or `0`/`off`/`no`) only for an IdP that never sends it; refused at startup on an enforcing or locked instance. An `email_verified` of false is always refused. See "Authentication". Helm: `api.oidc.requireEmailVerified`. |
| `OBSERVER_CSP_CONNECT_ORIGINS` | api | origins, space or comma separated | (unset) | Origins the SPA may call besides its own and `OBSERVER_OIDC_AUTHORITY`'s, added to its Content-Security-Policy `connect-src`. A value that is not an http(s) or ws(s) origin fails startup. See "The SPA's Content-Security-Policy". Helm: no value (`api.extraEnv`). |
| `OBSERVER_CSP_REPLAY_ORIGINS` | api | origins, space or comma separated | (unset) | Origins a replay may load a recorded page's images, fonts, media and stylesheets from. A value that is not an http(s) origin fails startup. See "The SPA's Content-Security-Policy". Helm: no value (`api.extraEnv`). |
| `OBSERVER_SYMBOL_UPLOAD_CLIENTS` | api | `clientId=key[,key];...` | (unset) | CI machine identities allowed to upload source maps, per project (ADR 0019). Helm: `api.symbolUploadClients`. |
| `OBSERVER_SYMBOLS_MAX_UPLOAD_MB` | api | MB (1 to 256)            | `20`       | Largest source map accepted on upload; larger gets 413. See "Source-map limits". Helm: `api.symbols.maxUploadMb`. |
| `OBSERVER_SYMBOLS_CACHE_MB`      | api | MB (0 to 16384)          | `128`      | Memory budget for parsed maps cached between stack-trace views; 0 turns it off. Helm: `api.symbols.cacheMb`. |
| `OBSERVER_REPLAY_MAX_CHUNK_MB`   | api | MB (1 to 256)            | `16`       | Largest replay chunk `/ingest/replay` accepts; larger gets 413. See "Browser ingest limits". Helm: `api.ingest.replayMaxChunkMb`. |
| `OBSERVER_REPLAY_BLOB`           | api | a directory              | `./_replay` | Where replay chunks are stored; a volume in compose (`observer-replay`) and Helm (the api's PVC at `/data/replay`). |
| `OBSERVER_REPLAY_RETENTION_DAYS` | api | days (> 0)               | `30`       | Keep window for replay sessions and blobs, by last chunk received. See "Replay retention". Helm: `api.replayBlob.retentionDays`. |
| `OBSERVER_REPLAY_RETENTION_ENABLED` | api | `1` \| `0`              | `1`        | `0` turns the replay retention pass off. Helm: `api.replayBlob.retentionEnabled`. |
| `OBSERVER_CLIENT_MAX_BATCH_KB`   | api | KB (1 to 65536)          | `1024`     | Largest browser-telemetry batch `/ingest/client` accepts; larger gets 413. Helm: `api.ingest.clientMaxBatchKb`. |
| `OBSERVER_CLIENT_MAX_EVENTS`     | api | events (1 to 10000)      | `100`      | Most events in one browser-telemetry batch; more gets 413. Helm: `api.ingest.clientMaxEvents`. |
| `OBSERVER_CLIENT_MAX_FIELD_CHARS`| api | characters (256 to 1048576) | `16384` | Longest string kept in a browser-telemetry event; longer is cut, not refused. Helm: `api.ingest.clientMaxFieldChars`. |
| `OBSERVER_OTLP_TOKEN` | collector, api | a random token        | (unset)    | Set: OTLP needs `Authorization: Bearer <token>` (ADR 0020); the API sends it on its own OTLP. Helm: `collector.ingestAuth` (see "Ingest authentication"). |
| `OBSERVER_OTLP_TOKEN_PREVIOUS` | collector | a random token    | (unset)    | Second accepted token during a rollover. Helm: `collector.ingestAuth.previousTokenKey`. |
| `OBSERVER_OTLP_BIND`| compose   | host interface address          | `127.0.0.1`| Where compose publishes 4317/4318.                   |
| `OBSERVER_PUBLIC_URL` | evaluator | absolute http(s) URL         | (unset)    | Where people open the UI; Issue alerts then link to `/p/<project>/issues/ISS-n`. Helm: `evaluator.publicUrl`. |
| `OBSERVER_SELF_OTLP` | api      | OTLP/gRPC URL                   | (unset)    | The API's own telemetry (ADR 0018) goes here; unset turns it off. Helm: `api.selfTelemetry.enabled` and `.otlp` (empty: this release's collector). |
| `OBSERVER_SELF_OTLP_HTTP` | api | OTLP/HTTP URL                   | `OBSERVER_SELF_OTLP` with `:4317` made `:4318` | Where the browser-telemetry relay (`/ingest/client`) sends. Set but empty turns the relay off. Helm: `api.selfTelemetry.otlpHttp` (empty: this release's collector on `collector.service.httpPort`, while `.otlp` is empty too). |
| `OBSERVER_SELF_PROJECT` | api   | a project key                   | `tamp-observer` | The project the API's own telemetry and recorded UI sessions are filed under. Empty counts as unset. Helm: `api.selfTelemetry.project`. |
| `OBSERVER_SELF_ENV` | api       | an environment name             | `dev`      | The `deployment.environment` of the API's own telemetry, and of browser events that state none. Empty counts as unset. Helm: `api.selfTelemetry.environment` (empty: the release namespace). |
| `OBSERVER_POD_NAMESPACE` | api  | a namespace                     | (unset)    | Kubernetes only: the namespace whose pods the Storage & health page reads CPU, memory and restarts for. Helm sets it from the downward API while `api.healthMetrics.enabled`. |
| `OBSERVER_GATEWAY_OTLP` | log agent | `host:port`                 | (none)     | Where the edge log agent ships OTLP/gRPC. Helm: `logAgent.gatewayOtlp` (empty: this release's collector Service). |

The database user in `OBSERVER_DB` needs DDL rights on its database: the API and the evaluator each create every
Postgres table, index and function they use as they start (TOBS-152), before the API serves a request and before
either starts its background workers. Replicas starting together take turns under an advisory lock, and on an
existing schema the step creates nothing, so restarts and rolling upgrades stay quick. The evaluator always does
this; `OBSERVER_SCHEMA_APPLY=0` turns it off for the API only (a test host with no database).

> `OBSERVER_DB` is an **Npgsql** connection string, not a URL:
> `Host=postgres;Port=5432;Database=observer;Username=observer;Password=...`. A `postgres://` URL fails at
> startup with an opaque parse error.

Absent (or blank) env selects the floor: Postgres for `OBSERVER_SINK` and `OBSERVER_STORE`, the file spool for
`OBSERVER_RAWBUCKET`. The three tier dials are trimmed and match case-insensitively (` ClickHouse ` is `clickhouse`),
as the chart reads `evaluator.sink` and `api.store`. Unknown values, or `clickhouse` with `OBSERVER_CLICKHOUSE` unset,
empty or whitespace, fail loud at startup naming the variable and the valid values rather than silently falling back,
on the evaluator as on the API.

The evaluator and the API read their dials separately, so the evaluator reports its own (TOBS-206): every retention
pass records its `OBSERVER_SINK` and `OBSERVER_RAWBUCKET`, and the Storage & health page's Evaluator card states what it
writes to and drains, as of that pass. It warns, and the health watcher opens an event, when the evaluator writes spans
and logs to one store while the API reads another (`OBSERVER_SINK=clickhouse` with `OBSERVER_STORE` other than
`clickhouse`, or the reverse), when it drains a raw bucket the API does not report on, or when it runs without the
telemetry tier while admitted items still owe a ClickHouse write (see
[Redelivery and the admission ledger](#redelivery-and-the-admission-ledger)). Until an evaluator of this release has
run a pass, the card says the tiers are not reported. The API also checks that report once as it starts (TOBS-209): when
the evaluator last reported a sink the API's `OBSERVER_STORE` cannot read, it logs a warning that spans and logs are
invisible, and starts anyway, since the evaluator may be moving between tiers.

The two health thresholds are the exception: they only position the dashed target and threshold lines on the
Storage & health charts, so a missing, non-numeric, zero or negative value falls back to the default instead of
failing startup. With the Helm chart, set them as `api.health.freshnessTargetSec` and `api.health.lagThresholdSec`:

```
helm upgrade --install observer deploy/helm/tamp-observer \
  --set api.health.freshnessTargetSec=5 --set api.health.lagThresholdSec=60
```

## Verifying a variant

The API host has a diagnostic that runs one read through whichever store the dial selected, so you can confirm
a variant works in your environment without an IdP token:

```
docker compose -f docker-compose.yml -f deploy/compose.duckdb.yml run --rm api selftest-store
```

It prints the selected engine and a span count (for DuckDB this exercises the postgres-extension path).

## Health-event log

The API runs a health watcher (TOBS-33) that evaluates the Storage & health rules on an interval and keeps a
persisted log of health warnings and their resolutions in Postgres (`observer.observer_health_event`), whatever the
telemetry tier. The rules are the ones the Storage & health page shows: a component degraded or down, freshness
p95 over its target, raw-bucket wait over the lag threshold, a component restart, a retention pass that
failed or was missed, and the evaluator's tiers (telemetry abandoned with the tier switched off, or a tier the
evaluator and the API disagree about, TOBS-206). An optional component that is not configured (Valkey on the floor tier, the DuckDB or
ClickHouse read tiers) reads as "not configured", never as down, so it never opens an event. One API replica writes at a time (a Postgres advisory lock; the others skip their tick). A
warning opens only after it has held for the open delay and closes only after it has been clear for the close
delay, one event per component and rule, and open events survive an API restart. Opening and resolving an event
raises a "Health warning" alert, written to the alert outbox with the event and sent through the notification
channels' routing matrix by the API's delivery worker (see [Alert delivery](#alert-delivery)). A gracefully stopped replica
releases the lock at once, and a replica that takes the lock starts its restart counts afresh, so restarts from
before it became the writer are not reported. Retention activity is logged as one informational event per UTC
day, rewritten after each pass that removed rows with the day's totals and pass count (an hourly schedule would
otherwise add ~24 routine rows a day); a failed or missed pass is a warning, as above. The log panel always shows
every open event, whatever the window and the row cap.

| Variable                                | Host      | Values           | Default | Meaning                                                  |
|-----------------------------------------|-----------|------------------|---------|----------------------------------------------------------|
| `OBSERVER_HEALTH_WATCH_ENABLED`         | api       | `1` \| `0`       | `1`     | Run the health watcher. Off: nothing new is logged.      |
| `OBSERVER_HEALTH_WATCH_INTERVAL_SEC`    | api       | seconds (>= 10)  | `30`    | How often the rules are evaluated.                       |
| `OBSERVER_HEALTH_EVENT_OPEN_AFTER_SEC`  | api       | seconds (>= 0)   | `60`    | How long a condition must hold before an event opens.    |
| `OBSERVER_HEALTH_EVENT_CLOSE_AFTER_SEC` | api       | seconds (>= 0)   | `60`    | How long it must be clear before the event closes.       |
| `OBSERVER_HEALTH_EVENT_RETENTION_DAYS`  | evaluator | days (> 0)       | `30`    | Keep window for closed events (open ones are never pruned). |

Like the health thresholds, a missing or invalid value falls back to the default rather than failing startup.
The freshness target and lag threshold the rules compare against are `OBSERVER_HEALTH_FRESHNESS_TARGET_SEC` and
`OBSERVER_HEALTH_LAG_THRESHOLD_SEC` (defaults 10 and 30). With the Helm chart, set the watcher as
`api.healthEvents.enabled`, `.intervalSec`, `.openAfterSec` and `.closeAfterSec`, and the keep window as
`evaluator.retention.healthEventDays`:

```
helm upgrade --install observer deploy/helm/tamp-observer \
  --set api.healthEvents.intervalSec=60 --set evaluator.retention.healthEventDays=90
```

Health alerts reach a channel only through the routing matrix: on an installation that already saved a matrix,
tick the "Health warning" row on the Notification channels page to start receiving them.

## Alert history

Every alert that is delivered to the notification channels is recorded (TOBS-99) in a plain Postgres table,
`observer.observer_alert`, whatever the telemetry tier: new and regressed Issue alerts from the evaluator, and health
alerts from the API's health watcher. Each row keeps the kind, project, Issue (with its short id), service, version,
title and when it fired, and for every enabled channel what happened to it: **sent**, **failed** (with the error,
a timeout included), **skipped** (a reachback channel refused under enforcing mode) or **not routed** (the routing
matrix leaves that channel out for the kind). An alert raised with no channel enabled is recorded with no
deliveries. An alert is recorded once, when its delivery finishes (TOBS-128, see [Alert delivery](#alert-delivery)):
with each channel's final outcome, and a failure only after the last retry. Recording never fails an ingest pass or a
health tick. Every replica reads the same table.

A health event's "Send to a channel" action on the Storage & health event log is recorded too (TOBS-102), as a
manual alert linked to the event with that one channel's outcome and the email of the administrator who sent it:
sent, failed with the error, or skipped when the channel was refused under enforcing mode or is not configured. The
event log lists manual sends under their event beside the watcher's own alerts, labelled "Manual send", keeping the
newest four of each so manual sends never hide the watcher's alerts.

The Alerts page and the Overview rail show a project's history newest first (`GET /api/projects/{id}/alerts`, paged
with `limit` and the returned `nextCursor`, or `before=<instant>`), and an Issue's detail shows its last alert
(`GET /api/projects/{id}/issues/{issueId}/last-alert`). The evaluator's hourly retention pass prunes alerts by when
they fired, with its own keep window, and the Storage & health retention inventory lists the table as "Alert
history".

| Variable                                | Host      | Values     | Default | Meaning                                         |
|-----------------------------------------|-----------|------------|---------|-------------------------------------------------|
| `OBSERVER_ALERT_HISTORY_RETENTION_DAYS` | evaluator | days (> 0) | `30`    | Keep window for recorded alerts, by fire time. |

A missing or invalid value falls back to the default. With the Helm chart, set it as
`evaluator.retention.alertDays`:

```
helm upgrade --install observer deploy/helm/tamp-observer --set evaluator.retention.alertDays=90
```

### Alert delivery

Alerts are delivered off the ingest path through a transactional outbox (TOBS-128, ADR 0016),
`observer.observer_alert_outbox`, in Postgres whatever the telemetry tier. A new or regressed Issue alert is written
in the same transaction as the Issue, and a health alert in the same transaction as its health-event log row, so an
alert exists exactly when its cause committed, and the evaluator acknowledges each raw-bucket item as soon as its admit
commits. A delivery worker in each host then sends them. The evaluator's sends Issue alerts, falling back to the
channels set in its environment (`OBSERVER_ALERT_SMTP_*`, `_SLACK_*` and `_TELEGRAM_*`) when the saved settings enable
none, and linking to `OBSERVER_PUBLIC_URL`. The API's sends health alerts, through the saved settings only, and runs
when the health watcher does. Replicas share the work and never claim the same alert.

Each channel send is cut off at the channel timeout, so an unresponsive SMTP relay or webhook delays only its own
alert, never ingest or a health tick. A channel that fails is retried after a backoff that starts at the retry base and
doubles per attempt up to the retry cap; a channel that accepted the alert is never sent it again. After the last
attempt the alert is recorded in the alert history with the failure. An alert whose worker was stopped mid-send is
picked up again after about the channel timeout times four plus 30 seconds. The worker reads the channel settings,
routing and enforcement mode on every attempt, so edits apply to the next one. Delivered alerts stay in the outbox for
the alert history's keep window, then the retention pass removes them; pending ones are never removed.

| Variable                             | Host           | Values                  | Default | Meaning                                                  |
|--------------------------------------|----------------|-------------------------|---------|----------------------------------------------------------|
| `OBSERVER_ALERT_CHANNEL_TIMEOUT_SEC` | evaluator, api | seconds (> 0, <= 300)   | `10`    | How long one channel may take to accept one alert.       |
| `OBSERVER_ALERT_MAX_ATTEMPTS`        | evaluator, api | 1 to 100                | `5`     | Delivery attempts per alert, the first included.         |
| `OBSERVER_ALERT_RETRY_BASE_SEC`      | evaluator, api | seconds (> 0, <= 3600)  | `10`    | Wait before the first retry; doubled for each later one. |
| `OBSERVER_ALERT_RETRY_MAX_SEC`       | evaluator, api | seconds (> 0, <= 86400) | `300`   | Longest wait between attempts (at least the base).       |

A missing or invalid value falls back to the default. With the Helm chart, set them as `alerting.channelTimeoutSec`,
`alerting.maxAttempts`, `alerting.retryBaseSec` and `alerting.retryMaxSec`; both the evaluator and the api read them:

```
helm upgrade --install observer deploy/helm/tamp-observer --set alerting.channelTimeoutSec=5
```

The channels themselves are set on the Notification channels page. The evaluator also reads a set of channels from its
environment, used only while the saved settings enable none (a fresh install); each is off while unset or empty:

| Variable                        | Host      | Meaning                                                              |
|---------------------------------|-----------|----------------------------------------------------------------------|
| `OBSERVER_ALERT_SLACK_WEBHOOK`  | evaluator | Slack incoming-webhook URL.                                          |
| `OBSERVER_ALERT_TELEGRAM_TOKEN` | evaluator | Telegram bot token; needs `OBSERVER_ALERT_TELEGRAM_CHAT` too.        |
| `OBSERVER_ALERT_TELEGRAM_CHAT`  | evaluator | Telegram chat id.                                                    |
| `OBSERVER_ALERT_SMTP_HOST`      | evaluator | SMTP relay as `host[:port]` (port 25 when omitted); one that does not parse fails startup. Needs `_FROM` and `_TO` too. |
| `OBSERVER_ALERT_SMTP_FROM`      | evaluator | Sender address.                                                      |
| `OBSERVER_ALERT_SMTP_TO`        | evaluator | Recipients, comma separated.                                         |
| `OBSERVER_ALERT_SMTP_NO_TLS`    | evaluator | `1` allows a plaintext relay; anything else keeps TLS on.            |
| `OBSERVER_ALERT_SMTP_USERNAME`  | evaluator | SMTP AUTH login, for a relay that needs one; needs `_PASSWORD` too.  |
| `OBSERVER_ALERT_SMTP_PASSWORD`  | evaluator | SMTP AUTH password; needs `_USERNAME` too.                           |

Compose passes them through from `.env`. The chart has no values for them, since the webhook URL, bot token and SMTP
password are secrets: give them to the evaluator from a Secret through `evaluator.extraEnv` (see
[Extra environment and image pull secrets on Kubernetes](#extra-environment-and-image-pull-secrets-on-kubernetes)).

#### SMTP login

A relay that wants a login gets one from the username and password on the Notification channels page, or from
`OBSERVER_ALERT_SMTP_USERNAME` and `OBSERVER_ALERT_SMTP_PASSWORD` (TOBS-219). The login is only ever sent over TLS:
STARTTLS on the relay's port, on by default and turned off only by `OBSERVER_ALERT_SMTP_NO_TLS=1` for the environment,
or by unticking "Encrypt the connection to the relay (TLS)" on the page (TOBS-221). A login with TLS off is refused, at
startup for the environment and on save for the page, rather than putting the password on the wire unencrypted: turning
TLS off while a login is stored is refused beside the TLS box (clear the username and password in the same save, or
first), and entering a login while TLS stays off is refused beside the username. A username without a password, or a
password without a username, is refused the same way. A relay that needs no login leaves both empty.

Turn TLS off only for a plaintext-only relay on a trusted path, such as loopback or an in-enclave relay that terminates
TLS elsewhere: without it, alert mail crosses the network unencrypted. SMTP is not a reachback channel, so the TLS
choice, like the rest of the SMTP card, stays editable under enforcing mode.

The page treats the password like the other secrets: it is never sent back to the browser, the field only says whether
one is stored, and saving with it blank keeps the stored one. To remove it, tick "Clear the stored password on save"
and empty the username in the same save. The username is shown and saved like any other field. Spaces at either end of
a password are kept; a username is trimmed.

#### Clearing a stored secret

The Slack webhook URL and the Telegram bot token are kept the same way as the SMTP password, and each can be removed
with its own "Clear the stored webhook URL on save" or "Clear the stored bot token on save" box (TOBS-221), shown once
one is stored. Leaving the field blank without the box keeps the stored value. Typing a new value and ticking the box in
the same save is refused, since it is unclear which was meant. A channel left enabled has to keep somewhere to send, so
clearing its secret is refused beside its Enabled box until it is turned off in the same save, or a new value is
entered instead.

Clearing a webhook URL or bot token takes a destination away, a tightening, so it is allowed under enforcing mode and on
a locked instance, where the reachback cards are otherwise read-only. Turning off a reachback channel that was enabled
before the mode changed is allowed there too; turning one on, or giving it a new destination, is not.

The client logs in with LOGIN, NTLM or GSSAPI, whichever the relay offers; a relay that offers only PLAIN or CRAM-MD5
cannot be logged in to. When the relay refuses the login, the .NET SMTP client does not report it: it carries on
without logging in, and the relay then refuses the message as not authenticated. With a login configured over TLS,
that refusal is recorded in the alert history as `SMTP login not accepted: ...`, followed by the relay's own words, so
check the username, the password and the mechanisms the relay offers. The relay's actual reply to the login is not
available.

A channel is sent an alert once with two exceptions, since no channel takes an idempotency key: a channel that
accepted it just before its worker died, before that was saved, and a channel that ignored the timeout and finished
anyway. Both are sent it again on the next attempt.

## Authentication

Authentication is **always external** (ADR 0013): tamp-observer never stores passwords. It validates OIDC
tokens issued by an identity provider. The SPA, `/health`, and `/openapi` are anonymous; every `/api` route
requires a valid token, checked through the single RBAC chokepoint.

`/openapi` (the document at `/openapi/v1.json`) is public on purpose, in every deployment: it is the API contract
the SPA's typed client is generated from (ADR 0014), and it describes routes and shapes, never data or
configuration. Anyone who can reach the API can read the list of its routes. For the same reason a request to an
API path with a method that path does not take answers `405 Method Not Allowed` with an `Allow` header before any
token is checked, and a path no route owns answers `404`: neither says anything the OpenAPI document does not.
Restrict who can reach the API at the network layer if the route list itself must not be visible.

### The bundled development / demo identity provider (what the floor ships)

> **This is a development and demo convenience, and is labelled as such in the UI. Do not use it in
> production.** The floor `docker compose` bundles a small OIDC provider, [Dex](https://dexidp.io/), purely so
> you can click around on a single box without first standing up an IdP. The application itself does not depend
> on Dex; it only speaks standard OIDC, the same code path it uses against a real provider.

What that means in practice, for a dev or an IT admin kicking the tires:

* `docker compose up --build`, admit the dev user once (`docker compose run --rm evaluator allow-user dev@tamp.local admin`),
  open `http://localhost:8080`, click **Sign in**. The UI shows a yellow
  "Development / demo mode" banner so nobody mistakes it for real auth.
* Log in at the Dex page with the preconfigured dev user: **`dev@tamp.local` / `password`**.
* You are redirected back signed in; the SPA attaches your token to every `/api` call automatically (browser
  authorization-code + PKCE flow, public client `tamp-observer`).
* Prefer scripting? Grab a token directly with the password grant:

  ```
  TOKEN=$(curl -s -X POST http://localhost:5556/dex/token \
    -d grant_type=password -d client_id=tamp-observer -d scope="openid profile email" \
    -d username=dev@tamp.local -d password=password | jq -r .id_token)
  curl -H "Authorization: Bearer $TOKEN" http://localhost:8080/api/me
  ```

The dev user, the client, and the fact that it is HTTP with in-memory state all live in `deploy/dex/config.yaml`.
Edit it to add users or clients for local experimentation.

Dex issues its users' tokens with `email_verified: true` (the local password users above and its GitHub
connector alike), so the bundled setup passes the verified-email check below with no extra setting. The compose
sets `OBSERVER_OIDC_ALLOW_HTTP=1` because this Dex is served over plain HTTP; that is only accepted while the
instance is advisory and unlocked (see "Plain-HTTP identity provider metadata").

One implementation detail worth knowing if you tinker: the issuer is `http://id.localhost:5556/dex`. The host
`id.localhost` is deliberate so the token issuer string resolves to the *same* Dex from two places, the browser
(browsers resolve `*.localhost` to loopback automatically) and the API container (reaches it via a
`host-gateway` entry in `docker-compose.yml`). That sidesteps the usual OIDC-in-Docker issuer-mismatch trap.

### Admission requires a verified email

A valid token proves who the IdP says you are; admission then looks your `email` up in the admission list. That is
only safe if the IdP has checked the email belongs to you, so the API also reads the token's `email_verified` claim
(TOBS-129):

| `email_verified` in the token | Default | With `OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED=false` |
|-------------------------------|---------|---------------------------------------------------|
| `true` (JSON boolean, or the string `"true"`) | admitted by the admission list | admitted by the admission list |
| `false`, `"false"`, or any other value | **403** | **403** |
| absent | **403** | admitted by the admission list |

A refused token gets the same plain `403` as an identity that is not on the admission list, and the API logs
`Admission refused:` with the reason (never the email). If every sign-in is refused and the log names the missing
claim, your IdP does not send `email_verified`: check whether it can (most do, with the `email` scope), and set
`OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED=false` only if it cannot **and** users cannot choose their own email there. An
IdP that lets a user set an arbitrary email on their account and does not verify it would otherwise let anyone sign
in as an address on your admission list. Helm: `api.oidc.requireEmailVerified: false`.

The opt-out loosens admission, so it is held to the same rule as plain-HTTP IdP metadata (TOBS-226): when it is
set, the API reads the stored enforcement posture (ADR 0002) as it starts and **refuses to start** if the instance
mode is enforcing or the instance is locked, with an error naming the setting
(`OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED=false is refused: ...`). It also refuses to start if the posture cannot be
read (Postgres unreachable), rather than assume advisory. The check runs at startup, so an instance switched to
enforcing or locked is caught on the API's next restart. With the requirement on (the default) nothing is read. An
enforcing or locked instance therefore needs an IdP that sends `email_verified`.

**Upgrading an existing install.** An instance that runs with the opt-out and is already enforcing or locked starts
on the previous release and **will not start** on this one: the API exits at startup with the error above (on
Kubernetes the api pod goes into CrashLoopBackOff). Before upgrading, check the instance's posture (the enforcement
badge) and, if it is enforcing or locked, remove `OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED` (Helm: set
`api.oidc.requireEmailVerified: true`) once the IdP sends `email_verified`. An advisory, unlocked instance with the
opt-out upgrades unchanged, apart from logging a warning at startup.

Machine identities for CI uploads (ADR 0019) carry no email and are not affected.

### Plain-HTTP identity provider metadata

`OBSERVER_OIDC_ALLOW_HTTP=1` lets the API fetch the IdP's discovery document and signing keys over plain HTTP, so
anyone on that path could substitute the keys tokens are checked with. It exists for the bundled HTTP Dex. When it
is set, the API reads the stored enforcement posture (ADR 0002) as it starts and **refuses to start** if the
instance mode is enforcing or the instance is locked, with an error naming the setting. It also refuses to start
if the posture cannot be read (Postgres unreachable), rather than assume advisory. The check runs at startup, so
an instance switched to enforcing or locked is caught on the API's next restart. Without the setting nothing is
read and HTTPS metadata is required, as before. Helm: `api.oidc.allowHttp` (default `false`).

### Hostnames on Kubernetes

The chart's host values are placeholders (`*.example.com`). Every install sets its own, typically in a values file
kept with the deployment rather than in this repository:

```yaml
api:
  oidc:
    authority: "https://auth.your-domain/dex"
dex:
  issuer: "https://auth.your-domain/dex"
  redirectUris: ["https://observer.your-domain/", "https://observer.your-domain/callback"]
  allowedOrigins: ["https://observer.your-domain"]
ingress:            # only when ingress.enabled
  hosts: { api: observer.your-domain, auth: auth.your-domain, otlpHttp: otlp.your-domain }
```

An existing install that relied on the chart's previous built-in hosts must add these values (in particular
`dex.allowedOrigins`, which is easy to miss) before upgrading, or sign-in fails on CORS.

### Raw bucket and volumes on Kubernetes

**The raw bucket is Valkey, always.** The file spool is the single-host floor: on Kubernetes the collector and the
evaluator are separate Deployments, usually on different nodes, with no volume in common, and a ReadWriteMany spool
(NFS or similar) shared between them is not something the chart supports. So `collector.rawBucket` must be `valkey`
(the default), and the chart always deploys its own Valkey. Every component reads the tier from one chart helper, and
any other value fails `helm install` / `helm upgrade` / `helm template` with the reason, rather than deploying a
collector and an evaluator that disagree.

There is no `valkey.enabled` (TOBS-122). It used to exist, but with no external Valkey setting `true` was its only
working value. A values file written for the older chart that still sets `valkey.enabled: false` fails the render
with a message saying the setting was removed; `valkey.enabled: true` is what the chart does anyway, so it is ignored
(delete it when convenient):

| Values | Result |
|--------|--------|
| `collector.rawBucket=valkey` (the default) | Valkey raw bucket |
| `collector.rawBucket=file` | Refused: the file spool is not supported on Kubernetes |
| any other `collector.rawBucket` | Refused |
| `valkey.enabled=false` (left over from an older values file) | Refused: the setting was removed, Valkey is always deployed |
| `valkey.enabled=true` (left over) | Ignored |

**Valkey's data volume.** Valkey keeps its stream in an append-only file on a ReadWriteOnce PersistentVolumeClaim at
`/data` (`valkey.persistence`: `enabled: true`, `size: 8Gi`, `storageClass`), so a restart keeps what the evaluator
has not drained yet; see [Valkey durability](#valkey-durability) for the trade-off. Valkey runs as uid 999 with a
read-only root, so `/data` is the only place it writes, and the pod sets `fsGroup: 1000` with
`fsGroupChangePolicy: OnRootMismatch` so uid 999 (group 1000) can write a volume provisioned root-owned. Valkey runs
with the `Recreate` strategy, one pod at a time, since the volume is ReadWriteOnce. `valkey.persistence.enabled=false`
renders the old memory-only Valkey with no volume.

**The api's replay volume.** The api runs as the image's non-root user, uid 1654 in group 1654, and writes replay
chunks to its PersistentVolumeClaim at `/data/replay`. The pod sets `securityContext.fsGroup: 1654` with
`fsGroupChangePolicy: OnRootMismatch` and `runAsNonRoot: true` (`api.podSecurityContext`), so the kubelet hands the
volume to group 1654 (group writable, setgid) and the api can write it even on a storage class that provisions volumes
root-owned. Nothing runs as root. Volume types without ownership management (in-tree NFS, or a CSI driver whose
`fsGroupPolicy` is `None`) ignore `fsGroup`; there the volume's own permissions must admit uid 1654 or group 1654.

On a platform that assigns pod groups itself and rejects a fixed `fsGroup` (an OpenShift restricted SCC), unset it
with `api.podSecurityContext: null` in a values file (or `--set api.podSecurityContext=null`), or null single keys the
same way. An empty `{}` merges with the chart defaults and changes nothing.

The other workloads need nothing: the collector and evaluator have no volume, source maps live in Postgres, Dex keeps its state in memory and reads
its config from a ConfigMap, the log agent runs as root against host paths, and Postgres is deliberately left without
`fsGroup` because its official image starts as root, takes ownership of `PGDATA` and sets it `0700` before dropping to
the `postgres` user. `HelmLint` fails if any rendered pod that mounts a PersistentVolumeClaim sets no `fsGroup`
(Postgres is the one listed exception), if the collector and evaluator do not both use Valkey, if any of the
refused values above renders, and if the leftover `valkey.enabled=true` does not. It also fails if Valkey, with
persistence on, lacks its data PVC at `/data`, the append-only flags or `fsGroup: 1000`, if Valkey with persistence
off still has a volume or the append-only file, and if Valkey or the evaluator is not on the `Recreate` strategy.
`ComposeLint` holds every compose stacking with Valkey to the same append-only flags and a named volume at `/data`.

**Upgrading an existing install.** Adding the securityContext changes the api's pod template, so `helm upgrade`
replaces the api pod (it uses the `Recreate` strategy, so there is a short gap). On the first mount, if the replay
volume's root directory is not already group 1654 with group write, the kubelet changes the group and mode of every
file in the volume once; that walk is proportional to the number of replay chunks and delays the api's start while it
runs. `OnRootMismatch` is what keeps it to once: later mounts see a matching root and skip the walk, where the default
policy (`Always`) would repeat it on every pod start. On volume types that ignore `fsGroup` (above), nothing is
changed and nothing is walked.

### Storage tiers on Kubernetes

The evaluator writes spans and logs where `evaluator.sink` says, and the api reads them where `api.store` says. They run
in different pods and read their settings separately, so a pairing in which the api reads a store the evaluator does not
write leaves every new span and log invisible, with nothing failing (TOBS-208). The chart pairs the two in one helper:

| `evaluator.sink` | `api.store` | Result |
|------------------|-------------|--------|
| `postgres` (the default) | empty (the default) | api reads `duckdb`: DuckDB in-process over the same Postgres |
| `postgres` | `duckdb` or `postgres` | as set: both read the Postgres the evaluator writes |
| `postgres` | `clickhouse` | Refused: ClickHouse receives no new spans or logs |
| `clickhouse` | empty | api reads `clickhouse` |
| `clickhouse` | `clickhouse` | as set |
| `clickhouse` | `duckdb` or `postgres` | Refused: spans and logs are only in ClickHouse |
| `clickhouse`, without `clickhouse.enabled=true` | any | Refused: neither pod would get `OBSERVER_CLICKHOUSE`, and both refuse to start |
| `clickhouse`, with no `secrets.clickhouseConnectionString` and no `secrets.existingSecret` | any | Refused: the connection string would be empty |
| anything else (`duckdb`, a typo) | any | Refused, naming the valid values |
| any | anything but empty, `postgres`, `duckdb`, `clickhouse` | Refused, naming the valid values |

`api.store` is empty by default and follows `evaluator.sink`, because on each tier only one read store can see what the
evaluator writes, except on the Postgres floor, where DuckDB and plain Postgres read the same rows. There the chart keeps
DuckDB, the previous default, so an existing floor install renders exactly what it did; set `api.store=postgres` to
read Postgres directly. An install that set `evaluator.sink=clickhouse` and left `api.store` at the old `duckdb`
default was hiding its new spans and logs; after the upgrade its api reads ClickHouse and shows them. One that wrote
`api.store: duckdb` into its own values file is refused instead, and has to drop the line or set `clickhouse`. The api's value is derived and never the evaluator's: the sink decides where data is kept, and
`clickhouse.enabled` only supplies the connection (on with `evaluator.sink=postgres` it changes nothing but what the
Storage & health page reads), so turning on the ClickHouse tier stays one explicit setting,
`evaluator.sink=clickhouse`, plus its connection:

```
helm upgrade --install observer deploy/helm/tamp-observer \
  --set evaluator.sink=clickhouse --set clickhouse.enabled=true \
  --set secrets.clickhouseConnectionString='Host=clickhouse.example.internal;Port=8123;Database=observer;Username=observer;Password=...'
```

Values match case-insensitively, as the hosts read them, and render in lower case. The raw bucket does not enter into
it: it is always Valkey on Kubernetes (above) and pairs with every storage tier. The same refusals fail `helm install`,
`helm upgrade` and `helm template` with the reason, and `HelmLint` renders each one and fails if it renders, and renders
the floor with each read store and the ClickHouse tier (from values and from an existing Secret) and fails unless the
evaluator's `OBSERVER_SINK` and the api's `OBSERVER_STORE` come out as above. The Storage & health page's Evaluator card
warns about a mismatch that reaches a running install some other way (TOBS-206).

### Pod security on Kubernetes

Every pod the chart runs sets `securityContext.runAsNonRoot: true` (TOBS-122), except two that need root:

| Pod | User | Pod securityContext | Container |
|-----|------|---------------------|-----------|
| collector | 65532 (distroless `nonroot`, from the image) | `runAsNonRoot` | hardened, read-only root |
| evaluator, and the provision Job (same image) | 1654 (from the image) | `runAsNonRoot` | hardened, read-only root |
| api | 1654 (from the image) | `runAsNonRoot`, `fsGroup` (above) | unchanged |
| valkey | 999:1000 (pinned by the chart) | `runAsNonRoot`, `runAsUser: 999`, `runAsGroup: 1000`, `fsGroup: 1000` | hardened, read-only root, data volume at `/data` |
| dex | 1001:1001 (pinned by the chart) | `runAsNonRoot`, `runAsUser: 1001`, `runAsGroup: 1001` | hardened, read-only root, in-memory `/tmp` |
| postgres | root, then `postgres` | none | unchanged: the image starts as root to own `PGDATA` |
| log agent (opt-in) | root | `runAsUser: 0` | unchanged: it reads root-owned node log files |

"Hardened" is the container securityContext `allowPrivilegeEscalation: false`, `capabilities.drop: [ALL]` and
`readOnlyRootFilesystem: true`. With `runAsNonRoot` an image that regressed to root is refused by the kubelet
(`CreateContainerConfigError`) instead of running as root.

Why the two upstream images get a pinned user:

- **Valkey** (`valkey/valkey:8-alpine`) declares no user: it starts as root and its entrypoint drops to its `valkey`
  user (uid 999, gid 1000). The chart starts it as that user directly, so the entrypoint skips its root-only `chown`
  and the pod never holds root. It writes only its append-only file, to the data volume at `/data` (writable through
  `fsGroup`), so the read-only root is fine.
- **Dex** (`dexidp/dex`) runs as its `dex` user, but declares it by name, and the kubelet cannot check a name against
  `runAsNonRoot`, so the chart pins uid 1001. Dex keeps its state in memory, but its entrypoint renders the config to a
  temporary file under `/tmp` before starting, so the chart mounts a 1 Mi in-memory `emptyDir` there.

If you point `valkey.image` or `dex.image` at an image with a different user, set `runAsUser` / `runAsGroup` to match.
The evaluator and collector keep nothing on disk; with a read-only root the .NET diagnostics socket the evaluator
would create under `/tmp` is unavailable, so `dotnet-counters` / `dotnet-trace` cannot attach to it in place.

Each is a value: `<component>.podSecurityContext` for `collector`, `evaluator`, `valkey`, `dex` and `api`, and
`<component>.containerSecurityContext` for `collector`, `evaluator`, `valkey` and `dex`. The provision Job
(`logAgent.provisionProject`) runs the evaluator image and uses the evaluator's two values. Overrides work like
`api.podSecurityContext` above: set the whole map to `null` in a values file (or `--set collector.podSecurityContext=null`)
to drop it and let the platform supply its own (an OpenShift restricted SCC assigns uids itself and rejects a fixed
`runAsUser`), or null single keys the same way; an empty `{}` merges with the chart defaults and changes nothing.

`HelmLint` fails, in every render mode, if any rendered workload other than Postgres and the log agent lacks
`runAsNonRoot: true`, if the collector, evaluator, provision Job, Valkey or Dex lacks its hardened container settings
or its pinned user, or if Dex's `/tmp` volume is missing.

**Upgrading an existing install.** The new securityContexts change the pod templates of the collector, evaluator,
Valkey and Dex, so `helm upgrade` rolls those four. On the upgrade that turns Valkey persistence on (TOBS-132), the
old Valkey pod still holds its buffer only in memory, so anything the evaluator had not drained yet is lost with it;
upgrade at a quiet moment or let the evaluator catch up first. From then on a Valkey restart keeps the undrained
entries. Dex keeps its sessions and signing keys in memory too, so, as on any Dex restart, signed-in users may have to
sign in again. If your values set `valkey.enabled: false`, remove it before upgrading; the render refuses it.

### Extra environment and image pull secrets on Kubernetes

Most settings this document describes for the api, the evaluator and the collector have a chart value, named beside
them; the file spool's do not apply on Kubernetes. For the rest (the evaluator's environment alert channels,
`OBSERVER_SCHEMA_APPLY`, a .NET or Dex setting, a proxy), every workload takes
an `extraEnv` list: `api`, `collector`, `evaluator`, `valkey`, `postgres`, `dex` and `logAgent`. The entries are
Kubernetes container env entries, `name` with `value` or `valueFrom`, and are added after the chart's own variables.
The provision Job (`logAgent.provisionProject`) runs the evaluator image and uses `evaluator.extraEnv`.

```yaml
evaluator:
  extraEnv:
    - name: OBSERVER_ALERT_SLACK_WEBHOOK
      valueFrom:
        secretKeyRef: { name: observer-alert-channels, key: slack-webhook }
```

Prefer a chart value where one exists. A name the chart already sets is overridden by the `extraEnv` entry, since
Kubernetes keeps the last definition of a variable, but the API server warns on apply that it hides the earlier one,
and the chart value is what the rest of the chart (the ingress body limit, the checks below) reads. A few names are
refused outright, because overriding them on one workload breaks it or makes it disagree with another:
`K8S_NODE_NAME` in `logAgent.extraEnv`, and `OBSERVER_CREDENTIAL_SCAN_ENABLED` and `OBSERVER_CREDENTIAL_SCAN_MAX_CHARS`
in `api.extraEnv` and `evaluator.extraEnv` (use `credentialScan`, see "Masking credentials in free text").

`imagePullSecrets` (top level) goes on every pod the chart runs, including Valkey, Postgres, Dex, the log agent and the
provision Job, since a private registry mirror usually serves the upstream images as well. Give the Secrets in the
Kubernetes shape or as bare names:

```yaml
imagePullSecrets:
  - name: regcred
  - registry-mirror
```

`HelmLint` renders a mode with both set and fails if any workload lacks the pull secrets or its `extraEnv`, if any pod
has pull secrets when none are set, or if a workload is added without an `extraEnv` value. In every mode it also checks
the evaluator's Valkey settings and admission ledger window follow their values, with a literal consumer name, and that the browser-telemetry relay
follows `collector.service.httpPort`.

### Using your own identity provider (production, connected dev, or air-gapped)

Point the API at your IdP and drop the bundled one:

* Set `OBSERVER_OIDC_AUTHORITY` to your issuer URL and `OBSERVER_OIDC_AUDIENCE` to the client/audience your
  tokens carry. Remove `OBSERVER_OIDC_ALLOW_HTTP` (leave HTTPS metadata required; an enforcing or locked
  instance will not start with it).
* Check that your IdP puts `email_verified: true` in the tokens it issues (see "Admission requires a verified
  email"); if it never sends the claim, decide deliberately whether `OBSERVER_OIDC_REQUIRE_EMAIL_VERIFIED=false` is safe.
  An enforcing or locked instance will not start with it.
* For the SPA, set `VITE_OIDC_AUTHORITY` and `VITE_OIDC_CLIENT_ID` at build time to match. If a build-time
  authority is on a different origin from `OBSERVER_OIDC_AUTHORITY`, add its origin to
  `OBSERVER_CSP_CONNECT_ORIGINS` (see "The SPA's Content-Security-Policy").
* Remove the `dex` service from the compose (and its CORS `allowedOrigins` concern disappears with it).

Examples: GitHub OIDC for connected dev; a definable in-enclave OIDC such as Keycloak or AD FS for air-gapped
or accredited sites (ADR 0013 treats in-enclave OIDC as load-bearing for the air-gapped ceiling). The bundled
Dex is also the working reference for how that wiring looks.

### The SPA's Content-Security-Policy

Every response the API serves for the SPA (the index page, its client-side routes and its static assets) carries a
`Content-Security-Policy` header. API, ingest, OpenAPI, `/health` and `/config.json` responses do not. With the
authority `https://auth.your-domain/dex` and nothing else set, it is:

```
default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:;
font-src 'self' data:; media-src 'self'; connect-src 'self' https://auth.your-domain; frame-src 'none';
object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'
```

(one line in the header). What it allows, and why:

* **Scripts** only from the API's own origin: no inline script, no `eval`, and no `wasm-unsafe-eval`, so the browser
  refuses WebAssembly outright (ADR 0014). The build check `FrontendBundleCheck` fails if a built page gains an inline
  script, an inline event handler or a `javascript:` URL.
* **Styles** from the API's origin and inline. The replay player rebuilds a recorded page inside a frame that inherits
  this policy, and that page is recorded `style` attributes and `<style>` elements with whatever the recorded app had,
  which no hash or nonce can cover. Inline styles cannot run script.
* **Images and fonts** from the API's origin and `data:` URIs, which is what strict replay masking turns every CSS URL
  into.
* **Calls** (`fetch`, XHR) to the API's own origin and to the origin of `OBSERVER_OIDC_AUTHORITY`, where the browser
  fetches the IdP's discovery document and exchanges the sign-in code for tokens. Sign-in itself is a top-level
  redirect, which the policy does not restrict.
* **Frames**: none. The replay frame is `about:blank`, which the policy does not block, and the app cannot be framed
  by another site (`frame-ancestors 'none'`).

Two settings widen it, each a list of origins (`https://host` or `https://host:8443`; a path is ignored) separated by
spaces or commas. Anything that is not an origin, including CSP keywords such as `'unsafe-inline'` or `*`, fails
startup naming the setting.

* `OBSERVER_CSP_CONNECT_ORIGINS`: more origins the browser may call. Set it when the IdP's token endpoint is on a
  different origin from its issuer, when the SPA was built with a `VITE_OIDC_AUTHORITY` on another origin, or when it
  was built with a `VITE_API_BASE` pointing at an API on another origin.
* `OBSERVER_CSP_REPLAY_ORIGINS`: origins a replay may load a recorded page's images, fonts, media and stylesheets
  from. A page recorded at strict masking names none (see "Replay masking and enforcement"). One recorded at `default`
  or `inputs` keeps its images and other assets on the recorded app's origin, and by default the viewer does not fetch
  them: the replay shows them missing and the browser console reports the refusals. List an app's origin here to show
  them; viewing such a replay then makes requests to that app from the viewer's browser.

A browser that refuses something under this policy logs it in its developer console as a Content-Security-Policy
violation, naming the directive; that is the place to look when a deployment-specific call fails.

### CI source-map uploads (machine identity)

Source maps are produced at build time, so a release pipeline uploads them without a human login (ADR 0019). It
does so with a **machine identity from the same IdP**: an OIDC confidential client that obtains a token with the
OAuth2 `client_credentials` grant. tamp-observer stores no upload token or secret of its own; the IdP owns the
credential and can rotate or revoke it.

What a machine identity may do is deliberately tiny and fails closed:

* It is admitted **only** on `PUT /api/projects/{projectId}/versions/{versionId}/symbols?file=...`, and only for
  the projects its client id is mapped to in `OBSERVER_SYMBOL_UPLOAD_CLIENTS`. Every other `/api` endpoint, every
  other project, and any client id that is not mapped get **403**.
* The token must come from the configured authority with the configured audience (`OBSERVER_OIDC_AUTHORITY`,
  `OBSERVER_OIDC_AUDIENCE`), exactly like a human login; otherwise **401**.
* A token that carries an `email` claim is always treated as a human and goes through the admission list as
  before, whatever else it holds. Human Editor uploads are unchanged.
* The client id is read from the token's `azp` claim, else `client_id`, else `appid`.

The mapping is operator configuration on the API host:

```
OBSERVER_SYMBOL_UPLOAD_CLIENTS="web-release-ci=web-frontend,admin-ui;docs-ci=docs-site"
```

Entries are separated by `;`, each is `clientId=projectKey[,projectKey...]`, and matching is exact and
case-sensitive. Project keys are the same `tamp.project.key` your services report. Unset or empty means no
machine identity is admitted anywhere. The API refuses to start if the value is malformed, repeats a client,
lists no projects, uses a `*` wildcard, or maps the SPA's own client id (`OBSERVER_OIDC_CLIENT_ID`), because human
logins are minted for that client.

#### Against the bundled Dex (dev only)

`deploy/dex/config.yaml` ships a **dev-only** confidential client, `tamp-observer-ci-dev`, with a published dev
secret, and `docker-compose.yml` maps it to the `demo` project by default. The `audience:server:client_id:...`
scope asks Dex to put the API's audience in the token (the `tamp-observer` client lists the CI client as a
trusted peer for exactly this):

```
TOKEN=$(curl -s -X POST http://id.localhost:5556/dex/token \
  -u tamp-observer-ci-dev:dev-ci-secret-not-for-production \
  -d grant_type=client_credentials \
  --data-urlencode "scope=openid audience:server:client_id:tamp-observer" | jq -r .access_token)

# The project and release ids are in the UI, or: GET /api/projects/{projectId}/versions as a human.
curl -X PUT -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  --data-binary @dist/assets/app.min.js.map \
  "http://localhost:8080/api/projects/$PROJECT_ID/versions/$VERSION_ID/symbols?file=app.min.js"
```

A `200` returns the stored artifact (id, version, normalised file name, size). A `403` means the client is not
mapped, or not mapped to that project. A `401` usually means the token's audience does not include
`tamp-observer` (the audience scope was left out).

#### Against your own IdP

1. Register a **confidential** client dedicated to CI (one per pipeline or team if you want separate scopes)
   that can use only the `client_credentials` grant: no redirect URIs, no interactive login. Never reuse the
   SPA's public client.
2. Make its tokens carry your API audience (`OBSERVER_OIDC_AUDIENCE`). Keycloak: an audience mapper on the client
   (its tokens already carry `azp`). Entra ID: request the API's `.default` scope; `azp` (v2) or `appid` (v1)
   carries the client id. Other IdPs: whatever yields the API audience plus an `azp` or `client_id` claim.
3. Make sure the client's tokens carry **no** `email` claim; one that does is treated as a human and refused
   unless that email is on the admission list.
4. Add the client id and its project keys to `OBSERVER_SYMBOL_UPLOAD_CLIENTS` on the API and restart it.
5. Store the client secret in your CI system's secret store, fetch a token from your IdP's token endpoint in the
   release job, and `PUT` each map as above. Revoke or rotate the secret at the IdP; nothing to change here.

**Clear the dev default when you point at a real IdP.** `docker-compose.yml` ships a dev CI client
(`tamp-observer-ci-dev`) mapped to the `demo` project, with a published dev secret. Set
`OBSERVER_SYMBOL_UPLOAD_CLIENTS` to your own mapping, or to an empty string to close uploads, and remove the
`tamp-observer-ci-dev` client from the Dex config. Leaving the default in place lets anyone who knows the
published dev secret upload to `demo` if the bundled Dex is still your authority.

#### Kubernetes (Helm)

The chart exposes the mapping as `api.symbolUploadClients`, rendered into the API container as
`OBSERVER_SYMBOL_UPLOAD_CLIENTS`. It defaults to empty, so a fresh install admits no machine identity and CI
uploads stay closed. The format is the same: `clientId=projectKey[,projectKey...]`, entries separated by `;`.

```yaml
api:
  symbolUploadClients: "ci-client=web-frontend,admin;other-ci=mobile"
```

With `--set`, escape the separators (`--set 'api.symbolUploadClients=ci-client=web-frontend\,admin'`) or use a
values file. Changing the value rolls the API pods; a malformed value fails API startup rather than being
half-applied. The chart does not create the IdP client; register it as described above.

### Source-map limits

Every upload path (the Symbols page and CI machine identities alike) is capped by `OBSERVER_SYMBOLS_MAX_UPLOAD_MB`
(default 20, at most 256). A map over the cap is refused with **413** and a problem body that states the limit; a
request that declares its length is refused before the body is read, and one sent without a length is refused as
soon as it passes the cap, so an oversized upload is never held in memory whole. The cap replaces the web server's
own default for this route in both directions, so raising it above 30 MB works without other changes. A proxy or
ingress in front of the API has its own body limit, which must be at least as large: ingress-nginx defaults to
1 MB, raised with the `nginx.ingress.kubernetes.io/proxy-body-size` annotation.

The chart sets that annotation for you when `ingress.className` is `nginx` (or, with no class name, when
`ingress.annotations` carries `kubernetes.io/ingress.class: nginx`): it follows the larger of
`api.symbols.maxUploadMb` and the replay chunk cap `api.ingest.replayMaxChunkMb`, so the defaults render
`proxy-body-size: "20m"`, and an out-of-range cap counts as the same fallback the API uses (20 and 16 MB).
The chart has a single ingress for the API, sign-in and OTLP/HTTP hosts, so the limit applies to all three. A
`nginx.ingress.kubernetes.io/proxy-body-size` you set yourself in `ingress.annotations` always wins, for example to
allow larger OTLP batches:

```yaml
ingress:
  annotations:
    nginx.ingress.kubernetes.io/proxy-body-size: "64m"
```

Any other ingress controller or proxy is not configured by the chart; raise its limit by hand. When the ingress
refuses an upload, the Symbols page shows the bare status (for example `413 Payload Too Large`); when the API
refuses it, the page shows the API's message, which states the limit.

Parsed maps are cached in the API process, so opening an Issue does not reload and re-decode its maps each time.
The cache is bounded by an approximate size, `OBSERVER_SYMBOLS_CACHE_MB` (default 128; 0 turns it off): each map is
charged an estimate of its decoded size (embedded source text and decoded mappings), the least recently used maps
are evicted first, and a map larger than the whole budget is simply not cached. Entries are keyed by the stored
artifact and its upload time, so a re-upload or delete takes effect on the next view, on every API replica.

In the chart both are `api.symbols.maxUploadMb` and `api.symbols.cacheMb`; in compose, set the variables in `.env`.

### Which scripts count as missing a map

The stack-trace panel and the Symbols page only report a script as missing a source map when it is the app's own.
No configuration is needed: the app's origins are learned from the maps already uploaded for the release. Whatever
origin (scheme, host and port) a mapped script is served from is the app's, so another script from that origin
without a map is reported (for example a lazily loaded chunk), while a script from any other origin (an analytics
tag, a library on a public CDN) is treated as third-party and never makes an Issue "partly symbolicated". A script
whose file name has a map uploaded is always symbolicated, wherever it is served from. Until a release has at least
one map, every browser script in its stacks is listed, since that list is what tells you which maps to upload first.

## Ingest authentication

The OTLP front door (gRPC `4317`, HTTP `4318`) can require a **shared-secret bearer token** (ADR 0020). It is
**off by default**: with no token configured the collector admits any OTLP that reaches it, exactly as before.
Remember that `tamp.project.key` is a routing label, not a secret; it is not what keeps strangers out.

When a token is configured, every OTLP request must carry `Authorization: Bearer <token>`. A request with no token
or a wrong one is refused by the collector itself, before the pipeline, and never reaches the raw bucket:

| Transport | Refusal                  |
|-----------|--------------------------|
| gRPC      | status `Unauthenticated` |
| HTTP      | `401 Unauthorized`       |

This is meant for **server-side senders**, which can keep a secret. Do not put the token in a browser or mobile
app; anything shipped to a client is public (browser senders are a separate, future design, see ADR 0020).

### Never expose the collector publicly

The token is one layer, not a perimeter. Whatever else you do:

* Keep the collector off the public internet. Compose publishes 4317/4318 on `127.0.0.1` by default; set
  `OBSERVER_OTLP_BIND` (for example `0.0.0.0`, or better one private interface address) only when other hosts
  must reach it, and only with a token set. On Kubernetes the collector Service is cluster-internal; think twice
  before enabling the chart's OTLP ingress.
* The collector speaks **plaintext**. A bearer token over plaintext is readable by anyone on the path, so any sender
  outside the host or cluster must reach it through TLS terminated in front of it (a reverse proxy or ingress).
* One token covers every Project. Anyone holding it can write into any Project, so treat it like a database
  password: give it only to senders you trust, and rotate it when a sender is retired.

### Turning it on

Generate a random token. Hex keeps it free of characters that need escaping in env files and headers:

```
openssl rand -hex 32
```

**Docker Compose.** Put it in `.env` next to `docker-compose.yml` (gitignored) or export it in the shell, then
recreate the collector:

```
# .env
OBSERVER_OTLP_TOKEN=<token>
```

```
docker compose up -d collector
```

The token selects the auth config by itself: a set, non-empty `OBSERVER_OTLP_TOKEN` makes compose start the
collector with `ingest-auth.bearer.yaml` merged over the gateway config; unset, it merges `ingest-auth.yaml`, which
adds nothing. The Valkey overlay does the same. To check it, send an empty OTLP/HTTP request with and without the
token:

```
curl -s -o /dev/null -w '%{http_code}\n' -H 'Content-Type: application/json' -d '{}' \
  http://localhost:4318/v1/traces                                   # 401
curl -s -o /dev/null -w '%{http_code}\n' -H 'Content-Type: application/json' -d '{}' \
  -H "Authorization: Bearer <token>" http://localhost:4318/v1/traces               # 200
```

**Helm.** Create the Secret yourself and point the chart at it:

```
kubectl create secret generic observer-ingest-auth --from-literal=otlp-token=<token>
```

```yaml
collector:
  ingestAuth:
    enabled: true
    existingSecret: observer-ingest-auth
    tokenKey: otlp-token                    # default
    previousTokenKey: otlp-token-previous   # default; optional key, used during a rollover
```

For a throwaway dev cluster you can instead set `collector.ingestAuth.token` and let the chart create the Secret;
never commit a real token in a values file. The chart's edge log agent (`logAgent.enabled`) is an OTLP sender
too, and is given the token automatically.

If the token variable is present but empty, the collector refuses to start rather than run with a guessable
credential. Look for a `no bearer token provided` error in its log.

### Sending the token from a server-side sender

Any OpenTelemetry SDK or collector can add the header. With the standard SDK environment variables:

```
OTEL_EXPORTER_OTLP_ENDPOINT=https://otlp.example.internal:4318
OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf
OTEL_EXPORTER_OTLP_HEADERS=Authorization=Bearer%20<token>
```

The OpenTelemetry spec percent-decodes `OTEL_EXPORTER_OTLP_HEADERS` values, so the space is written `%20`. If your
SDK predates that and sends `%20` literally (you will see 401s), use a literal space instead. The header name is
case-insensitive; gRPC senders send it as `authorization` metadata, which is the same thing.

From another collector (for example an edge agent forwarding to this one), set the header on its exporter:

```yaml
exporters:
  otlp:
    endpoint: collector.example.internal:4317
    headers:
      authorization: "Bearer ${env:OBSERVER_OTLP_TOKEN}"
```

### The API's own senders

The API sends OTLP to the collector in two places: its own self-telemetry (`OBSERVER_SELF_OTLP`) and the relay that
forwards the SPA's browser errors (`/ingest/client`, to `OBSERVER_SELF_OTLP_HTTP`). Both read the current token from
the same `OBSERVER_OTLP_TOKEN` the collector reads and send it as `Authorization: Bearer <token>`. With no token set
they send no header, as before. Compose passes `OBSERVER_OTLP_TOKEN` to the api service, and the Helm chart gives the
api the same Secret key whenever `collector.ingestAuth.enabled` is on, so there is nothing extra to configure.
With `api.selfTelemetry.enabled` and no endpoints of your own, the chart points self-telemetry at this release's
collector on `collector.service.grpcPort` and the relay at it on `collector.service.httpPort`
(`OBSERVER_SELF_OTLP_HTTP`); `api.selfTelemetry.otlp` and `.otlpHttp` override them. The
API reads the token at startup and never logs it. If `OBSERVER_SELF_OTLP` points at some other collector, that
collector receives the same header.

The relay serves the embedded connectors as well as the SPA. A batch may state the sending app's `serviceName`,
`serviceVersion` and `deploymentEnvironment`, but the browser's project key is public, so the relay only lets it
attribute, never create: a stated service or environment is used only when the project already has one by that name
(registered by the evaluator from OTLP telemetry, which the ingest token gates), and a stated version only when that
service already has it. Anything absent, malformed or unknown falls back to the `tamp-observer-web` service and
`OBSERVER_SELF_ENV`, with no version, and never costs the batch. The lookup is one batched query per request.
Error-level events also carry `exception.message`, and `exception.type` when the sender knows the error's class (only
.NET exceptions forwarded from WebAssembly do); `exception.type` is what Issues group by, and an event without one
groups by its message as before.

### Rotating the token

The collector accepts two tokens at once, so senders never all have to switch at the same instant. The token is
read at startup, so each step that changes it restarts the collector (OTLP senders retry through the brief gap).

1. **Add the new token alongside the old one.** Make the new token current and keep the old one as previous:
   * Compose: `OBSERVER_OTLP_TOKEN=<new>` and `OBSERVER_OTLP_TOKEN_PREVIOUS=<old>` in `.env`, then
     `docker compose up -d collector`.
   * Helm: set `otlp-token` to the new token and `otlp-token-previous` to the old one in the Secret, then
     `kubectl rollout restart deployment/<release>-tamp-observer-collector` (and the log agent DaemonSet, if
     enabled). A chart-created Secret rolls the pods by itself on `helm upgrade`.
2. **Move every sender to the new token.** Both are accepted throughout. The API reads the token at startup, so
   restart it too: `docker compose up -d api` (Compose), or
   `kubectl rollout restart deployment/<release>-tamp-observer-api` (Helm). A chart-created Secret rolls the api with
   the collector on `helm upgrade`.
3. **Retire the old token.** Remove `OBSERVER_OTLP_TOKEN_PREVIOUS` (Compose) or the `otlp-token-previous` key
   (Helm) and restart the collector again. The old token is now refused.
