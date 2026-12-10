# ADR 0026: The browser error front door: an anonymous JSON adapter that re-enters ingestion as OTLP

* Status: Proposed
* Date: 2026-12-10
* Deciders: scott
* Tracking: TOBS-232

## Context and Problem Statement

ADR 0009 fixes the protocol boundary at two front doors, OTLP for everything and one session/replay endpoint, and
says that "adding a third door would require its own ADR justifying the break". A third door exists:
`POST /ingest/client` (`src/Tamp.Observer.Api/Program.cs`). The observer's own SPA (`frontend/src/lib/sink.ts`) and
the embedded connectors (`frontend/src/lib/connector/errors.ts`, the Blazor connector) post captured browser errors
and warnings to it. It was built under ADR 0018 (connectors) and is described from the outside by ADR 0025
(cross-origin), but no ADR justifies it as a door. This is that ADR. It describes the door as built and records its
open items; it does not change it.

### Why a browser does not send OTLP itself

OpenTelemetry has browser SDKs, and a browser could in principle post OTLP/HTTP straight to the collector. In this
product it cannot, for reasons that are about the deployment, not the protocol:

* **The collector's ingest is authenticated with a server-held secret.** ADR 0020 puts a shared bearer token on the
  OTLP receivers. A browser cannot hold a secret: anything it sends, every visitor can read. Giving the browser the
  token would make the token public and the authentication void.
* **The collector is not meant to face the internet, or browsers.** ADR 0020 binds it where only trusted senders
  reach it, and the hosted deployments put it behind an access gateway. It also answers no CORS preflight, so a
  browser on another origin could not post to it anyway.
* **A browser's claims about identity need a lookup the collector cannot make.** The collector is deliberately dumb
  (ADR 0004): it cannot see Projects, Services or Versions. A browser key is public, so a browser may only attribute
  its errors to a Service, Environment and Version the Project already has (TOBS-104); otherwise any visitor could
  invent Services in any Project whose key is in a page. Enforcing that needs the database, which the API has.
* **The browser's error shape is small and fixed.** A captured error is a message, a stack, a URL, a kind and a few
  context fields. A small JSON body keeps the browser bundle free of an OTLP exporter and lets the server, not the
  page, decide what the record looks like.

So the browser talks to the API, which can look things up and holds the ingest token, and the API turns what the
browser sent into OTLP.

## Decision Drivers

* **One protocol into the pipeline.** Whatever a browser sends, the collector, the raw bucket and the evaluator see
  OTLP only (ADR 0004, ADR 0009 section 1). No second admission path, no second redaction path.
* **A public key may attribute, never create** (TOBS-104).
* **Bounded by construction.** The door accepts a fixed shape with size, count and length limits, so a sender cannot
  use it to write arbitrary telemetry.
* **The floor is unaffected.** With no relay configured the door drops batches quietly and nothing else changes.

## Decision

### 1. What it accepts

`POST /ingest/client`, anonymous, `application/json`, a `ClientTelemetryRequest` (`src/Tamp.Observer.Api/Contracts.cs`):

* batch context: `sessionId`, `userAgent`, and optionally `serviceName`, `serviceVersion`, `deploymentEnvironment`;
* `events`: each a `kind`, `level` (`error` or `warn`), `message`, `url`, `status`, `stack`, `atUnixMs` and optional
  `exceptionType`.

There is no free-form attribute map. A browser cannot choose an attribute key.

### 2. Authentication: anonymous, keyed by a public project key

The `X-Tamp-Project-Key` header names the Project. It is trimmed (TOBS-192) and is a routing label, not a secret
(ADR 0020): every visitor's browser holds it. There is no user token, no origin check and no per-sender credential.

The API looks the key up before relaying, and refuses an unknown key with `401`. That is a difference from the OTLP
door, where an unknown key is accepted by the collector and the evaluator quarantines the resource with its bytes
(ADR 0004). Neither door admits it. The browser door refuses earlier because the sender is public: a quarantine
record per anonymous batch would be a free way to fill the quarantine.

### 3. Limits

All read from the API's environment (`src/Tamp.Observer.Api/IngestLimits.cs`, TOBS-125):

| Limit | Setting | Default | Over it |
|---|---|---|---|
| Body size | `OBSERVER_CLIENT_MAX_BATCH_KB` | 1024 KB | `413`, the body is never held whole |
| Events per batch | `OBSERVER_CLIENT_MAX_EVENTS` | 100 | `413` |
| Characters per string field | `OBSERVER_CLIENT_MAX_FIELD_CHARS` | 16384 | cut, marked with an ellipsis, the batch kept |

Identity values that are malformed (control characters, markup, overlong) are dropped and fall back to the defaults
(`ClientAttribution`), never failing the batch. An empty batch is `204`.

### 4. Conversion to OTLP, and the relay

`ClientTelemetry.BuildOtlpLogs` turns a batch into one OTLP/JSON `resourceLogs` document:

* resource: `tamp.project.key` (the trimmed header), `service.name`, `service.version` when accepted, and
  `deployment.environment`;
* identity: the stated service, environment and version are used only when the Project already has them
  (`ClientIdentityResolver`); otherwise `tamp-observer-web`, this deployment's environment and no version;
* each event becomes one log record: `ERROR` (17) or `WARN` (13), body the message, the event's time (or now), and the
  attributes `tamp.session.id`, `client.kind`, `url.full`, `http.response.status_code`, `exception.type` (validated)
  and `exception.message` for errors, `exception.stacktrace` and `user_agent.original`.

