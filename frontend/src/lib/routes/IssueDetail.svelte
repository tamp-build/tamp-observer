<script lang="ts">
  // Issue detail (README 7.2 / TOBS-26): header with status + service/area/env tags + lifecycle + actions (resolve,
  // assign, tag area, mute, copy link), an occurrences chart (from the TOBS-25 issue series) with the deploy marker,
  // the correlation walk, the stack trace (TOBS-27), breadcrumbs, and a side column (version history, environment
  // breakdown, details).
  import { api } from "../api/client";
  import type { components } from "../api/schema";
  import { router, link } from "../router.svelte";
  import { session } from "../stores/session.svelte";
  import { services } from "../stores/services.svelte";
  import { filters } from "../stores/filters.svelte";
  import StatusPill from "../components/ui/StatusPill.svelte";
  import LoadingState from "../components/ui/LoadingState.svelte";
  import ErrorState from "../components/ui/ErrorState.svelte";
  import Panel from "../components/ui/Panel.svelte";
  import Icon from "../components/ui/Icon.svelte";
  import CorrelationWalk from "../components/CorrelationWalk.svelte";
  import OccurrencesChart from "../components/issue/OccurrencesChart.svelte";
  import EnvironmentBreakdown from "../components/issue/EnvironmentBreakdown.svelte";
  import AssignMenu from "../components/issue/AssignMenu.svelte";
  import AreaMenu from "../components/issue/AreaMenu.svelte";
  import Breadcrumbs from "../components/issue/Breadcrumbs.svelte";
  import { issueStatusLabel, int64, timeAgo } from "../format";
  import { deployMarker, environmentRows, environmentTags, versionLabel } from "../issueDetail";

  interface Props {
    projectId: string;
    issueId: string;
  }
  let { projectId, issueId }: Props = $props();

  type Issue = components["schemas"]["Issue"];
  type Series = components["schemas"]["IssueSeries"];

  type Stack = components["schemas"]["StackTraceView"];
  type Triage = components["schemas"]["IssueTriageView"];
  type EnvCount = components["schemas"]["EnvironmentCount"];
  type Version = components["schemas"]["VersionSummary"];

  let issue = $state<Issue | null>(null);
  let series = $state<Series | null>(null);
  let stack = $state<Stack | null>(null);
  let showFramework = $state(false);
  let showRaw = $state(false);
  let loading = $state(true);
  let error = $state<string | null>(null);
  let busy = $state(false);
  let copied = $state(false);

  const inAppFrames = $derived((stack?.frames ?? []).filter((f) => f.inApp));
  const frameworkFrames = $derived((stack?.frames ?? []).filter((f) => !f.inApp));

  const canEdit = $derived(session.can("EditCapturePolicy", { project: projectId }));
  const isResolved = $derived(issue?.status === 1);
  const label = $derived(issue ? issueStatusLabel(issue.status) : "Unresolved");
  const buckets = $derived(series?.buckets?.map((n) => int64(n)) ?? []);

  // Side reads (TOBS-26): triage, environment breakdown, versions. Loaded apart from the issue itself so a slow or
  // forbidden side read never blocks the page.
  const BUCKETS = 24;
  let triage = $state<Triage | null>(null);
  let envCounts = $state<EnvCount[]>([]);
  let envNames = $state<Record<string, string>>({});
  let versions = $state<Version[]>([]);
  let windowNanos = $state({ start: 0, end: 0 });

  const marker = $derived(
    issue?.serviceId ? deployMarker(versions, issue.serviceId, windowNanos.start, windowNanos.end, BUCKETS) : null,
  );
  const envRows = $derived(environmentRows(envCounts, envNames));
  const envTagNames = $derived(environmentTags(envRows));
  const ver = (seq: number | string | null | undefined) => versionLabel(versions, issue?.serviceId ?? "", seq);

  async function load() {
    loading = true;
    error = null;
    const { start, end } = filters.rangeNanos;
    const [det, ser, stk] = await Promise.all([
      api.GET("/api/projects/{projectId}/issues/{issueId}", { params: { path: { projectId, issueId } } }),
      api.GET("/api/projects/{projectId}/issues/series", { params: { path: { projectId }, query: { start, end, buckets: BUCKETS } } }),
      api.GET("/api/projects/{projectId}/issues/{issueId}/stacktrace", { params: { path: { projectId, issueId } } }),
    ]);
    if (det.data) issue = det.data;
    else error = `${det.response.status} ${det.response.statusText}`;
    series = (ser.data ?? []).find((s) => s.fingerprint === det.data?.fingerprint) ?? null;
    stack = stk.data ?? null;
    loading = false;
  }

  async function loadSide() {
    const range = filters.rangeNanos;
    windowNanos = range;
    const path = { projectId, issueId };
    const [tri, envs, names, vers] = await Promise.all([
      api.GET("/api/projects/{projectId}/issues/{issueId}/triage", { params: { path } }),
      api.GET("/api/projects/{projectId}/issues/{issueId}/environments", { params: { path, query: range } }),
      api.GET("/api/projects/{projectId}/environments", { params: { path: { projectId } } }),
      api.GET("/api/projects/{projectId}/versions", { params: { path: { projectId } } }),
    ]);
    triage = tri.data ?? null;
    envCounts = envs.data ?? [];
    envNames = Object.fromEntries((names.data ?? []).map((e) => [e.id, e.name]));
    versions = vers.data ?? [];
  }

  async function setStatus(status: string) {
    if (!canEdit) return;
    busy = true;
    const { response } = await api.POST("/api/projects/{projectId}/issues/{issueId}/status", {
      params: { path: { projectId, issueId } },
      body: { status, resolvedInVersionSequence: null },
    });
    busy = false;
    if (response.ok) await load();
  }

  async function copyLink() {
    try {
      await navigator.clipboard.writeText(location.href);
      copied = true;
      setTimeout(() => (copied = false), 1500);
    } catch {
      copied = false;
    }
  }

  $effect(() => {
    void issueId;
    services.loadFor(projectId);
    load();
    loadSide();
  });
