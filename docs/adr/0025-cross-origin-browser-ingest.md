# ADR 0025: Cross-origin browser ingest: per-project origins, preflight, and abuse controls for a public key

* Status: Proposed
* Date: 2026-12-09
* Deciders: scott
* Tracking: TOBS-105

## Context and Problem Statement

Browsers send two things to tamp-observer: replay chunks (`POST /ingest/replay`, with `GET /ingest/replay/policy`
read first) and captured errors (`POST /ingest/client`). Both are anonymous and keyed by the `X-Tamp-Project-Key`
header (`src/Tamp.Observer.Api/Program.cs`). The observer's own SPA is served by the same host (`UseStaticFiles` and
the `index.html` fallback in `Program.cs`), so its requests are same-origin and need nothing else.

An embedding app is different. The Blazor connector's `IngestEndpoint` may be an absolute URL of the observer API or
a path on the app's own origin that the app's reverse proxy forwards
(`BlazorConnectorSettings.NormalizeEndpoint`, `src/Tamp.Observer.Connector.Blazor/BlazorConnectorSettings.cs`). The
connector's README ("Ingest endpoint") says a cross-origin endpoint "needs the tamp-observer API to allow your app's
origin in CORS" and that the same-origin path "avoids that entirely and is the simplest setup".

The API has no CORS support at all: there is no `AddCors`, `UseCors` or `Access-Control-*` anywhere under `src/`. A
cross-origin request with a JSON body and a custom header is not a "simple" request, so the browser sends a preflight
`OPTIONS` first, gets no CORS headers back, and blocks the real request. What the recorder does then, today:

* the policy read fails, and `resolveMaskingLevel` (`frontend/src/lib/replay/masking.ts`) fails closed to strict;
* every chunk post throws, and `recorder.ts` requeues the batch with no cap, so the buffer grows in the visitor's tab
  for as long as the page records (ADR 0024 section 2 covers the cap; since TOBS-125 the recorder holds at most
  `MAX_PENDING_CHUNKS` chunks and drops the oldest past that, `frontend/src/lib/replay/recorder.ts`);
* the error sink's post throws and requeues, bounded at 100 events (`frontend/src/lib/connector/errors.ts`).

So a cross-origin `IngestEndpoint` is documented as possible and does not work. This ADR is about what it would take
to make it work safely, and where it should not be used even then.

### What the key is, and what it can do today

The project key is a routing label, not a secret (ADR 0020). In a browser it is public by construction: every visitor
has it. Reading the front door code, a holder of a project key can:

| Endpoint | Can | Cannot |
|---|---|---|
| `POST /ingest/replay` | Create any number of sessions in that project; append chunks to any session id in it, including one it did not start, if it knows that UUID; state first-write-wins session attributes (`ReplaySessionAttributes`, `src/Tamp.Observer.Api/ReplayIngest.cs`); consume blob storage without limit (ADR 0024). | Store a chunk that does not claim strict masking when the project enforces it (`ReplayMaskingPolicy.Refusal`). The claim is not verifiable: a hostile sender can claim strict over anything. The gate protects against misconfigured honest recorders, not hostile ones. |
| `GET /ingest/replay/policy` | Learn whether the project enforces strict masking. | Anything else. |
| `POST /ingest/client` | Write ERROR and WARN logs into the project. The API relays them to the collector **with the server-held ingest token** (`ClientTelemetryRelay` applies `CollectorIngestToken`, `src/Tamp.Observer.Api/ClientTelemetry.cs`), so this is a deliberate path around ADR 0020's bearer token, bounded by the shape `ClientTelemetry.BuildOtlpLogs` builds. Error logs are grouped into Issues by the evaluator (ADR 0015), so the key can **create new Issues and therefore new-issue alerts** (ADR 0016). | Create a service, environment or version: a stated one is used only if the project already has it (`ClientIdentityResolver`, TOBS-104), otherwise the default service and this deployment's environment. Write spans or metrics. Read anything. |

