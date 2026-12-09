# ADR 0016: Alerting on new/regressed Issues, with pluggable notification channels

* Status: Proposed
* Date: 2026-10-02
* Deciders: scott
* Tracking: TOBS-17 (delivery outbox: TOBS-128)

## Context and Problem Statement

The Issue model (ADR 0015) turns a stream of errors into actionable Issues. The next step is telling
someone: fire an alert when a **new** Issue appears or a resolved one **regresses**. Two questions:
what detects the alert, and where does it go.

Deployments span the full audience (ADR 0001): a dev shop wants Slack or Telegram in minutes; a
locked-down enclave must not reach any cloud. The architecture doc's first cut said "air-gap-appropriate
channels only (NO cloud notifier)". That is the ceiling's stance, not the identity. Floor-to-ceiling
means we **offer many channels** and let the deployment's enforcement posture decide which are allowed.

## Decision Drivers

* **One alerting core, many sinks.** The rule that decides "this is alert-worthy" is engine logic; the
  delivery is a channel. They must be decoupled so channels are added without touching the core.
* **Operators enable the channels they want.** Zero, one, or several, from whatever the build supports.
* **Delivery must never block ingest.** A down Slack webhook or a hung SMTP relay cannot stall the pipeline.
* **Air-gap is a posture, not a fork.** Cloud channels are reachback; in a locked enclave they must be
  genuinely unavailable, using the enforcement gate (ADR 0002), not a separate code path.

## Decision

### 1. An alerting core that emits alert events

The Issue projection (ADR 0015) is the rule source for this iteration: when it **creates** an Issue it
emits a `NewIssue` alert; when it flips an Issue to **Regressed** it emits a `RegressedIssue` alert. Each
alert is a small, channel-agnostic record (project/service/issue ids, title, error type, count, version).
Richer rules (error-rate spikes, thresholds, silence/heartbeat) are additive on the same core later.

**Health alerts (TOBS-33).** A third kind, `Health`, comes from the API's health watcher rather than the Issue
projection: it is sent when a health warning opens in the persisted health-event log and again when it resolves
(Storage & health, design 7.8). It is instance-wide (no project, service or issue ids), carries the component,
rule, severity, message and start (and end, on resolve), and goes through the same channels, enforcement gate and
routing matrix as the issue kinds, with its own "Health warning" row. The watcher reads the saved channel settings
on each delivery attempt, like the evaluator. The API has no environment-configured fallback channels, so with no
channel enabled in the saved settings a health alert is logged but not sent. An admin can also send any logged event to a
chosen channel by hand from the Storage & health page.

### 2. Pluggable channels behind one interface

Delivery is a dial, like storage (ADR 0006) and the raw bucket (ADR 0004): one `INotificationChannel`
(`Name`, `IsReachback`, `SendAsync`). Implementations ship for **SMTP, Telegram, and Slack** now; internal
webhook, syslog, and a dashboard badge are future. The operator **enables one or more** supported channels
by configuration; the core does not know or care which.

### 3. A dispatcher fans out to the enabled channels

An `IAlertDispatcher` holds the enabled channels and sends each alert to each. Per-channel failures are
isolated: a bad channel never blocks the others or the pipeline. Delivery runs off the ingest path through a
transactional outbox (section 6).

**Alert history (TOBS-99).** After the fan-out the dispatcher hands each alert, with what every enabled channel
did with it (sent, failed with the reason, skipped by the enforcement gate, or not routed), to an `IAlertRecorder`.
The Postgres recorder appends it to a plain table in the system of record, shared by the evaluator (issue alerts)
and the API's health watcher (health alerts), read by the Alerts page and issue detail and pruned by the retention
pass with its own keep window. Since TOBS-128 the outbox delivery worker writes the history row in the same
transaction that marks the alert delivered, so each alert is recorded exactly once; a failed write leaves the alert
to be completed on a later attempt, and it can never fail ingest or a health tick. The history is the record of what
happened; redelivery is the outbox's job (section 6).

### 4. Enforcement decides which channels are allowed (air-gap reconciliation)

