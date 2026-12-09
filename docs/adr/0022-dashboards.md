# ADR 0022: Dashboards as arrangements of indicators and indicator-shaped charts; saved views alongside

* Status: Proposed
* Date: 2026-12-09
* Deciders: scott
* Tracking: TOBS-36

## Context and Problem Statement

TOBS-36 asks for user-built dashboards: chart types, time ranges, saved views, per-project boards. The
architecture note lists the same ("Dashboards & charting; user-built graphs, overview screens, error-rate-over-time,
p95 latency, throughput. Chart types, time ranges, saved views, per-project dashboards",
`docs/holdfast-architecture.md`), and the UI brief names a Metrics dashboards screen
(`design/tamp-observer-ui-design/README.md`).

ADR 0021 parked this deliberately. It chose **indicators first**: named, per-project, pre-aggregated
definitions over generic OTLP, shown as overview tiles, an indicators page and one page per indicator, with YAML
in the product repository as the source of truth when a project is file-managed. It ends with "Dashboards
(TOBS-36), later: boards that arrange indicators and raw charts with a shared time range". This ADR designs that
later step. It builds on ADR 0021 and does not reopen it.

What exists today:

* **One fixed board.** The Overview (`frontend/src/lib/routes/Overview.svelte`) calls a fixed set of reads
  (`/series`, `/issues/series`, `/operations/series`, `/metrics`, `/metrics/series` in
  `src/Tamp.Observer.Api/Program.cs`) and draws tiles and sparklines. Nothing is user-defined or saved.
* **Charts are inline SVG with no chart library**, kept offline-safe for air-gapped installs
  (`frontend/src/lib/components/ui/HealthChart.svelte`, `Sparkline.svelte`). The UI brief rules out
  multi-series and dual-axis charts in favour of small multiples (design README, Storage and health).
* **Time is a fixed set of relative windows ending now** (`1h`, `24h`, `7d`, `30d`) held in the URL with the
  environment and version (`frontend/src/lib/stores/filters.svelte.ts`). Reads take a half-open `[start, end)`
  in Unix nanoseconds and a bucket count, and providers split the window into equal, unaligned buckets
  (`BucketWidth` in `ClickHouseObservabilityStore.cs` and `MartenObservabilityStore.cs`).
* **Refresh is pull-based.** Storage and health polls every 15 s only while the tab is visible and has an
  auto-refresh switch (`frontend/src/lib/routes/admin/StorageHealth.svelte`); the logs tail polls rather than
  holding a connection, to survive the air-gap and access-proxy front doors (`ProjectLogsTail` in `Program.cs`).
* **Rollups and raw data live on different clocks.** The evaluator maintains 60 s rollups
  (`RollupAccumulator.DefaultBucketNanos`) kept 90 days by default, while raw telemetry is kept 30 days
  (`OBSERVER_ROLLUP_RETENTION_DAYS` and `OBSERVER_TELEMETRY_RETENTION_DAYS` in
  `src/Tamp.Observer.Evaluator.Host/Program.cs`).
* **Tier reads are not all computed the same way.** Postgres and ClickHouse serve series from the rollup and are
  held to exact equality (`tests/Tamp.Observer.Storage.ClickHouse.Tests/RollupParityTests.cs`). DuckDB computes
  the span series from raw spans with an exact `quantile_cont` p95, documented as cheaper and more precise there
  (`DuckDbObservabilityStore.GetSpanSeriesAsync`), so its p95 can differ from the rollup's histogram p95 by up to
  a histogram bucket.
* **Authorization is per capability.** `ViewErrors`, `ViewTraces`, `ViewLogs`, `ViewReplay`,
  `EditCapturePolicy`, `ManageUsers`, `AdministerInstance` (`src/Tamp.Observer.Domain/Authorization.cs`). Roles
  are instance-scoped in the MVP; per-project and per-environment grants exist in the domain model
  (`ResourceScope`, `RoleAssignment`) but not yet at the HTTP boundary (`HttpAuthorization.cs`). There is no
  dashboard verb.

The questions: what a dashboard is made of, where its definition lives, who can see and change it, which chart
types come first, how a panel expresses its query, how the same board stays correct on all three tiers, what
time and refresh mean, and what is not attempted.

## Decision Drivers

* **Build on ADR 0021, do not fork it.** Indicators are the unit of "a number this project cares about".
  Dashboards should arrange them, and a raw chart should be one click away from becoming one.
* **Cheap, tier-identical reads.** A board is many reads at once and is left open on a wall. It must not be the
  thing that melts the Postgres floor, and it must look the same after a tier move (ADR 0005, ADR 0006).
* **Native RBAC (ADR 0013).** A dashboard must never show data its viewer could not see on the page the data
  comes from.
