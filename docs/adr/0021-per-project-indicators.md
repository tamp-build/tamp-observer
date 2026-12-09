# ADR 0021: Per-project indicators: declared queries over generic OTLP, pre-aggregated, shown before dashboards

* Status: Proposed
* Date: 2026-12-08
* Deciders: scott
* Tracking: TOBS-93

## Context and Problem Statement

Ingestion is generic OTLP (ADR 0009): any span, log or counter/gauge metric a sender emits is admitted and stored
unchanged. OTLP histogram and summary metrics are not stored yet: the evaluator drops them at parse
(`OtlpResources.cs`, deferred since TOBS-43), which an indicator over a histogram metric would need first. That is the right ingest shape, but it leaves the product question open. A project's useful views
are not "every metric anyone ever emitted"; they are the handful of numbers its owners care about: games
finished per hour, hint purchases, move latency p95, client errors per game. Today those exist only as raw
signals behind the Overview page's metrics panel, the metrics API and ad-hoc queries.

The first outside adopter (a product backend reporting server and game telemetry, TOBS-87) makes this concrete,
and TOBS-36 (dashboards) has been parked waiting for a design. The questions are: how does a project declare what
it tracks, how is it computed, and how is the UI organised around it.

## Decision Drivers

* **Ingest stays generic.** Nothing about tracking may require a sender to change its schema or pre-register a
  metric; a new signal must appear on its own.
* **Definitions are product decisions, owned with the product.** The team that emits `game.finish` should own
  "finish rate", reviewable in its own repository, not only clicked together in a UI.
* **Reads must be cheap and tier-identical.** Charts over raw spans do not scale on the Postgres floor and drift
  between tiers; the existing rollups (TOBS-25) already solve both for operations and issues.
* **Ship the 80% first.** Most of the value is "is this project OK" at a glance plus one page per number;
  free-form dashboards are the long tail.

## Considered Options

1. **Dashboards first (TOBS-36 as written):** a panel builder over raw queries.
2. **Indicators as declared, pre-aggregated queries, with dashboards layered on later.**
3. **A fixed, built-in KPI set** (requests, errors, latency) and nothing user-defined.

## Decision Outcome

Chosen option: **2, indicators**, with dashboards (TOBS-36) built afterwards as an arrangement of indicators and
raw charts.

### 1. Three layers

* **Signals:** everything OTLP brings, stored as received. Each project gets a **signal catalog** (metric names,
  span names, log categories and their low-cardinality attributes) discovered at admit time, like services and
  versions are discovered today (ADR 0007).
* **Indicators:** named, per-project definitions over signals. An indicator is data, not code.
* **Views:** overview tiles, the indicators page and per-indicator pages; dashboards later.

### 2. What an indicator is

| Field | Meaning |
| --- | --- |
| `key`, `name`, `unit` | Stable id, display name, unit (count, ms, %, currency) |
| `category` | Free text used to group the indicators page (e.g. Engagement, Revenue, Reliability) |
| `source` | Exactly one of: a **metric** with an aggregation (sum, rate, last, p50/p95/p99); **spans** matching a filter (name and attribute equality), counted or timed; **logs** matching a filter, counted |
| `ratio` (optional) | A second source as denominator, for rates such as finish rate or error rate |
| `groupBy` (optional) | At most one attribute, which must be low-cardinality in the catalog (e.g. `game.id`, `outcome`) |
| `target` (optional) | A threshold with direction (e.g. `< 1%`, `p95 < 300 ms`), giving good / warn / bad states |
| `pinned` | Whether it shows on the project overview (at most about six) |

An indicator with a target is an SLO for the purposes of the UI. A target can feed the existing alert routing
(ADR 0016) as a new alert kind; the alert itself is a follow-up, not part of this decision.

### 3. Where definitions live

Both, with one source of truth per project:

* **UI-editable** definitions stored in Postgres per project, versioned (every change keeps the previous
  definition and who changed it).
* **YAML import/export** in a documented format, so a product repository can own `observer-indicators.yaml`
  next to the code that emits the signals and apply it from CI with the project's machine identity (the
  ADR 0019 pattern). When a project is marked **file-managed**, the UI shows its indicators read-only with a
  pointer to the file, so the two never silently diverge.

### 4. How they are computed

The evaluator materialises each indicator into a rollup series at the existing rollup grain (TOBS-25):
`(project, indicator, bucket, group) -> value parts` (count, sum, and a sketch for percentiles). Reads are over
rollup rows, which is what keeps them cheap on the Postgres floor and identical on DuckDB and ClickHouse; the
parity suite covers indicator reads like every other rollup.

A changed definition is a new indicator version: it rolls up from the change forward and can be backfilled
over retained raw data on request, never silently rewriting history.

### 5. UI organisation

* **Project overview:** the existing health basics (errors, latency, throughput, new issues) plus a pinned row
  of indicator tiles: value, sparkline, target state.
* **Indicators page:** every indicator, grouped by category, each with sparkline, target state and owner.
* **Indicator page:** a large chart with version markers ("did 1.4.2 change this?"), the breakdown table by
  `groupBy`, and drill-down from any point to example traces, logs and sessions.
* **Metric explorer:** a Metrics page (none exists yet; metrics appear only in an Overview panel and the API) becomes the place to browse the signal catalog, with
  **Track this** turning a signal into an indicator draft.
* **Dashboards (TOBS-36), later:** boards that arrange indicators and raw charts with a shared time range.

### Consequences

#### Positive

* Ingest is untouched; any OTLP sender gets tracking by definition, not by instrumentation changes.
* Product teams own their numbers in their own repository, reviewed like code.
* Charts read rollup rows: fast on the floor, consistent across tiers, covered by the parity suite.
* Dashboards become a thin layout feature over an already-useful model.

#### Negative

* A new evaluator responsibility (per-indicator materialisation) and a new rollup table per tier.
* Percentiles in rollups need a mergeable sketch. The current rollups already carry one for span latency
  (`LatencyHistogram`, power-of-two buckets, mergeable across buckets and tiers), so a p95 indicator over spans
  can reuse it; its resolution (each bucket doubles) bounds how precise such a percentile is.
* `groupBy` must be restricted to low-cardinality attributes, which needs cardinality tracking in the catalog.
* Two authoring paths (UI and file) need the file-managed lock to stay coherent.

### Follow-ups (not decided here)

* Indicator alerts through ADR 0016 channels.
* Dashboards (TOBS-36) on top of indicators.
* The cross-signal query language (TOBS-37): indicator `source` filters are deliberately a small structured
  form that a later query language can generate, not a second syntax.
