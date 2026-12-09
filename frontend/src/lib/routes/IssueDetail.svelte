<script lang="ts">
  // Issue detail (README 7.2 / TOBS-26): header with status + service/area/env tags + lifecycle + actions (resolve,
  // assign, tag area, mute, copy link), an occurrences chart (from the TOBS-25 issue series) with the deploy marker,
  // the correlation walk, the stack trace (TOBS-27, the StackTrace component), breadcrumbs, and a side column
  // (version history, environment breakdown, details). The route's issueId is the Issue's id or its short id
  // (ISS-1042, TOBS-65): the Issue read resolves either, and every other read uses the id it returns.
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
  import StackTrace from "../components/StackTrace.svelte";
  import { issueStatusLabel, int64, timeAgo } from "../format";
  import { deployMarker, environmentRows, environmentTags, versionLabel } from "../issueDetail";
  import { issueKey, issuePath } from "../issueKey";
  import { alertKindLabel, deliverySummary, deliveryTitle } from "../alerts";
  import IssueKey from "../components/issue/IssueKey.svelte";

  interface Props {
    projectId: string;
    /** The Issue's id, or its short id (ISS-1042). */
    issueId: string;
  }
  let { projectId, issueId }: Props = $props();

  type Issue = components["schemas"]["Issue"];
  type Series = components["schemas"]["IssueSeries"];

  type Stack = components["schemas"]["StackTraceView"];
  type Triage = components["schemas"]["IssueTriageView"];
  type EnvCount = components["schemas"]["EnvironmentCount"];
  type Version = components["schemas"]["VersionSummary"];
  type LastAlert = components["schemas"]["IssueLastAlertView"];

  let issue = $state<Issue | null>(null);
  let series = $state<Series | null>(null);
  let stack = $state<Stack | null>(null);
  let loading = $state(true);
  let error = $state<string | null>(null);
  let busy = $state(false);
  let copied = $state(false);

  const canEdit = $derived(session.can("EditCapturePolicy", { project: projectId }));
  // The Issue's real id once read: what the side reads, the actions and the child panels address it by.
  const id = $derived(issue?.id ?? "");
  const key = $derived(issueKey(issue?.shortId));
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
  // The latest recorded alert for this Issue (TOBS-99); null until read, or when the read failed.
  let lastAlert = $state<LastAlert | null>(null);
  let windowNanos = $state<{ start: string; end: string }>({ start: "0", end: "0" });

  const marker = $derived(
    issue?.serviceId ? deployMarker(versions, issue.serviceId, windowNanos.start, windowNanos.end, BUCKETS) : null,
  );
  const envRows = $derived(environmentRows(envCounts, envNames));
  const envTagNames = $derived(environmentTags(envRows));
  const ver = (seq: number | string | null | undefined) => versionLabel(versions, issue?.serviceId ?? "", seq);

  /** Read the Issue (by whatever the route names it), then what hangs off its id. Returns the id, or null when the
   *  Issue could not be read. */
  async function load(): Promise<string | null> {
    loading = true;
    error = null;
    const { start, end } = filters.rangeNanos;
    const [det, ser] = await Promise.all([
      api.GET("/api/projects/{projectId}/issues/{issueId}", { params: { path: { projectId, issueId } } }),
      api.GET("/api/projects/{projectId}/issues/series", { params: { path: { projectId }, query: { start, end, buckets: BUCKETS } } }),
    ]);
    const resolved = det.data?.id ?? null;
    if (!det.data || !resolved) {
      error = `${det.response.status} ${det.response.statusText}`;
      loading = false;
      return null;
    }
    const stk = await api.GET("/api/projects/{projectId}/issues/{issueId}/stacktrace", {
      params: { path: { projectId, issueId: resolved } },
    });
    issue = det.data;
    series = (ser.data ?? []).find((s) => s.fingerprint === det.data?.fingerprint) ?? null;
    stack = stk.data ?? null;
    loading = false;
    return resolved;
  }

  async function loadSide(resolvedId: string) {
    const range = filters.rangeNanos;
    windowNanos = range;
    const path = { projectId, issueId: resolvedId };
    const [tri, envs, names, vers, last] = await Promise.all([
      api.GET("/api/projects/{projectId}/issues/{issueId}/triage", { params: { path } }),
      api.GET("/api/projects/{projectId}/issues/{issueId}/environments", { params: { path, query: range } }),
      api.GET("/api/projects/{projectId}/environments", { params: { path: { projectId } } }),
      api.GET("/api/projects/{projectId}/versions", { params: { path: { projectId } } }),
      api.GET("/api/projects/{projectId}/issues/{issueId}/last-alert", { params: { path } }),
    ]);
    triage = tri.data ?? null;
    lastAlert = last.data ?? null;
    envCounts = envs.data ?? [];
    envNames = Object.fromEntries((names.data ?? []).map((e) => [e.id, e.name]));
    versions = vers.data ?? [];
  }

  async function setStatus(status: string) {
    if (!canEdit || !id) return;
    busy = true;
    const { response } = await api.POST("/api/projects/{projectId}/issues/{issueId}/status", {
      params: { path: { projectId, issueId: id } },
      body: { status, resolvedInVersionSequence: null },
    });
    busy = false;
    if (response.ok) await load();
  }

  // The link names the Issue by its short id when it has one, whichever form the page was opened with.
  async function copyLink() {
    try {
      const href = issue ? `${location.origin}${router.projectHref(projectId, issuePath(issue))}${location.search}` : location.href;
      await navigator.clipboard.writeText(href);
      copied = true;
      setTimeout(() => (copied = false), 1500);
    } catch {
      copied = false;
    }
  }

  $effect(() => {
    void issueId;
    issue = null;
    services.loadFor(projectId);
    load().then((resolved) => {
      if (resolved) loadSide(resolved);
    });
  });