* **Air-gap posture.** No hosted chart library, no persistent connections, no external dashboard product in the
  install.
* **Definitions as reviewable data.** Same posture as ADR 0021: owned by the product team when they want it,
  clickable when they do not.

## Considered Options

1. **Free-form panel builder over raw queries** (the Grafana shape): any signal, any aggregation, any query.
2. **Dashboards as arrangements of indicators plus indicator-shaped raw-chart panels**, with saved views as a
   separate, smaller feature.
3. **No user dashboards**: the ADR 0021 overview and indicator pages, plus saved views only.
4. **Embed an external dashboard product** reading the stores directly.

### Option 1: free-form builder

* Good: maximum flexibility; familiar to anyone who has used Grafana.
* Bad: every panel is a raw scan with its own cost profile, which on the Postgres floor is the expensive path
  ADR 0021 was written to avoid.
* Bad: free-form aggregations are where tiers drift (exact versus histogram percentiles above), and the parity
  suite cannot cover an open-ended surface.
* Bad: "track this number" (ADR 0021 Metric explorer, Track this) has nothing to attach to.

### Option 2: indicators plus indicator-shaped charts

* Good: a panel is either an indicator (already materialised, already parity-tested) or a definition with the
  same fields as an indicator `source` (signal, filter, aggregation, at most one groupBy). Promoting a panel to an
  indicator is a copy.
* Good: the read path is bounded and enumerable, so it can be costed, limited and parity-tested.
* Bad: some charts people want (arbitrary joins, multi-series overlays, per-user drill tables) are not expressible.
  That is intended for a first version, and the boundary is explicit below.

### Option 3: no dashboards

* Good: zero new surface; ADR 0021 already answers "is this project OK".
* Bad: teams cannot put the four numbers they watch during a release on one screen, which is what TOBS-36 asks for.
  Saved views alone do not combine signals.

### Option 4: external dashboard product

* Bad: it would read the stores around ADR 0006's read interface and so bypass the tier abstraction, it cannot
  enforce ADR 0013 capabilities per panel, and it adds a separately accredited product to an air-gapped install.
  Listed for completeness and rejected.

## Decision Outcome

Recommended option: **2, dashboards arrange indicators and indicator-shaped raw charts**, with saved views as a
sibling feature on the same storage and sharing model. This is a proposal for the decider; nothing is built, and
the ADR stays Proposed until a spike proves the read path on all three tiers.

Recommended sequencing, consistent with ADR 0021: indicators (ADR 0021), then the filter language on the
existing lists (ADR 0023), then saved views, then dashboards.

### 1. What a dashboard is

A dashboard belongs to one project (the project is the trust root, ADR 0007). It has a name, a description, a
default time range, optional pinned environment and version, a visibility, and an ordered list of panels on a
12-column grid (`x`, `y`, `w`, `h`), which collapses to a single column in order on narrow screens (the brief's
mobile-is-triage rule).

A **panel** is one of:

| Kind | Content | Read path |
| --- | --- | --- |
| `indicator` | An indicator key (ADR 0021), optionally with a view override (chart type) | The indicator's rollup series; always cheap, always tier-identical |
| `chart` | `signal`, `filter` (ADR 0023 language), `aggregation`, optional `groupBy`, optional `ratio` | Rollup when one serves it, raw otherwise (section 5) |
| `issues` | A filter over issues, sort, limit | The issue store, exactly as the Issues page |
| `logs` | A filter over logs, limit | The log read, exactly as the logs explorer, without live tail |
| `text` | Markdown note | None |

The `chart` fields are deliberately the ADR 0021 `source` vocabulary: `aggregation` is one of count, rate, error
rate, p50/p95/p99 duration, sum, last; `groupBy` is at most one attribute that the signal catalog marks
low-cardinality; `ratio` is a second source as denominator. A chart panel therefore has a **Track this** action
that opens an indicator draft with the same fields, and an indicator can be dropped onto a board as an
`indicator` panel. The two never become two syntaxes.

Version markers (ADR 0021 indicator page) are drawn on every time-series panel. They are the only annotation in
the first version.

### 2. Chart types worth supporting first

Chosen for what the existing reads and rollups can serve cheaply and what the inline SVG components already do:

1. **Time series line**, one series, with an optional dashed target line (as `HealthChart.svelte` does for
   thresholds). With a `groupBy`, the panel renders **small multiples** of the top N groups, never one
   multi-series or dual-axis chart, following the UI brief.
2. **Stat tile**: value, sparkline and target state, the ADR 0021 overview tile.
3. **Bar or table breakdown** by the `groupBy` attribute for the window (top N, with "other").
4. **List panels**: issues and logs, reusing the existing list rows.