Two smaller observations: an unknown key gets `401` and a known one does not, so the front door confirms which keys
exist (keys are often short, readable slugs); and `/ingest/client` answers `202` before looking the project up when
the relay is off.

## Decision Drivers

* **CORS is not authentication.** It is enforced by browsers, on behalf of the page's user. Any non-browser client
  can send any `Origin` header or none. An origin allowlist stops *other websites* from making their visitors'
  browsers post to a project, and stops accidental misuse; it does nothing against a script. Every abuse control has
  to hold without it.
* **Off by default.** With nothing configured, behaviour stays exactly as today: no CORS headers.
* **Same-origin relay stays the recommended path.** CORS is for apps that have no backend of their own to relay
  through.
* **Preflights are unauthenticated and frequent.** Answering one must not cost a database round trip, or the
  preflight becomes the cheapest way to load the API.
* **Owned per project, changed under RBAC** (ADR 0013): allowed origins are project settings, edited by whoever holds
  the project's policy capability, through the authorization chokepoint so the change can be audited later.
* **Enforcement mode applies** (ADR 0002): anything that widens who may send should be a candidate loosening.

## Considered Options

### 1. Whether to support cross-origin ingest at all

| Option | Trade-off |
|---|---|
| 1a. No: same-origin relay only, and fix the connector's README | Nothing to secure. Excludes static sites and apps whose only backend is a third-party API. |
| 1b. Yes, opt-in per project, with abuse controls shipped in the same change | Serves backend-less apps. Exposes the ingest door to the internet for those projects, which only rate limits and quotas make tolerable. |
| 1c. Yes, an instance-wide origin list from the environment | Smallest to build, but one list for every project means any allowed origin can post to any project whose key it knows. |

**Recommended: 1b.** If the deciders prefer to wait, 1a with a README correction is the honest interim: today the
README describes a setup the API cannot serve.

### 2. Where the allowed origins live, given that a preflight carries no header values

A preflight names the headers the real request will send (`Access-Control-Request-Headers`) but not their values,
so the server cannot see `X-Tamp-Project-Key` when it answers. A per-project decision at preflight time needs a
different source:

| Option | What it is | Trade-off |
|---|---|---|
| 2a. Union at preflight, exact check on the request | The preflight is allowed if the `Origin` is on **any** project's list (an in-memory set, refreshed when a project's list changes). The real request, which does carry the key, is then checked against **that** project's list and refused with `403` on a mismatch. | No wire change. An origin allowed for project A can complete a preflight for project B's endpoint, but its real request is refused, so it learns nothing it could not learn from A. |
| 2b. Key in the URL | `/ingest/{projectKey}/replay` or a query parameter, so the preflight URL names the project. | Exact at preflight; a breaking change for every recorder, and keys end up in access logs (they are public anyway). |
| 2c. A separate public browser key | Mint per-project browser keys, distinct from the project key that routes OTLP, each with its own origin list and quotas; revocable and rotatable without touching server-side senders. Combines with 2a or 2b. | The clean long-term shape: a leaked or abused browser key is rotated alone. More to build (key management UI, storage, migration from today's use of the project key). |

**Recommended: 2a now, stored on the Project; 2c as the follow-up** once there is a key-management surface.

Origins are matched exactly on scheme, host and port, normalised. Wildcards (`*`, or `https://*.example.com`) are not
accepted by default. A proposal for the deciders: a wildcard entry, and any `http:` origin other than loopback, is a
new **loosening** refused under enforcing mode (ADR 0002), next to `SubStrictPiiMasking`
(`src/Tamp.Observer.Domain/Enforcement.cs`).

### 3. Preflight handling

* **Scope:** only `/ingest/replay`, `/ingest/replay/policy` and `/ingest/client`. Never `/api/*`, which is
  OIDC-protected and same-origin only, and never `/config.json`.
* **Answer:** `Access-Control-Allow-Origin` echoing the request's origin (never `*`), `Vary: Origin`,
  `Access-Control-Allow-Methods: GET, POST`, `Access-Control-Allow-Headers: Content-Type, X-Tamp-Project-Key` (plus any
  header ADR 0024 adds), and `Access-Control-Max-Age` so a recorder posting every 5 s does not preflight every chunk
  (browsers cap the value: Chromium at two hours).
* **No credentials.** The recorder and the error sink send no `credentials` option, so cross-origin requests carry no
  cookies, and `Access-Control-Allow-Credentials` is never sent. That keeps the browser key the only credential and
  keeps the app's cookies away from the observer.
* **Placement:** ASP.NET Core's CORS middleware with a named policy applied to the ingest endpoints, ahead of
  authentication, with a custom policy provider reading the in-memory origin set. A preflight from an origin that no
  project allows gets no CORS headers (the browser blocks), at no database cost.
* **The unload flush.** A cross-origin `keepalive` request still needs its preflight, and browser support for
  preflighted keepalive requests has historically been uneven; `sendBeacon` cannot set `X-Tamp-Project-Key` at all.
  The last flush of a page is therefore the least reliable part of cross-origin delivery. Flushing on
  `visibilitychange` (ADR 0024 section 3) narrows it; a spike should measure it in current browsers before anyone
  relies on it.

### 4. Abuse controls

These ship with cross-origin support, not after it. They also protect the same-origin path, which is reachable by
any script that has the key.

| Control | Proposal | Notes |
|---|---|---|
| Rate limits | ASP.NET Core's built-in rate limiter, partitioned by key and by client address, token bucket, answering `429` with `Retry-After`. | Per process today (one replica). With several replicas, either accept per-replica limits or share counters (the Valkey tier exists). Client address behind a proxy needs forwarded-header handling with an explicit list of trusted proxies, or the limit is spoofable. |
| Size caps | Per-request caps on both endpoints (`413`). For `/ingest/client`: a maximum event count per batch (the clients send at most 25, `MAX_BATCH` in `frontend/src/lib/sink.ts` and `frontend/src/lib/connector/errors.ts`, but the server checks none), and server-side truncation of message, stack and URL lengths (the connector truncates before sending; `ClientTelemetry` passes whatever arrives through unbounded). For replay: ADR 0024 section 3. (Since built, TOBS-125: the server now caps the batch body, the event count and each string field, `IngestLimits` in `src/Tamp.Observer.Api/IngestLimits.cs`, and the replay chunk body; ADR 0026 section 3 has the settings.) | Truncate fields rather than refuse, as the identity rules already prefer dropping a bad value over failing a batch. |
| Per-project quotas | Daily ceilings on replay sessions and bytes, and on client events, configurable per project; `429` with a problem body once spent; usage shown on the Storage and health page. | A softer alternative is sampling: `/ingest/replay/policy` could return a sample rate the recorder applies, which fits ADR 0011/0012's capture policy. |
| Issue and alert flood | Cap how many *new* Issues browser-sourced logs may open per project per hour; beyond it, events still land as logs but group into an overflow Issue. | Without this a public key can page a team. Detail belongs to ADR 0015/0016; named here because this door is where it starts. |
| Session tampering | Covered by ADR 0024: chunks keyed by a segment UUID only the recording tab knows. | A stronger option, a per-session write token returned by the first chunk, is possible if the risk is judged higher. |
| Key existence | Answer an unknown key and a disallowed origin the same way. | Low value while keys are public, but free. |

### 5. The same-origin relay, and why an app with a backend should keep using it

A relay means the browser posts to a path on the app's own origin (for example `IngestEndpoint = "/observer"`) and the
app's reverse proxy forwards it to the observer. The browser never talks to the observer's origin, so there is no
preflight, no CORS configuration, and nothing for this ADR to secure on the observer's side. As built, the relay is a
plain forward: the browser's key still travels and still means what the table above says.

An app that has its own backend should keep relaying even once CORS exists, because:

* **The observer does not have to face the internet.** Only the app's proxy reaches it, which matches ADR 0020's
  posture (bind privately, admit trusted senders) and is the only posture an enclave install can take. The observer
  host also serves `/api` and the SPA; exposing it for ingest exposes those too unless the edge routes by path.
* **No per-origin configuration** to keep in step with the app's domains, and no preflight round trips.
* **The app can filter first.** Its backend knows its own users: it can drop bot traffic, record only signed-in
  sessions, and rate-limit per user before anything reaches the observer, which a public key alone cannot do.
* **It is the way to retire the public key.** When per-project or issued tokens exist (ADR 0020 follow-ups), the
  relay can attach a server-held credential, and the project can stop accepting browser keys from the internet
  altogether. A direct cross-origin sender can never do that.
* **First-party requests** are less likely to be caught by content blockers that target third-party telemetry hosts.

The cost is one proxy route in the app. The Blazor README already recommends this; the observer's own SPA is the
degenerate case (it is the same origin).

## Decision Outcome

Nothing is decided here. The recommended set, for the deciders:

1. Keep the same-origin relay as the default and recommended path, and say so first in the connector README.
2. Support cross-origin ingest opt-in per project (option 1b): an allowed-origins list on the Project, exact match,
   edited under RBAC; empty means no CORS, exactly as today.
3. Preflight from an in-memory union of allowed origins, the real request checked against its own project's list
   (option 2a), no credentials, a long `Max-Age`, ingest endpoints only.
4. Ship rate limits, size caps and per-project quotas in the same change, applied to both same-origin and
   cross-origin traffic, with `429`/`413` answers the recorder obeys (ADR 0024 section 2).
5. Follow-ups: separate, rotatable public browser keys (2c); wildcard and plain-`http:` origins as an enforcement
   loosening; an Issue-creation cap for browser-sourced logs.

## Consequences

If the recommendations are taken:

### Positive

* Apps with no backend can use replay and error capture, which the README already promises.
* The abuse controls protect today's same-origin path too, which has none.
* The default does not move: no origins configured means no CORS, and the floor is unchanged.

### Negative

* The ingest door becomes deliberately internet-facing for projects that opt in, defended only by rate limits and
  quotas; a determined sender with the key can still spend a project's quota (a denial of capture, not of the
  observer).
