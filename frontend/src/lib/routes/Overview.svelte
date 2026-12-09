<script lang="ts">
  // Project overview (README 7.9), matched to the design: change banner, 4 KPI tiles, needs-attention issues,
  // operations table, and a right rail (sessions + alerts). Merges the built reads (latency, operations, issues,
  // alerts, sessions). Per-tile sparklines, the error-rate chart, and per-operation p95 are served from the
  // materialized rollup (TOBS-25). The operations table's top issue and the Releases rail come from TOBS-32: a
  // release is a discovered service version, deployed when it was first seen, with the span error rate either
  // side of that moment.
  // The filter bar's environment and version (TOBS-141) narrow the reads that can be scoped: latency, the issue list
  // and counts, sessions and metrics. The rollup-backed panels (sparklines, error-rate chart, operations, issue
  // trends, sessions hit, releases) cannot be until the rollup carries an environment dimension; they are read
  // unscoped and tagged "all environments" while a scope is selected. The requests and error-rate tiles total the span
  // series the charts draw, so they agree with them (TOBS-166); while a scope is selected they take the latency read,
  // which honours it. The latency tile's percentiles are always the raw, exact ones: the rollup holds only a p95
  // estimate and no p50 or p99.
  import { api } from "../api/client";
  import type { components } from "../api/schema";
  import { router, link } from "../router.svelte";
  import { instance } from "../stores/instance.svelte";
  import { services } from "../stores/services.svelte";
  import { filters } from "../stores/filters.svelte";
  import FilterBar from "../components/shell/FilterBar.svelte";
  import StatusPill from "../components/ui/StatusPill.svelte";
  import Sparkline from "../components/ui/Sparkline.svelte";
  import LoadingState from "../components/ui/LoadingState.svelte";
  import EmptyState from "../components/ui/EmptyState.svelte";
  import Icon from "../components/ui/Icon.svelte";
  import { issueStatusLabel, int64, timeAgo } from "../format";
  import { ratePct, releaseQuery, releaseTrend } from "../issueQuery";
  import { issueKey, issuePath } from "../issueKey";
  import IssueKey from "../components/issue/IssueKey.svelte";
  import { finiteSeries, metricCombination, metricReading, overviewTotals, requestFailed, sessionsHitLabel, topIssueCell } from "../overview";
  import { alertKindLabel, deliverySummary, deliveryTitle } from "../alerts";
  import { versionText } from "../issueDetail";
  import ErrorState from "../components/ui/ErrorState.svelte";
  import UnscopedTag from "../components/ui/UnscopedTag.svelte";
  import { UNSCOPED_TITLE } from "../scope";

  interface Props {
    projectId: string;
  }
  let { projectId }: Props = $props();

  type Latency = components["schemas"]["LatencyPercentiles"];
  type Op = components["schemas"]["OperationStat"];
  type Issue = components["schemas"]["IssueListItem"];
  type Counts = components["schemas"]["IssueCounts"];
  type Alerts = components["schemas"]["AlertsView"];
  type Session = components["schemas"]["SessionListItem"];
  type Series = components["schemas"]["IssueSeries"];
  type Bucket = components["schemas"]["SeriesBucket"];
  type OpSeries = components["schemas"]["OperationSeries"];
  type Metric = components["schemas"]["MetricLatest"];
  type OpIssue = components["schemas"]["OperationTopIssue"];
  type Release = components["schemas"]["ReleaseView"];

  let latency = $state<Latency | null>(null);
  let ops = $state<Op[]>([]);
  let issues = $state<Issue[]>([]);
  let counts = $state<Counts | null>(null);
  let alerts = $state<Alerts | null>(null);
  let sessions = $state<Session[]>([]);
  let spanSeries = $state<Bucket[]>([]);
  let spanSeriesFailed = $state(false);
  // The scope the reads were made with, so the tiles describe the data on screen.
  let loadedScoped = $state(false);
  let opSeries = $state<OpSeries[]>([]);
  let metrics = $state<Metric[]>([]);
  let metricSeries = $state<Record<string, (number | null)[]>>({});
  let issueSeriesMap = $state<Record<string, Series>>({});
  let opIssues = $state<Map<string, OpIssue>>(new Map());
  let releases = $state<Release[] | null>(null);
  // Distinct sessions that hit any Issue in the window (TOBS-140); null when unknown.
  let sessionsHit = $state<number | string | null>(null);
  let opIssuesFailed = $state(false);
  let loading = $state(true);

  // Distinct metric names present, newest-value first, for the metrics panel.
  const metricNames = $derived([...new Set(metrics.map((m) => m.name))]);

  const projectName = $derived(instance.project(projectId)?.name ?? "Project");
  // Requests and failures from one read over all traffic, never the top-10 operations table (TOBS-140): the span
  // series the charts draw, so the tiles equal the chart totals (TOBS-166), or the latency read when scoped.
  const totals = $derived(overviewTotals(loadedScoped, latency, spanSeriesFailed ? null : spanSeries));
  const errorRate = $derived(totals.ratePct);
  const openIssues = $derived(counts ? int64(counts.unresolved) + int64(counts.regressed) : 0);
  const reqSeries = $derived(spanSeries.map((b) => int64(b.count)));
  const rateSeries = $derived(spanSeries.map((b) => (int64(b.count) > 0 ? (int64(b.errorCount) / int64(b.count)) * 100 : 0)));
  const p95Series = $derived(spanSeries.map((b) => int64(b.p95Nano)));
  const opP95 = $derived(new Map(opSeries.map((o) => [o.operation, int64(o.p95Nano)])));
  const sessionsHitText = $derived(sessionsHitLabel(sessionsHit));

  function ms(v: number | string | undefined): string {
    return (int64(v) / 1_000_000).toFixed(0) + " ms";
  }
  function rateOf(w: Release["before"]): number | null {
    return w?.rate == null ? null : Number(w.rate);
  }
  function versionHref(r: Release): string {
    return router.projectHref(projectId, `/issues?q=${encodeURIComponent(releaseQuery(r.version, r.serviceName))}`);
  }
  function opErrorRate(o: Op): number {
    const c = int64(o.count);
    return c > 0 ? Math.round((int64(o.errorCount) / c) * 100) : 0;
  }

  async function load() {
    loading = true;
    const { start, end } = filters.rangeNanos;
    const scope = filters.scope;
    const scoped = filters.scoped;
    const [lat, op, iss, c, al, se, sr, isr, opsr, mt, opi, rel, ses] = await Promise.all([
      api.GET("/api/projects/{projectId}/latency", { params: { path: { projectId }, query: { start, end, ...scope } } }),
      api.GET("/api/projects/{projectId}/operations", { params: { path: { projectId }, query: { start, end, limit: 10 } } }),
      api.GET("/api/projects/{projectId}/issues", { params: { path: { projectId }, query: { limit: 5, ...scope } } }),
      api.GET("/api/projects/{projectId}/issues/counts", { params: { path: { projectId }, query: { ...scope } } }),
      api.GET("/api/projects/{projectId}/alerts", { params: { path: { projectId }, query: { limit: 5 } } }),
      api.GET("/api/projects/{projectId}/sessions", { params: { path: { projectId }, query: { ...scope } } }),
      api.GET("/api/projects/{projectId}/series", { params: { path: { projectId }, query: { start, end, buckets: 48 } } }),
      api.GET("/api/projects/{projectId}/issues/series", { params: { path: { projectId }, query: { start, end, buckets: 24 } } }),
      api.GET("/api/projects/{projectId}/operations/series", { params: { path: { projectId }, query: { start, end, buckets: 24, limit: 10 } } }),
      api.GET("/api/projects/{projectId}/metrics", { params: { path: { projectId }, query: { start, end, ...scope } } }),
      api.GET("/api/projects/{projectId}/operations/issues", { params: { path: { projectId }, query: { start, end } } }),
      api.GET("/api/projects/{projectId}/releases", { params: { path: { projectId }, query: { limit: 5, hours: 6 } } }),
      api.GET("/api/projects/{projectId}/issues/sessions", { params: { path: { projectId }, query: { start, end } } }),
    ]);
    latency = lat.data ?? null;
    ops = op.data ?? [];
    issues = iss.data ?? [];
    counts = c.data ?? null;
    alerts = al.data ?? null;
    sessions = (se.data ?? []).slice(0, 4);
    spanSeries = sr.data ?? [];
    spanSeriesFailed = requestFailed(sr);
    loadedScoped = scoped;
    opSeries = opsr.data ?? [];
    metrics = mt.data ?? [];
    opIssuesFailed = requestFailed(opi);
    opIssues = new Map((opi.data ?? []).map((o) => [o.operation, o]));
    releases = rel.data ?? null;
    sessionsHit = ses.data?.sessions ?? null;
    const map: Record<string, Series> = {};
    for (const s of isr.data ?? []) map[s.fingerprint] = s;
    issueSeriesMap = map;
    loading = false;

    // Per-metric-name sparklines (gauge series). Fetched after the main load so the page paints first.
    const names = [...new Set(metrics.map((m) => m.name))];
    const seriesMap: Record<string, (number | null)[]> = {};
    await Promise.all(
      names.map(async (name) => {
        const r = await api.GET("/api/projects/{projectId}/metrics/series", {
          params: { path: { projectId }, query: { start, end, name, buckets: 48, ...scope } },
        });
        seriesMap[name] = finiteSeries(r.data);
      }),
    );
    metricSeries = seriesMap;
  }

  $effect(() => {
    void projectId;
    void filters.window;
    void filters.env;
    void filters.version;
    services.loadFor(projectId);
    load();
  });