Second wave, when asked for: a **latency heatmap** (cheap, because the rollup already stores a latency histogram
per bucket, `lat_hist` in `src/Tamp.Observer.Storage.Postgres/RollupSchema.cs`), stacked area for a ratio's
parts, and previous-period comparison. Not planned: pie, gauge dials, dual axis, scatter of raw events.

### 3. How panels express queries

Through ADR 0023: a panel stores the filter as the language's versioned syntax tree (names, not ids) plus the
structured aggregation. The panel editor shows the text form; chips and autocomplete come from the language's
parse endpoint. Nothing a panel stores is SQL, and every panel read is an `IObservabilityStore` intent
(ADR 0006): a `chart` panel adds one capability shaped like `GetSeries(signal, resolvedFilter, aggregation,
groupBy, window, buckets)` that each provider translates.

A board render is **one request**, not one per panel: `POST /projects/{id}/dashboards/{id}/render` with the
range returns every panel's data, run with bounded concurrency on the server. That matters most on DuckDB, which
serialises reads through one gated connection (`_gate` in `DuckDbObservabilityStore.cs`), and it lets the server
apply per-board limits (proposed: at most 24 panels, at most 12 groups per small-multiple panel).

### 4. Where definitions live

The same shape ADR 0021 chose for indicators, so a team learns one rule:

* **Marten document is the runtime form, always.** A `Dashboard` document per board, with optimistic concurrency
  (as `Issue` and `IssueTriage` use, `ObserverStoreConfiguration.cs`) so two editors cannot silently overwrite
  each other, and a version history (previous definition, who changed it, when). Reads never touch a repository.
* **YAML import and export** in a documented format, applied from CI with the project's machine identity
  (ADR 0019 pattern), either in the same file as indicators or beside it.
* **File-managed is per dashboard, not per project.** A board imported from YAML is read-only in the UI with a
  pointer to its file; boards made in the UI stay editable. This extends ADR 0021's file-managed lock without
  contradicting it: a project whose indicators are file-managed can still let people build scratch boards from
  those indicators. Whether a project may opt into "all dashboards file-managed" is an open question below.

```yaml
dashboards:
  - key: release-health
    name: Release health
    range: 24h
    panels:
      - { kind: indicator, key: checkout-error-rate, w: 4, h: 2 }
      - kind: chart
        title: p95 by route
        signal: spans
        filter: 'service:orders-api kind:server'
        aggregation: p95
        groupBy: http.route
        w: 8
        h: 4
      - { kind: issues, filter: 'is:open service:orders-api', limit: 10, w: 6, h: 4 }
```

Options weighed for storage: Marten only (simplest, but no review in the product's repository), YAML only (cannot
be built by clicking, and needs a deployment for every edit), or both with a lock (chosen, as in ADR 0021).

### 5. Parity across the three tiers

A board must read the same after a tier move. Rules, in order:

1. **Indicator panels read the indicator rollup** (ADR 0021 section 4). Identical by construction and covered by
   the parity suite.
2. **A chart panel that an existing rollup serves reads the rollup on every tier.** Span count, errors and p95 by
   service are exactly the signal and operation rollups; issue occurrence counts are the issue rollups. This
   includes DuckDB: for dashboards it should read the rollup over its Postgres attach rather than recompute exact
   quantiles from raw spans, so a percentile on a board does not change when a site moves from the floor to the
   accelerator. Whether the Overview should follow suit is a separate question, noted below.
3. **Otherwise the panel is computed from raw telemetry**, and the panel says so (a small "raw" badge), is subject
   to ADR 0023's limits (window cap on the Postgres floor, statement timeout), and cannot see past raw retention.
   A range longer than raw retention draws the covered part and marks the rest "no raw data retained" instead of
   a line that silently drops to zero. The raw path is added to the parity suite with the ADR 0023 corpus.
4. A raw panel that is opened often is a candidate indicator; the editor offers **Track this** so the heavy path
   becomes a rollup.

### 6. Time range and refresh semantics

* **One range per board.** Relative (`1h`, `24h`, `7d`, `30d`, as the global filter offers today, plus `90d` for
  rollup-only boards) or absolute `[start, end)`. Panels share it; per-panel time overrides are not in the first
  version. The range, environment and version round-trip in the URL like the global filters do, so a link
  reproduces the view. **Share as of now** freezes a relative range into an absolute one for incident links.
* **Environment and version.** A panel follows the global environment and version unless the board pins them.
* **Buckets are aligned.** The server picks the bucket width from the range and a target point count, snapped to
  multiples of the 60 s rollup grain (1m, 5m, 15m, 1h, 6h, 1d), and aligns bucket starts to that width instead of
  to "now". Successive refreshes then produce the same buckets, and rollup reads never split a rollup bucket. The
  last bucket is usually partial; it is drawn as partial (dashed) rather than read as a dip.