* Per-project origin lists are a new admin surface to build, show, and later audit.
* Rate limits are per replica until counters are shared.

### Neutral

* An origin check stops cross-site misuse in browsers, nothing more. This ADR says so in order that no later design
  leans on it as authentication.

## Links

* The front door and why it is separate from OTLP: ADR 0009 (TOBS-9), ADR 0010 (TOBS-10).
* The bearer token this door relays around, and its browser follow-up: ADR 0020 (TOBS-86).
* RBAC and the authorization chokepoint for editing origins: ADR 0013 (TOBS-13).
* Enforcement loosenings: ADR 0002 (TOBS-2). Capture policy and sampling: ADR 0011 (TOBS-11), ADR 0012 (TOBS-12).
* Issues and alerts a public key can create: ADR 0015 (TOBS-16), ADR 0016 (TOBS-17).
* Chunk limits, retries and backpressure: ADR 0024 (TOBS-39).
* Browser identity rules: TOBS-104, `src/Tamp.Observer.Api/ClientTelemetry.cs`.
* Code: `src/Tamp.Observer.Api/Program.cs` (`/ingest/replay`, `/ingest/replay/policy`, `/ingest/client`),
  `src/Tamp.Observer.Connector.Blazor/README.md` ("Ingest endpoint"), `frontend/src/lib/replay/recorder.ts`,
  `frontend/src/lib/replay/masking.ts`, `frontend/src/lib/connector/errors.ts`, `frontend/src/lib/sink.ts`.