</script>

<!-- A KPI trend comes from the rollup, which cannot be narrowed: rather than draw an all-environment line under a
     scoped number, say why there is none (TOBS-141). -->
{#snippet noTrend()}
  <span class="muted small notrend" data-unscoped title={UNSCOPED_TITLE}>no trend for one environment or version</span>
{/snippet}

<header class="surface-head">
  <div><p class="h">{projectName}</p><h1>Overview</h1></div>
  <FilterBar {projectId} />
</header>

{#if loading}
  <LoadingState rows={6} />
{:else}
  {#if counts && int64(counts.regressed) > 0}
    <section class="callout">
      <span class="pill regr"><Icon name="refresh" size={12} />Regressions</span>
      <p class="msg">{counts.regressed} issue{counts.regressed === 1 ? "" : "s"} came back in a later version. Review what changed.</p>
      <a class="btn" href={router.projectHref(projectId, "/issues?q=is%3Aregressed")} use:link data-keep-filters="true">Review regressions</a>
    </section>
  {/if}

  <!-- KPI tiles -->
  <div class="tiles">
    <div class="tile"><span class="h">Requests</span><span class="big">{totals.requests.toLocaleString()}</span>{#if filters.scoped}{@render noTrend()}{:else}<Sparkline values={reqSeries} />{/if}<span class="muted small">spans in window</span></div>
    <div class="tile"><span class="h">Error rate</span><span class="big" class:up={errorRate >= 5}>{errorRate.toFixed(1)}%</span>{#if filters.scoped}{@render noTrend()}{:else}<Sparkline values={rateSeries} color="var(--err)" />{/if}<span class="muted small">{totals.errors.toLocaleString()} failed of {totals.requests.toLocaleString()}</span></div>
    <div class="tile"><span class="h">Latency p95</span><span class="big">{ms(latency?.p95)}</span>{#if filters.scoped}{@render noTrend()}{:else}<Sparkline values={p95Series} color="var(--accent-2, var(--accent))" />{/if}<span class="muted small">p50 {ms(latency?.p50)} · p99 {ms(latency?.p99)}</span></div>
    <a class="tile linked" href={router.projectHref(projectId, "/issues")} use:link data-keep-filters="true">
      <span class="h">Open issues</span><span class="big">{openIssues}</span>
      <span class="pills">{#if counts && int64(counts.regressed) > 0}<span class="pill regr">{counts.regressed} regressed</span>{/if}<span class="pill unres">{counts?.unresolved ?? 0} unresolved</span></span>
      {#if sessionsHitText && !filters.scoped}<span class="muted small">{sessionsHitText}</span>{/if}
    </a>
  </div>

  <div class="cols">
    <div class="main-col">
      <!-- Needs attention -->
      <section class="panel">
        <div class="panel-head"><h2 class="h">Needs attention</h2><a href={router.projectHref(projectId, "/issues")} use:link data-keep-filters="true">All {counts?.total ?? ""} issues</a></div>
        {#if issues.length === 0}
          <EmptyState message="No issues yet." />
        {:else}
          <div class="att th"><span>Issue</span><span>24h <UnscopedTag /></span><span class="num">Events</span><span class="num">Sessions</span></div>
          {#each issues as issue (issue.id)}
            {@const lbl = issueStatusLabel(issue.status)}
            <a class="att row" href={router.projectHref(projectId, issuePath(issue))} use:link data-keep-filters="true">
              <span class="att-issue">
                <span class="att-line"><StatusPill status={lbl} /><strong>{issue.errorType ?? "Error"}</strong><span class="muted msg">{issue.title}</span></span>
                <span class="mono muted att-meta">{services.name(projectId, issue.serviceId)} · since {versionText(issue.firstSeenVersion, issue.firstSeenVersionSequence)}</span>
              </span>
              <span class="spark"><Sparkline values={issueSeriesMap[issue.fingerprint]?.buckets?.map((n) => int64(n)) ?? []} color={lbl === "Regressed" ? "var(--regr-fg)" : lbl === "Resolved" ? "var(--res-fg)" : "var(--unres-fg)"} width={90} height={24} /></span>
              <span class="num mono">{int64(issue.count).toLocaleString()}</span>
              <span class="num mono" class:muted={!issueSeriesMap[issue.fingerprint]?.sessions}>{issueSeriesMap[issue.fingerprint]?.sessions ?? "-"}</span>
            </a>
          {/each}
        {/if}
      </section>

      <!-- Error rate chart (TOBS-25) -->
      <section class="panel pad">
        <div class="panel-head" style="padding:0 0 8px"><h2 class="h">Error rate · window</h2><span class="muted small">failed ÷ all requests per bucket <UnscopedTag /></span></div>
        {#if spanSeries.length > 1}
          <div class="chart"><Sparkline values={rateSeries} color="var(--err)" fill width={600} height={120} /></div>
          <div class="axis mono muted"><span>start</span><span>now</span></div>
        {:else}
          <p class="muted small">No request data in this window.</p>
        {/if}
      </section>

      <!-- Operations -->
      <section class="panel">
        <div class="panel-head"><h2 class="h">Operations</h2><span class="muted small">sorted by calls · top issue from error spans <UnscopedTag /></span></div>
        {#if opIssuesFailed}
          <ErrorState message="Could not load the top issue per operation. The top issue column is unavailable." onretry={load} />
        {/if}
        {#if ops.length === 0}
          <EmptyState message="No operations in this window." />
        {:else}
          <div class="op th"><span>Operation</span><span class="num">Calls</span><span class="num">Errors</span><span>Error rate</span><span class="num">P95</span><span>Top issue</span></div>
          {#each ops as op (op.operation)}
            {@const top = opIssues.get(op.operation)}
            <div class="op">
              <span class="mono opname">{op.operation}</span>
              <span class="num mono">{int64(op.count).toLocaleString()}</span>
              <span class="num mono" class:err={int64(op.errorCount) > 0}>{int64(op.errorCount).toLocaleString()}</span>
              <span class="rate"><span class="bar"><span style="width:{opErrorRate(op)}%;background:var(--err)"></span></span><span class="mono pctn">{opErrorRate(op)}%</span></span>
              {#if opP95.get(op.operation)}<span class="num mono">{ms(opP95.get(op.operation))}</span>{:else}<span class="num mono muted">-</span>{/if}
              {#if top}
                <a class="topiss" href={router.projectHref(projectId, issuePath({ id: top.issueId, shortId: top.issueShortId }))} use:link data-keep-filters="true" title={top.title}>
                  <StatusPill status={issueStatusLabel(top.status)} />
                  {#if issueKey(top.issueShortId)}<IssueKey id={top.issueId} shortId={top.issueShortId} class="muted" />{/if}
                  <span class="msg">{top.errorType ?? top.title}</span>
                  <span class="mono muted">{int64(top.count).toLocaleString()}</span>
                </a>
              {:else}<span class="muted small" class:err={opIssuesFailed}>{topIssueCell(int64(op.errorCount), opIssuesFailed)}</span>{/if}
            </div>
          {/each}
        {/if}
      </section>

      <!-- Metrics (TOBS-43): latest gauges + per-name series (e.g. Sample gauge, per-service up/down) -->
      {#if metrics.length > 0}
        <section class="panel">
          <div class="panel-head"><h2 class="h">Metrics</h2><span class="muted small">latest gauges</span></div>
          {#each metricNames as name (name)}
            <div class="metric-row">
              <span class="mono opname">{name}</span>
              <Sparkline values={metricSeries[name] ?? []} />
              <span class="mvals">
                {#each metrics.filter((m) => m.name === name) as m (m.serviceId)}
                  {@const reading = metricReading(m.value)}
                  {@const combined = metricCombination(m.kind, m.points)}
                  <span class="mono muted">{services.name(projectId, m.serviceId)} <b class="mono" class:nonfinite={!reading.finite} title={reading.title}>{reading.text}</b>{#if combined}<span class="small"> ({combined})</span>{/if}</span>
                {/each}
              </span>
            </div>
          {/each}
        </section>
      {/if}
    </div>

    <div class="side-col">
      <!-- Sessions worth replaying -->
      <section class="panel">
        <div class="panel-head"><h2 class="h">Recent sessions</h2><a href={router.projectHref(projectId, "/replay")} use:link data-keep-filters="true">All</a></div>
        {#if sessions.length === 0}
          <div class="pad"><p class="muted small">No replay sessions captured yet.</p></div>
        {:else}
          {#each sessions as s (s.sessionId)}
            <a class="srow" href={router.projectHref(projectId, `/replay/${encodeURIComponent(s.sessionId)}`)} use:link data-keep-filters="true">
              <span class="mono sid">{s.sessionId.slice(0, 12)}</span>
              <span class="muted small">{int64(s.eventCount)} events · {timeAgo(s.startedAtUtc)}</span>
            </a>
          {/each}
        {/if}
      </section>

      <!-- Alerts -->
      <section class="panel">
        <div class="panel-head"><h2 class="h">Alerts</h2><a href={router.projectHref(projectId, "/alerts")} use:link data-keep-filters="true">All</a></div>
        {#if !alerts || alerts.history.length === 0}
          <div class="pad"><p class="muted small">No alerts recorded yet.</p></div>
        {:else}
          {#each alerts.history.slice(0, 5) as ev (ev.id)}
            {@const sent = deliverySummary(ev.deliveries)}
            <a class="srow" href={router.projectHref(projectId, issuePath({ id: ev.issueId, shortId: ev.issueShortId }))} use:link data-keep-filters="true">
              <span class="atitle">{#if issueKey(ev.issueShortId)}<IssueKey id={ev.issueId} shortId={ev.issueShortId} />{" · "}{/if}{ev.title}</span>
              <span class="muted small">{alertKindLabel(ev.kind)} · <span class="adeliv {sent.tone}" title={ev.deliveries.map(deliveryTitle).join("\n")}>{sent.text}</span> · {timeAgo(ev.atUtc)}</span>
            </a>
          {/each}
        {/if}
      </section>

      <!-- Releases (TOBS-32): deploy = version first seen; error rate 6h before vs after from the span rollup -->
      <section class="panel">
        <div class="panel-head"><h2 class="h">Releases</h2><span class="muted small">error rate 6h before → after <UnscopedTag /></span></div>
        {#if releases === null}
          <div class="pad"><p class="muted small">Releases could not be loaded.</p></div>
        {:else if releases.length === 0}
          <div class="pad"><p class="muted small">No versions seen yet. Set <span class="mono">service.version</span> on your telemetry and each new value appears here as a release.</p></div>
        {:else}
          {#each releases as r, i (r.versionId)}
            {@const before = rateOf(r.before)}
            {@const after = rateOf(r.after)}
            {@const trend = releaseTrend(before, after)}
            <a class="rel" class:worse={trend === "worse" && i === 0} href={versionHref(r)} use:link data-keep-filters="true">
              <span class="rel-line"><span class="mono ver">{r.version}</span><span class="mono muted">{r.serviceName}</span><span class="muted small when">{timeAgo(r.deployedAtUtc)}</span></span>
              <span class="rel-line small">
                <span class="mono" class:err={trend === "worse"} class:ok={trend === "better"}>{before == null && after == null ? "no traffic either side" : `${ratePct(before)} → ${r.after ? ratePct(after) : "pending"}`}</span>
                <span class="rel-pills">
                  {#if int64(r.newIssues) > 0}<span class="pill unres">{r.newIssues} new</span>{/if}
                  {#if int64(r.regressedIssues) > 0}<span class="pill regr">{r.regressedIssues} regressed</span>{/if}
                  {#if int64(r.resolvedIssues) > 0}<span class="pill res">{r.resolvedIssues} resolved</span>{/if}
                </span>
              </span>
            </a>
          {/each}
        {/if}
      </section>
    </div>
  </div>
{/if}

<style>
  .surface-head { display: flex; align-items: flex-end; justify-content: space-between; gap: var(--gap-4); flex-wrap: wrap; }
  .surface-head h1 { margin: 0; }
  .callout { display: flex; flex-wrap: wrap; align-items: center; gap: var(--gap-3) var(--gap-4); padding: 12px 16px; border: 1px solid var(--regr-border); border-radius: var(--r-panel); background: var(--regr-wash); }
  .callout .msg { margin: 0; flex: 1 1 320px; color: #f1dcc8; }
  .small { font-size: 12px; }
  .notrend { min-height: 28px; display: flex; align-items: center; }
  .adeliv.ok { color: var(--res-fg); }
  .adeliv.err { color: var(--err); }
  .adeliv.warn { color: var(--warn); }

  .tiles { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(220px, 100%), 1fr)); gap: var(--gap-3); }
  .tile { display: flex; flex-direction: column; gap: 6px; padding: 14px 16px; background: var(--surface); border: 1px solid var(--border); border-radius: var(--r-panel); }
  .tile.linked:hover { border-color: var(--accent); }
  .big { font-size: 26px; font-weight: 650; letter-spacing: -0.01em; font-variant-numeric: tabular-nums; line-height: 1.1; }
  .up { color: var(--err); }
  .pills { display: flex; gap: var(--gap-1); flex-wrap: wrap; }

  .cols { display: flex; flex-wrap: wrap; gap: var(--gap-3); align-items: flex-start; }
  .main-col { flex: 3 1 560px; min-width: 0; display: flex; flex-direction: column; gap: var(--gap-3); }
  .side-col { flex: 1 1 280px; min-width: 0; display: flex; flex-direction: column; gap: var(--gap-3); }
  .panel-head { display: flex; align-items: center; justify-content: space-between; gap: var(--gap-3); padding: 12px 16px; border-bottom: 1px solid var(--divider); }
  .pad { padding: var(--gap-4); }

  .att { display: grid; grid-template-columns: minmax(0, 1fr) 100px 64px 72px; gap: 14px; align-items: center; padding: 11px 16px; border-top: 1px solid var(--divider); color: var(--text); }
  .att.th { border-top: 0; font-size: var(--fs-label); text-transform: uppercase; letter-spacing: 0.06em; color: var(--muted); font-weight: 600; padding: 8px 16px; }
  .att.row:hover { background: var(--surface-hover); }
  .att-issue { min-width: 0; display: flex; flex-direction: column; gap: 3px; }
  .att-line { display: flex; gap: 8px; align-items: center; min-width: 0; }
  .msg { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; min-width: 0; }
  .att-meta { font-size: 12px; }
  .spark { display: block; }

  .op { display: grid; grid-template-columns: minmax(140px, 1.3fr) 70px 70px minmax(110px, 1fr) 72px minmax(160px, 1.2fr); gap: 14px; align-items: center; padding: 9px 16px; border-top: 1px solid var(--divider); }
  .topiss { display: flex; align-items: center; gap: 6px; min-width: 0; color: var(--text); }
  .topiss:hover .msg { text-decoration: underline; }
  .rel { display: flex; flex-direction: column; gap: 4px; padding: 10px 16px; border-top: 1px solid var(--divider); color: var(--text); }
  .rel:first-of-type { border-top: 0; }
  .rel:hover { background: var(--surface-hover); }
  .rel.worse { background: var(--regr-wash); }
  .rel-line { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .rel-line .when { margin-left: auto; }
  .rel-pills { display: flex; gap: 4px; margin-left: auto; }
  .ver { font-weight: 600; }
  .ok { color: var(--res-fg); }
  .op.th { border-top: 0; font-size: var(--fs-label); text-transform: uppercase; letter-spacing: 0.06em; color: var(--muted); font-weight: 600; padding: 8px 16px; }
  .opname { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .err { color: var(--err); }
  .rate { display: flex; align-items: center; gap: 8px; }
  .bar { flex: 1; height: 6px; border-radius: 3px; background: var(--table-bg); overflow: hidden; }
  .bar span { display: block; height: 6px; border-radius: 3px; }
  .pctn { width: 36px; text-align: right; }

  .srow { display: flex; flex-direction: column; gap: 2px; padding: 10px 16px; border-top: 1px solid var(--divider); color: var(--text); }
  .srow:first-of-type { border-top: 0; }
  .srow:hover { background: var(--surface-hover); }
  .chart :global(svg) { width: 100%; height: 120px; }
  .axis { display: flex; justify-content: space-between; font-size: 11px; margin-top: 4px; }
  .sid { color: var(--text); }
  .atitle { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .metric-row { display: flex; align-items: center; gap: var(--gap-3); padding: 6px var(--gap-4); border-top: 1px solid var(--divider); }
  .metric-row .opname { min-width: 180px; }
  .metric-row .nonfinite { color: var(--muted); font-style: italic; }
  .mvals { display: flex; flex-wrap: wrap; gap: var(--gap-3); margin-left: auto; font-size: var(--fs-label); }
  .mvals b { color: var(--text-1); }
</style>
