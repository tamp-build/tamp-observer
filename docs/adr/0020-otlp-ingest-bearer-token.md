# ADR 0020: OTLP ingest authentication starts as a shared-secret bearer token

* Status: Proposed
* Date: 2026-12-08
* Deciders: scott
* Tracking: TOBS-86

## Context and Problem Statement

Ingestion has no authentication. The collector's OTLP receivers (ADR 0003, ADR 0009) accept anything that reaches
them, and the evaluator admits a payload whose `tamp.project.key` names an existing Project (ADR 0004, ADR 0007).
That key is a routing label, not a secret: it is visible in every payload and in every sender's configuration, so
anyone who can reach the collector can write telemetry into any Project whose key they can guess or observe.

So far the only protection has been the network: the collector was meant to sit where only trusted senders can
reach it. The first real consumer outside that boundary is a **server-side sender**, a process that can hold a
secret. The question is the smallest piece of authentication that makes it safe to accept OTLP from such a sender,
without closing off the options the platform will need later.

## Decision Drivers

* **Reject at the front door.** An unauthenticated payload should be refused by the collector itself, before the
  pipeline, so it never reaches the raw bucket or costs the evaluator anything (ADR 0004 keeps the collector dumb
  and fast; refusing early fits that).
* **Standard, not bespoke.** OTLP senders already know how to send a header. Prefer a stock collector component
  over code of our own (ADR 0003: we compose the real Collector).
* **The dev floor must not change.** `docker compose up` with nothing configured must keep working exactly as it
  does today (ADR 0001 floor-first).
* **Rotation without an outage.** Changing the secret must not require every sender to switch at the same instant.
* **Secrets stay out of images and the repo.** The token comes from the deployment's environment or secret store.

## Considered Options

1. **Network controls only** (status quo): bind the collector privately and trust everything that can reach it.
2. **Shared-secret bearer token** on both OTLP receivers, via the contrib `bearertokenauth` extension.
3. **Mutual TLS** with client certificates.
4. **Per-project tokens** checked by the evaluator, or by a custom collector authenticator.
5. **Signed, short-lived tokens from an external issuer** (OIDC/JWT) verified against a published key set.

## Decision Outcome

Chosen option: **2, a shared-secret bearer token**, plus tighter network defaults from option 1. It is the smallest
change that lets a server-side sender cross the network boundary safely, it uses a stock component, and it leaves
options 4 and 5 open as later layers rather than replacing them.

### What is built

* The `bearertokenauth` extension from opentelemetry-collector-contrib is added to the ocb manifest at the same
  release as the other contrib components.
* Auth is a **config fragment** merged after the gateway config with a second `--config`:
  `config.ingest-auth.bearer.yaml` (on) or `config.ingest-auth.yaml` (off, adds nothing). The gateway configs
  themselves are unchanged, so the floor, the Valkey tier, and any future gateway config all get auth the same way.
* When on, both receivers require `Authorization: Bearer <token>` (gRPC metadata or HTTP header). A missing or
  wrong token is refused by the receiver: gRPC `Unauthenticated`, HTTP 401. Nothing reaches the raw bucket.
* The token is read from `OBSERVER_OTLP_TOKEN`. A second accepted token, `OBSERVER_OTLP_TOKEN_PREVIOUS`, allows a
  rollover (the extension's `tokens` list; verified present in the pinned release). Unset, it falls back to the
  current token.
* **Fail closed.** The extension does not reject an empty entry in its `tokens` list, and an empty entry makes the
  literal gRPC metadata value `Bearer ` an accepted credential (observed while building this). The fragment
  therefore carries two inert guard instances whose single-`token` validation refuses to start the collector when
  either variable is set but empty.
* **Compose** selects the fragment from the token itself (a set, non-empty `OBSERVER_OTLP_TOKEN` selects the bearer
  fragment), and publishes 4317/4318 on `127.0.0.1` by default, with `OBSERVER_OTLP_BIND` to opt in to other
  interfaces. **Helm** selects it with `collector.ingestAuth.enabled`, reading the token from an existing Secret
  (or a chart-created one for dev). The edge log agent, an in-cluster OTLP sender, sends the token when auth is on.
* The behaviour is pinned by Go tests that run the shipped config files in an in-process collector built from the
  same components (`src/collector/configtest`, run by the `CollectorTest` target).

### Consequences

* Good: a server-side sender can be given access without trusting its whole network.
* Good: no new code in the data path; the floor is untouched when no token is set.
* Bad: one token for every sender. Anyone holding it can write into **any** Project; the project key still only
  routes. Revoking one sender means rotating everyone.
* Bad: the token is only as private as the transport. The collector speaks plaintext, so anything that leaves the
  host or cluster must go through TLS terminated in front of it.
* Bad: rotation needs a collector restart, because the token is read from the environment at startup.
* Neutral: in-stack senders that predate this (the API's own self-telemetry and its browser-telemetry relay) had to
  learn the token. They read the same `OBSERVER_OTLP_TOKEN` and send it when it is set (TOBS-92); Compose and the
  Helm chart hand it to the API alongside the collector.

## Follow-ups (not built)

* **Per-project tokens.** Bind a credential to a Project so a leaked token exposes one Project, and so revocation
  is per sender. Likely a custom authenticator (or evaluator-side check) mapping token to Project and rejecting a
  payload whose `tamp.project.key` does not match.
* **Browser and mobile senders.** These cannot hold a secret, so a bearer token does not apply. They need a
  *public* per-project key plus abuse controls: an origin allowlist, rate limits, and payload size caps, so a key
  scraped from a page cannot be used to flood or poison a Project.
* **External token issuers.** Signed, short-lived tokens issued by an identity provider and verified against its
  published key set (for example the contrib OIDC authenticator, consistent with ADR 0013's external-only authN),
  so senders never hold a long-lived shared secret and rotation is the issuer's job.
* **mTLS** for collector-to-collector and other fixed, infrastructure-level senders, if a deployment wants
  transport identity rather than a header.