A channel declares whether it is **reachback** (leaves the installation's network). Cloud channels
(Telegram, Slack) are reachback; an internal SMTP relay, internal webhook, and syslog are not. The
dispatcher asks the enforcement gate (ADR 0002): under enforcing/locked, `Loosening.ComponentReachback`
is refused, so reachback channels are **skipped entirely** (the path is absent, not merely disabled).
This is the concrete reconciliation of the doc's "no cloud notifier": cloud channels are offered, and are
unavailable precisely when the deployment is locked down. Non-reachback channels always deliver.

### 5. Channel configuration

Each channel is configured by its own settings (endpoint/token/recipients), the same per-component shape
the OTel collector exporters use. Secrets come from configuration / the environment; nothing is hardcoded.

### 6. A transactional outbox carries every alert (TOBS-128)

Dispatching inline proved wrong on two counts. Delivery ran inside the evaluator's ingest loop, so one unresponsive
SMTP server (default 100 s client timeout) stalled all ingest for about that long per alert. And it ran after the
admit commit but before the raw-bucket acknowledgement, so a restart mid-send, or a database blip before the channel
settings read, processed the item again: its telemetry stored twice, its Issue counted twice, and the NewIssue alert
never sent (the second pass found the Issue already existing).

* **Written with the change that raised it.** An Issue alert is written to `observer.observer_alert_outbox` in the
  same Postgres transaction as the Issue write (the admit batch carries it to the sink; on the ClickHouse tier the
  Issues still commit in Postgres, before the telemetry write, so the guarantee is the same). A Health alert is
  written in the same transaction as the health-event log row that opens or resolves the event. An alert exists
  exactly when its cause committed.
* **Acknowledged straight after the commit.** The admit write is the last step of processing an item; the
  acknowledgement follows it with nothing slow in between.
* **Delivered by a separate worker.** Each host runs a delivery worker for the alerts it raised (the evaluator for
  Issue alerts, with its env fallback channels and Issue links; the API for Health alerts). It claims one due alert at a
  time with `FOR UPDATE SKIP LOCKED` and a lease, so replicas never share an alert and an alert whose worker died is
  claimed again once the lease lapses. Channels, routing and the enforcement gate are read fresh on every attempt.
* **Bounded, retried, recorded once.** Every channel send has a short configurable timeout. A channel that accepts
  the alert is saved as sent at once and never sent it again; a failed channel is retried with exponential backoff to
  a cap, up to a maximum number of attempts, after which the alert is recorded with the failure. Completing the alert
  and appending it to the alert history are one transaction, fenced by the claim token.
* **Deduplicated by id.** An alert's id is derived from its cause (raw-bucket receipt, kind and Issue fingerprint; or
  health event id and open/resolve), and the outbox insert ignores an id already present. Delivered rows are kept for
  the alert history's keep window, so a second write of the same alert is not sent again.

What remains: no channel takes an idempotency key, so a channel that accepted an alert just before its worker died
(before the success was saved), or one that ignored the timeout and finished anyway, is sent it again. And admission
itself is still not idempotent by receipt: an evaluator that dies (or fails to acknowledge) between the admit commit
and the acknowledgement processes the item again, duplicating its telemetry and Issue count; that window is now only
the acknowledgement itself, and the alert is not affected (it was committed with the first pass, and the second pass
raises none because the Issue already exists).

## Consequences

### Positive

* Alerting value in minutes for a dev shop (enable Slack/Telegram), and a safe default for an enclave
  (cloud channels structurally off under lock), from one codebase.
* New channels are isolated additions implementing one interface.
* A flaky channel degrades to "that channel missed an alert", never to a stalled pipeline.

### Negative / accepted costs

* **A long channel outage still ends in a recorded failure, not a delivery.** Retries are capped (TOBS-128); an
  alert whose channel stays down past the last attempt is recorded as failed in the alert history.
* **The reachback classification is per-channel and coarse** (e.g. external SMTP is really reachback too).
  Accepted: the common internal-relay case is right, and operators pick channels deliberately.

### Neutral / future-facing

* Spike/threshold/heartbeat rules, alert routing per Environment/Project, de-duplication and rate limiting are
  future work on the same core. The durable outbox landed with TOBS-128 (section 6).
* Dispatch currently uses the instance-level enforcement gate for the reachback decision (reachback is a
  deployment property); per-project overrides can refine it later.

## Links

* The rule source (new/regressed detection): ADR 0015 (TOBS-16).
* The enforcement gate that gates reachback channels: ADR 0002 (TOBS-2).
* Channel-config shape mirrors the collector exporter config: ADR 0003.
* Originating design note: `docs/holdfast-architecture.md`, "App feature inventory" (Alerting).