`ClientTelemetryRelay` posts the document to the collector's OTLP/HTTP receiver at `{endpoint}/v1/logs`, where the
endpoint is `OBSERVER_SELF_OTLP_HTTP`, or `OBSERVER_SELF_OTLP` moved to the HTTP port, and attaches the collector
ingest token (ADR 0020) when one is configured. A non-2xx reply or a transport failure is `502` to the browser, whose
sink requeues the batch. With no endpoint the relay is off and the door answers `202` without looking anything up.

### 5. Where it lands

From the collector on, a browser batch is indistinguishable from any OTLP/HTTP log export. The receiver decodes the
JSON, the raw bucket exporter writes it as OTLP protobuf (`plog.ProtoMarshaler`, `src/collector/rawfileexporter`), and
the evaluator admits it like any other item: it resolves the Project again from `tamp.project.key` (a Project
deleted between the API's lookup and admission is quarantined, as on the OTLP door), registers or finds the Service,
Environment and Version, gates sensitive attribute keys, runs the credential scan when it is on (TOBS-213), groups
error records into Issues (ADR 0015) and writes them to the same store the read API serves.

`FrontDoorParityTests` (`tests/Tamp.Observer.Api.Tests/`) holds this: the same error sent through OTLP and through
this door, for one Project, gets the same admission, the same Project, Service, Environment and Version, the same
masking, one Issue counting both, and reads back the same through `/api/projects/{id}/logs`; and an unknown key is
admitted by neither.

### 6. Its place in ADR 0009's boundary

This door is a third entry point for a sender, but not a third protocol into the pipeline. It is an **adapter in the
API** that terminates a small, fixed JSON shape and re-enters ingestion as OTLP through the one collector door. ADR
0009's purpose, a single protocol and a single admission path for request/response telemetry, holds. What the door
adds is what ADR 0009 counts as the cost of a door: attack surface, an auth story (a public key) and maintenance.
The replay door (ADR 0009 section 2, ADR 0010) is different in kind: its data goes to the replay metadata and blob
stores and never reaches the raw bucket or the evaluator.

## Consequences

### Positive

* Browser errors become Issues, logs and alerts with no second admission, redaction or grouping path: one set of
  evaluator rules covers them, and a change there covers both doors.
* The ingest token stays server-side; the collector stays private.
* A public key can attribute errors to what a Project has, never create Services, Environments or Versions.
* The browser bundle carries no OTLP exporter.

### Negative

* **The API relays around the collector's bearer token on behalf of anonymous senders.** Anyone holding a project key
  can write ERROR and WARN logs into that Project, and so open new Issues and fire new-issue alerts (ADR 0015, ADR
  0016). The shape bounds what they can write, not how much.
* **An extra synchronous hop.** Each batch waits on an API-to-collector round trip; a collector outage is a `502`
  the browser has to retry.
* **The door confirms which keys exist** (`401` for an unknown key, `202` for a known one), and answers `202` to any
  key while the relay is off.
* **Masking depends on the opt-in scan.** Because a browser cannot choose attribute keys, key-based gating never has
  anything to gate on this door. Credential-shaped text in a URL, message or stack (an `access_token` in a query
  string, a token in an error message) is masked only when the credential scan is on, and it is off by default. This
  is the same rule as the OTLP door, but on this door it is the only server-side masking there is. The Blazor
  connector scrubs secret-shaped values from messages and drops query strings from URLs before sending
  (`src/Tamp.Observer.Connector.Blazor/README.md`), which helps honest senders and binds no one else.

### Neutral

* The door is not a protocol: it can be replaced by direct OTLP from browsers if a browser-safe credential and a
  browser-facing collector ever exist (ADR 0020 follow-ups, ADR 0025 option 2c), without touching the evaluator.

## Open items (not built)

* **No origin check.** The API has no CORS support at all, so only same-origin pages and same-origin relays work, and
  there is no allowlist of origins per Project. ADR 0025 proposes one, and is explicit that an origin check is not
  authentication.
* **No rate limit and no quota.** Nothing limits requests per key, per client address or per Project per day. ADR 0025
  section 4 proposes rate limits, quotas and an Issue-creation cap for browser-sourced logs.
* **Key existence.** Answering an unknown key the same way as a known one, as ADR 0025 suggests.
* **The door count is pinned (TOBS-233).** `AnonymousRoutesTests` (`tests/Tamp.Observer.Api.Tests/`) lists every
  route a caller reaches without a token, the three `/ingest` doors among them, and fails, naming this ADR and ADR
  0009, when the set changes; it also checks that each `/ingest` door refuses a request without a project key.
* **Whether the credential scan should be on for browser-sourced logs by default**, given it is the only masking that
  can apply to them.

## Links

* The boundary this door is the third entry to: ADR 0009 (TOBS-9). The replay door: ADR 0010 (TOBS-10), ADR 0024
  (TOBS-39).
* The dumb collector and the evaluator it relays into: ADR 0003 (TOBS-3), ADR 0004 (TOBS-4).
* The ingest token it relays with: ADR 0020 (TOBS-86).
* Connectors that post to it: ADR 0018 (TOBS-21).
* Issues and alerts it can open: ADR 0015 (TOBS-16), ADR 0016 (TOBS-17).
* Cross-origin use, origin allowlists and abuse controls: ADR 0025 (TOBS-105).
* Code: `src/Tamp.Observer.Api/Program.cs` (`/ingest/client`), `src/Tamp.Observer.Api/ClientTelemetry.cs`,
  `src/Tamp.Observer.Api/IngestLimits.cs`, `frontend/src/lib/sink.ts`, `frontend/src/lib/connector/errors.ts`.
* Spike: `tests/Tamp.Observer.Api.Tests/FrontDoorParityTests.cs` (TOBS-232).