</script>

<nav class="crumbs mono muted">
  <a href={router.projectHref(projectId, "/issues")} use:link data-keep-filters="true">Issues</a>
  <Icon name="chevron-right" size={12} />{#if issue}<IssueKey id={issue.id} shortId={issue.shortId} />{:else}<span>{issueId.slice(0, 8)}</span>{/if}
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
        {#if key}<strong class="key mono" data-issue-key={key}>{key}</strong>{/if}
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
      <AssignMenu {projectId} issueId={id} {triage} {canEdit} onchange={(t) => (triage = t)} />
      <AreaMenu {projectId} issueId={id} {triage} {canEdit} onchange={(t) => (triage = t)} />
      <button class="btn" disabled={!canEdit || busy} onclick={() => setStatus("Ignored")}>Mute</button>
      <button class="btn" onclick={copyLink}><Icon name="copy" size={14} />{copied ? "Copied" : "Copy link"}</button>
    </div>
  </header>

  <div class="cols">
    <div class="main-col">
      <Panel label="Occurrences · window">
        <OccurrencesChart {buckets} {marker} total={int64(issue.count)} />
      </Panel>

      <Panel label="Correlation walk"><CorrelationWalk {projectId} current="issue" issueId={id} errorType={issue.errorType ?? issue.title} /></Panel>

      <Panel label="Stack trace"><StackTrace {projectId} {stack} /></Panel>

      <Breadcrumbs {projectId} issueId={id} />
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
            <AssignMenu {projectId} issueId={id} {triage} {canEdit} compact label={triage?.assigneeEmail ?? "Unassigned"} onchange={(t) => (triage = t)} />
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
          {#if key}<dt class="muted">Short id</dt><dd class="mono">{key}</dd>{/if}
          <dt class="muted">Issue id</dt><dd class="mono fp">{issue.id}</dd>
          <dt class="muted">Last alert</dt>
          {#if lastAlert?.latest}
            {@const la = lastAlert.latest}
            {@const sent = deliverySummary(la.deliveries)}
            <dd class="last-alert" title={new Date(la.atUtc).toLocaleString()}>
              {alertKindLabel(la.kind)} · {timeAgo(la.atUtc)}
              <span class="adeliv {sent.tone}" title={la.deliveries.map(deliveryTitle).join("\n")}>{sent.text}</span>
            </dd>
          {:else if lastAlert}
            <dd class="muted last-alert">None recorded</dd>
          {:else}
            <dd class="muted last-alert">-</dd>
          {/if}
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
  .key { font-size: 13px; }
  .msg { color: var(--text-2); word-break: break-word; }
  .actions { display: flex; gap: var(--gap-2); align-items: flex-start; flex-wrap: wrap; }
  .small { font-size: 12px; }
  .last-alert { display: flex; flex-direction: column; gap: 2px; }
  .adeliv { font-size: 12px; color: var(--muted); }
  .adeliv.ok { color: var(--res-fg); }
  .adeliv.err { color: var(--err); }
  .adeliv.warn { color: var(--warn); }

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
</style>