* **Refresh is polling.** Off, 30 s, 1 m, 5 m; default 1 m for relative ranges and off for absolute ones;
  never faster than the rollup grain for rollup-backed panels, since nothing changes faster; paused while the tab
  is hidden, as Storage and health already does. No server push.
* **Freshness is shown.** Each board shows "data as of" from the ingest freshness the health reads already
  compute, so a quiet chart and a stalled pipeline do not look alike.
* **Times are stored in UTC** and displayed in the browser's zone.

### 7. Sharing and permissions (ADR 0013)

* **Visibility**: `private` (the owner's subject id) or `project` (everyone who can view the project). No per-user
  access lists in the first version.
* **Viewing a board** needs no new verb. **Each panel is authorised by its data's capability** at render time:
  span and metric panels `ViewTraces`, log panels `ViewLogs`, issue panels and issue-backed charts `ViewErrors`,
  anything from sessions `ViewReplay`. An indicator panel takes its source signal's capability. A panel the viewer
  may not see renders "not permitted", never its data and never its definition's literal values. When per-project
  and per-environment grants reach the HTTP boundary, a viewer with an environment grant sees panels constrained
  to that environment, and a board pinned to another environment renders "not permitted".
* **Editing** a project-visible board needs a new verb, **`EditDashboards`**, granted to Editor and Admin. The
  alternative is reusing `EditCapturePolicy`, which already gates triage edits and symbol uploads
  (`IssueTriageEndpoints.cs`, `HttpAuthorization.cs`); a new verb is recommended because capture policy is a
  privacy control and dashboard editing is not, and coupling them would force granting one to get the other.
  Anyone who can view a project may create private boards. Editing a file-managed board is refused for everyone.
* **Admins** (`AdministerInstance`) can reassign or delete a private board whose owner has left the admission
  list, without viewing its contents.
* Every check goes through the existing chokepoint, so dashboard views join the later audit trail for free.

### 8. Saved views

A saved view is the small sibling: a named page (Issues, Logs, Sessions, Trace search), its ADR 0023 query, its
range and global filters, with the same document, visibility, versioning and YAML rules as a board. It is
effectively a URL stored server-side, and it can be dropped onto a board as an `issues` or `logs` panel. It is the
cheapest piece of TOBS-36 and could ship first once the language exists.

### 9. Out of scope

* Cross-project and instance-wide user boards (the instance health page stays the only cross-project view).
* SQL or any free-form query panel; panels that join signals.
* Alerts defined on a panel (ADR 0016 indicator alerts are the path).
* Template variables beyond the global environment and version.
* Public, anonymous or embedded share links; scheduled reports, email or PDF export (ADR 0013 external authN only;
  ADR 0016 owns outbound channels).
* Per-panel time overrides and previous-period comparison (second wave).
* Third-party chart libraries and importing dashboards from other products.

## Consequences

### Positive

* Dashboards are a layout feature over indicators, which ADR 0021 already makes cheap and tier-identical.
* A raw chart and an indicator share one shape, so the expensive path has a built-in exit to the cheap one.
* Every panel read is bounded, enumerable and parity-testable.
* Permissions are per panel by data capability, so a board can never widen what someone sees.
* Saved views fall out of the same model at little extra cost.

### Negative

* Some requested charts are not expressible in the first version (multi-series overlays, joins, per-panel time).
* A new read capability (`GetSeries` over a resolved filter) to translate on every tier, plus a render endpoint.
* Moving DuckDB's board reads to the rollup trades its exact percentiles for consistency on boards; the Overview
  keeps the current behaviour until decided.
* A new capability verb and its role mapping.
* Two authoring paths for boards, kept coherent by the per-board file-managed lock.

### Open questions for the decider

* Whether a project can opt into "all dashboards file-managed", in addition to the per-board lock.
* Whether the Overview should also read the rollup on DuckDB, so the same number never differs between the
  Overview and a board.
* Whether `EditDashboards` is worth a new verb or `EditCapturePolicy` should be renamed to a broader editor verb.
* Panel and group limits (24 and 12 proposed).

## Links

* Indicators, tiles, YAML and file-managed lock: ADR 0021 (TOBS-93).
* Filter language for panels and saved views: ADR 0023 (TOBS-37).
* Tiers and read interface: ADR 0005 (TOBS-5), ADR 0006 (TOBS-6).
* Project as trust root: ADR 0007 (TOBS-7).
* Capabilities, scopes and audit chokepoint: ADR 0013 (TOBS-13).
* Machine identities for YAML apply from CI: ADR 0019 (TOBS-71).
* Indicator alerts: ADR 0016 (TOBS-17).