</script>

<nav class="crumbs mono muted">
  <a href={router.projectHref(projectId, "/issues")} use:link data-keep-filters="true">Issues</a>
  <Icon name="chevron-right" size={12} /><span>{issueId.slice(0, 8)}</span>
</nav>

{#if loading}
  <LoadingState rows={4} />
{:else if error}
  <ErrorState message={`Could not load issue (${error}).`} onretry={load} />
{:else if issue}
  <header class="head">
    <div class="titles">
      <div class="pills">
        <StatusPill status={label} version={label === "Regressed" ? ver(issue.lastSeenVersionSequence) : null} />
        <span class="tag mono">{services.name(projectId, issue.serviceId)}</span>
        {#each triage?.areas ?? [] as a (a.id)}<span class="tag mono" title="Area">{a.name}</span>{/each}
        {#each envTagNames as e (e)}<span class="tag mono" title="Environment">{e}</span>{/each}
      </div>
      <h1>{issue.errorType ?? "Issue"}</h1>
      <p class="mono msg">{issue.title}</p>
      <p class="muted">First seen {timeAgo(issue.firstSeenAtUtc)} · last seen {timeAgo(issue.lastSeenAtUtc)}{#if isResolved && issue.resolvedInVersionSequence != null} · resolved in {ver(issue.resolvedInVersionSequence)}{/if}</p>
    </div>
    <div class="actions">
      {#if isResolved}
        <button class="btn" disabled={!canEdit || busy} onclick={() => setStatus("Unresolved")}>Reopen</button>
      {:else}
        <button class="btn pri" disabled={!canEdit || busy} onclick={() => setStatus("Resolved")}><Icon name="check" size={14} />Resolve</button>
      {/if}
      <AssignMenu {projectId} {issueId} {triage} {canEdit} onchange={(t) => (triage = t)} />
      <AreaMenu {projectId} {issueId} {triage} {canEdit} onchange={(t) => (triage = t)} />
      <button class="btn" disabled={!canEdit || busy} onclick={() => setStatus("Ignored")}>Mute</button>
      <button class="btn" onclick={copyLink}><Icon name="copy" size={14} />{copied ? "Copied" : "Copy link"}</button>
    </div>
  </header>

  <div class="cols">
    <div class="main-col">
      <Panel label="Occurrences · window">
        <OccurrencesChart {buckets} {marker} total={int64(issue.count)} />
      </Panel>

      <Panel label="Correlation walk"><CorrelationWalk {projectId} current="issue" {issueId} errorType={issue.errorType ?? issue.title} /></Panel>

      <Panel label="Stack trace">
        {#if stack && stack.frames.length > 0}
          <div class="st-head">
            <span class="pill {stack.symbolicated ? 'res' : 'muted-pill'}">{stack.symbolicated ? "Symbolicated" : "Not symbolicated"}</span>
            {#if stack.message}<span class="muted mono st-msg">{stack.message}</span>{/if}
            <button class="btn raw-btn" onclick={() => (showRaw = !showRaw)}>{showRaw ? "Frames" : "Raw"}</button>
          </div>
          {#if showRaw}
            <pre class="raw mono">{stack.raw}</pre>
          {:else}
            <div class="frames">
              {#each inAppFrames as f, i (i)}
                <div class="frame">
                  <span class="fn mono">{f.function}</span>
                  {#if f.file}<span class="loc mono muted">{f.file}{#if f.line}:{f.line}{/if}</span>{/if}
                </div>
              {/each}
              {#if frameworkFrames.length > 0}
                <button class="fw-toggle" onclick={() => (showFramework = !showFramework)}>{showFramework ? "Hide" : "Show"} {frameworkFrames.length} framework frame{frameworkFrames.length === 1 ? "" : "s"}</button>
                {#if showFramework}
                  {#each frameworkFrames as f, i (i)}
                    <div class="frame fw"><span class="fn mono">{f.function}</span>{#if f.file}<span class="loc mono muted">{f.file}{#if f.line}:{f.line}{/if}</span>{/if}</div>
                  {/each}
                {/if}
              {/if}
            </div>
          {/if}
        {:else}
          <p class="muted small">No stack trace captured on this issue's occurrences. Browser errors and exceptions with a captured <span class="mono">exception.stacktrace</span> show frames here.</p>
        {/if}
      </Panel>

      <Breadcrumbs {projectId} {issueId} />
    </div>

    <div class="side-col">
      <Panel label="Version history">
        <div class="vh">
          <div class="vrow"><span class="vdot first"></span><span>First seen</span><span class="mono">{ver(issue.firstSeenVersionSequence)}</span></div>
          {#if issue.resolvedInVersionSequence != null}<div class="vrow"><span class="vdot res"></span><span>Resolved</span><span class="mono">{ver(issue.resolvedInVersionSequence)}</span></div>{/if}
          <div class="vrow"><span class="vdot {label === 'Regressed' ? 'regr' : 'last'}"></span><span>{label === "Regressed" ? "Regressed" : "Last seen"}</span><span class="mono">{ver(issue.lastSeenVersionSequence)}</span></div>
        </div>
        {#if issue.affectedVersionSequences && issue.affectedVersionSequences.length > 0}
          <p class="muted small">Affected: {issue.affectedVersionSequences.map((v) => ver(v)).join(", ")}</p>
        {/if}
      </Panel>

      <Panel label="Environments · window">
        <EnvironmentBreakdown rows={envRows} />
      </Panel>

      <Panel label="Details">
        <dl class="details">
          <dt class="muted">Assignee</dt>
          <dd>
            <AssignMenu {projectId} {issueId} {triage} {canEdit} compact label={triage?.assigneeEmail ?? "Unassigned"} onchange={(t) => (triage = t)} />
          </dd>
          <dt class="muted">Area</dt>
          <dd>
            {#if triage && triage.areas.length > 0}
              <span class="area-tags">{#each triage.areas as a (a.id)}<span class="tag mono">{a.name}</span>{/each}</span>
            {:else}<span class="muted">None</span>{/if}
          </dd>
          <dt class="muted">Service</dt><dd class="mono">{services.name(projectId, issue.serviceId)}</dd>
          <dt class="muted">Events</dt><dd class="mono">{int64(issue.count).toLocaleString()}</dd>
          <dt class="muted">Sessions</dt><dd class="mono">{series?.sessions ?? "-"}</dd>
          <dt class="muted">Fingerprint</dt><dd class="mono fp">{issue.fingerprint}</dd>
          <dt class="muted">Issue id</dt><dd class="mono fp">{issue.id}</dd>
          <dt class="muted">Last alert</dt><dd class="muted" title="Alert history is not persisted yet (alerts are dispatched, not recorded).">Not recorded</dd>
        </dl>
      </Panel>
    </div>
  </div>
{/if}

<style>
  .crumbs { display: flex; align-items: center; gap: var(--gap-1); }
  .head { display: flex; justify-content: space-between; gap: var(--gap-4); flex-wrap: wrap; align-items: flex-start; }
  .titles { display: flex; flex-direction: column; gap: var(--gap-2); min-width: 0; }
  .titles h1 { margin: 0; }
  .pills { display: flex; gap: var(--gap-2); align-items: center; }
  .msg { color: var(--text-2); word-break: break-word; }
  .actions { display: flex; gap: var(--gap-2); align-items: flex-start; flex-wrap: wrap; }
  .small { font-size: 12px; }

  .cols { display: flex; flex-wrap: wrap; gap: var(--gap-3); align-items: flex-start; }
  .main-col { flex: 3 1 520px; min-width: 0; display: flex; flex-direction: column; gap: var(--gap-3); }
  .side-col { flex: 1 1 260px; min-width: 0; display: flex; flex-direction: column; gap: var(--gap-3); }


  .vh { display: flex; flex-direction: column; gap: var(--gap-2); }
  .vrow { display: grid; grid-template-columns: 14px 1fr auto; gap: var(--gap-2); align-items: center; }
  .vdot { width: 10px; height: 10px; border-radius: 50%; }
  .vdot.first { background: var(--unres-fg); }
  .vdot.res { background: var(--res-fg); }
  .vdot.regr { background: var(--regr-fg); }
  .vdot.last { background: var(--muted); }

  .details { display: grid; grid-template-columns: 90px 1fr; gap: var(--gap-2) var(--gap-3); margin: 0; }
  .details dd { margin: 0; }
  .fp { word-break: break-all; }
  .area-tags { display: inline-flex; flex-wrap: wrap; gap: var(--gap-1); }

  .st-head { display: flex; align-items: center; gap: var(--gap-2); margin-bottom: var(--gap-3); flex-wrap: wrap; }
  .st-msg { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .raw-btn { margin-left: auto; }
  .raw { margin: 0; padding: var(--gap-3); background: var(--bg-sunken); border-radius: var(--r-ctl); overflow-x: auto; white-space: pre; color: var(--text-2); }
  .frames { display: flex; flex-direction: column; }
  .frame { display: flex; justify-content: space-between; gap: var(--gap-3); padding: 7px 10px; border-left: 2px solid var(--accent); background: var(--surface); border-radius: 0 var(--r-tag) var(--r-tag) 0; margin-bottom: 3px; }
  .frame.fw { border-left-color: var(--divider); opacity: 0.75; }
  .fn { color: var(--text); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .loc { white-space: nowrap; }
  .fw-toggle { background: none; border: 0; color: var(--accent); cursor: pointer; font: inherit; text-align: left; padding: 6px 0; }
</style>
