<script lang="ts">
  // Issues list (README 7.1), matched to the design: regression callout, status tabs with counts, query +
  // Service/Area/Sort controls, bulk actions, and the dense issue table. The query field speaks the server's
  // grammar (TOBS-32: is:/service:/version:/area: + free text), so filtering and sorting run in the store over
  // every issue, not over a loaded page; an ISS-1042 or id:1042 term finds one Issue by its short id (TOBS-65), which
  // each row also shows and links by. The Service and Area menus edit that same query string; the Area menu offers
  // the project's Area vocabulary and its service namespaces, since area: matches either (TOBS-72). The bulk bar
  // (BulkActions) resolves, assigns, tags and mutes the selection through the per-issue endpoints. At phone width
  // (README 7.7, TOBS-31) rows are triage cards: tapping one opens the card detail sheet (Resolve / Mute / Assign)
  // instead of the desktop page, and the bottom bar's Search tab lands here with `?search=1`, focusing the query
  // field. The filter bar's environment and version narrow the list and the tab counts on the server (TOBS-141); the
  // per-issue trend and sessions come from the rollup, which cannot be narrowed, and say so while a scope is set.
  import { untrack } from "svelte";
  import { api } from "../api/client";
  import type { components } from "../api/schema";
  import { router } from "../router.svelte";
  import { instance } from "../stores/instance.svelte";
  import { services } from "../stores/services.svelte";
  import { session } from "../stores/session.svelte";
  import FilterBar from "../components/shell/FilterBar.svelte";
  import StatusPill from "../components/ui/StatusPill.svelte";
  import Sparkline from "../components/ui/Sparkline.svelte";
  import LoadingState from "../components/ui/LoadingState.svelte";
  import EmptyState from "../components/ui/EmptyState.svelte";
  import ErrorState from "../components/ui/ErrorState.svelte";
  import Icon from "../components/ui/Icon.svelte";
  import IssueSheet from "../components/IssueSheet.svelte";
  import BulkActions from "../components/issue/BulkActions.svelte";
  import IssueKey from "../components/issue/IssueKey.svelte";
  import UnscopedTag from "../components/ui/UnscopedTag.svelte";
  import { issuePath } from "../issueKey";
  import { filters } from "../stores/filters.svelte";
  import { issueStatusLabel, int64, timeAgo } from "../format";
  import { areasFrom, nextSort, setTerm, tabFor, termValues, type IssueSortKey, type QueryKey } from "../issueQuery";
  import { PHONE_QUERY, regressionRelease } from "../mobile";
  import { problemMessage } from "../net";
  import { versionRange, versionText } from "../issueDetail";

  interface Props {
    projectId: string;
  }
  let { projectId }: Props = $props();

  // The list item carries the version strings beside the sequences (TOBS-147).
  type Issue = components["schemas"]["IssueListItem"];
  type Counts = components["schemas"]["IssueCounts"];

  const TABS: { label: string; status: string }[] = [
    { label: "Unresolved", status: "Unresolved" },
    { label: "Regressed", status: "Regressed" },
    { label: "Resolved", status: "Resolved" },
    { label: "Muted", status: "Ignored" },
  ];
  const PAGE = 100;

  type Series = components["schemas"]["IssueSeries"];
  type Release = components["schemas"]["ReleaseView"];

  let activeTab = $state("Unresolved");
  let issues = $state<Issue[]>([]);
  let counts = $state<Counts | null>(null);
  let seriesMap = $state<Record<string, Series>>({});
  let loading = $state(true);
  let error = $state<string | null>(null);
  let queryError = $state<string | null>(null);
  // `query` is the field as typed; `applied` is what the list currently reflects (set on submit / menu pick).
  let query = $state("");
  let applied = $state("");
  let limit = $state(PAGE);
  let sortBy = $state<IssueSortKey>("last");
  let menu = $state<"service" | "area" | null>(null);
  let selected = $state<Set<string>>(new Set());
  let vocabulary = $state<string[]>([]);
  let releases = $state<Release[] | null>(null);
  let sheet = $state<Issue | null>(null);
  let searching = $state(false);
  let queryInput = $state<HTMLInputElement | null>(null);
  const canEdit = $derived(session.can("EditCapturePolicy", { project: projectId }));
  const projectName = $derived(instance.project(projectId)?.name ?? "Project");
  const serviceOptions = $derived(services.list(projectId));
  const areaOptions = $derived(areasFrom([...vocabulary, ...services.namespacesOf(projectId)]));
  const activeService = $derived(termValues(applied, "service")[0] ?? null);
  const activeArea = $derived(termValues(applied, "area")[0] ?? null);
  const hasMore = $derived(issues.length >= limit);
  const regrRelease = $derived(regressionRelease(releases));
  const SEARCH_HINTS = ["is:regressed", "is:open", "service:", "area:", "version:", "env:", "id:"];

  // A tap on a card at phone width opens the detail sheet; elsewhere (and with modifier keys) the row is a link.
  function openRow(e: MouseEvent, issue: Issue) {
    if (e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    e.preventDefault();
    if (window.matchMedia(PHONE_QUERY).matches) sheet = issue;
    else router.navigate(router.projectHref(projectId, issuePath(issue)), { preserveQuery: true });
  }

  function hint(term: string) {
    query = query.trim() ? `${query.trim()} ${term}` : term;
    queryInput?.focus();
  }

  const SORT_LABEL: Record<IssueSortKey, string> = { last: "last seen", events: "events", first: "first seen" };

  function urlQuery(): string {
    return new URLSearchParams(window.location.search).get("q") ?? "";
  }

  // Keep ?q= in the URL so a filtered list is shareable and the command palette / Search tab can route here.
  function syncUrl() {
    const params = new URLSearchParams(window.location.search);
    if (applied.trim()) params.set("q", applied.trim());
    else params.delete("q");
    const search = params.toString();
    window.history.replaceState({}, "", window.location.pathname + (search ? "?" + search : ""));
  }

  function apply(next: string) {
    query = next;
    applied = next;
    limit = PAGE;
    selected = new Set();
    const tab = tabFor(next);
    if (tab) activeTab = tab;
    syncUrl();
    load();
  }

  function applyQuery(e: Event) {
    e.preventDefault();
    apply(query);
  }

  function pick(key: QueryKey, value: string | null) {
    menu = null;
    apply(setTerm(applied, key, value));
  }

  function cycleSort() {
    sortBy = nextSort(sortBy);
    limit = PAGE;
    load();
  }

  function loadMore() {
    limit += PAGE;
    load();
  }

  function toggle(id: string | undefined) {
    if (!id) return;
    const next = new Set(selected);
    if (next.has(id)) next.delete(id);
    else next.add(id);
    selected = next;
  }

  async function bulkFinished(next: Set<string>) {
    selected = next;
    await Promise.all([load(), loadVocabulary()]);
  }

  // The Area vocabulary feeds the Area filter menu next to the service namespaces (a new tag shows up after a bulk
  // tag adds it). A failed read just leaves the namespaces.
  async function loadVocabulary() {
    const { data } = await api.GET("/api/projects/{projectId}/areas", { params: { path: { projectId } } });
    vocabulary = (data ?? []).map((a) => a.name);
  }

  function countFor(label: string): number | null {
    if (!counts) return null;
    switch (label) {
      case "Unresolved": return int64(counts.unresolved);
      case "Regressed": return int64(counts.regressed);
      case "Resolved": return int64(counts.resolved);
      case "Muted": return int64(counts.muted);
      default: return null;
    }
  }
  const sparkColor: Record<string, string> = {
    Unresolved: "var(--unres-fg)", Regressed: "var(--regr-fg)", Resolved: "var(--res-fg)", Muted: "var(--muted)",
  };

  async function load() {
    loading = true;
    error = null;
    queryError = null;
    const status = TABS.find((t) => t.label === activeTab)?.status;
    const { start, end } = filters.rangeNanos;
    const q = applied.trim() || undefined;
    const scope = filters.scope;
    const [list, c, series] = await Promise.all([
      api.GET("/api/projects/{projectId}/issues", { params: { path: { projectId }, query: { status, limit, q, sort: sortBy, ...scope } } }),
      api.GET("/api/projects/{projectId}/issues/counts", { params: { path: { projectId }, query: { ...scope } } }),
      api.GET("/api/projects/{projectId}/issues/series", { params: { path: { projectId }, query: { start, end, buckets: 24 } } }),
    ]);
    if (list.data) issues = list.data;
    else if (list.response.status === 400) {
      // The server names the term it could not use; show it at the field instead of a page error.
      issues = [];
      queryError = problemMessage(list.error) ?? "The query could not be understood.";
    } else error = `${list.response.status} ${list.response.statusText}`;
    if (c.data) counts = c.data;
    // Name the release behind the regressions in the callout, when one accounts for them. Releases are counted over
    // every environment, so a scoped list does not name one beside its own count.
    if (counts && int64(counts.regressed) > 0 && releases === null && !filters.scoped) {
      const rel = await api.GET("/api/projects/{projectId}/releases", { params: { path: { projectId }, query: { limit: 10 } } });
      releases = rel.data ?? [];
    }
    const map: Record<string, Series> = {};
    for (const s of series.data ?? []) map[s.fingerprint] = s;
    seriesMap = map;
    loading = false;
  }

  function setTab(label: string) {
    activeTab = label;
    // An is: term would override the tab on the server, so switching tabs drops it from the query.
    if (termValues(applied, "is").length > 0) {
      apply(setTerm(applied, "is", null));
      return;
    }
    limit = PAGE;
    load();
  }

  // A new environment or version reloads the list (the first run is the route effect's own load).
  let scopeSeen = false;
  $effect(() => {
    void filters.env;
    void filters.version;
    untrack(() => {
      if (!scopeSeen) {
        scopeSeen = true;
        return;
      }
      limit = PAGE;
      selected = new Set();
      load();
    });
  });

  // ?q= belongs to this list, not to the global filters: drop it when leaving, so links that carry the filters
  // forward do not re-apply an old query later.
  $effect(() => () => {
    const params = new URLSearchParams(window.location.search);
    if (!params.has("q")) return;
    params.delete("q");
    const search = params.toString();
    window.history.replaceState(window.history.state, "", window.location.pathname + (search ? "?" + search : ""));
  });

  // Re-read ?q= whenever the route changes (the command palette and Search tab navigate here with a query).
  $effect(() => {
    void projectId;
    void router.route;
    untrack(() => {
      const q = urlQuery();
      releases = null;
      searching = new URLSearchParams(window.location.search).get("search") === "1";
      if (searching) queueMicrotask(() => queryInput?.focus());
      query = q;
      applied = q;
      const tab = tabFor(q);
      if (tab) activeTab = tab;
      services.loadFor(projectId);
      loadVocabulary();
      load();
    });
  });
</script>

<svelte:window
  onclick={(e) => { if (menu && !(e.target as Element | null)?.closest?.(".menu-wrap")) menu = null; }}
  onkeydown={(e) => { if (e.key === "Escape") menu = null; }}
/>

<header class="surface-head">
  <div><p class="h">{projectName}</p><h1>Issues</h1></div>
  <FilterBar {projectId} />
</header>

{#if counts && int64(counts.regressed) > 0}
  <section class="callout">
    <span class="pill regr"><Icon name="refresh" size={12} />{counts.regressed} regressed</span>
    {#if regrRelease}
      <p class="msg">{regrRelease.regressedIssues} came back in <span class="mono">{regrRelease.version}</span> ({regrRelease.serviceName}), deployed {timeAgo(regrRelease.deployedAtUtc)}.</p>
    {:else}
      <p class="msg">{counts.regressed} issue{counts.regressed === 1 ? "" : "s"} you resolved in an earlier version have come back in a later one.</p>
    {/if}
    <button class="btn" onclick={() => setTab("Regressed")}>Review regressions</button>
  </section>
{/if}

<div class="tabbar">
  <div class="tabs">
    {#each TABS as tab (tab.label)}
      <button class="tab" class:on={activeTab === tab.label} onclick={() => setTab(tab.label)}>
        {tab.label}
        {#if countFor(tab.label) !== null}<span class="ct" class:regr-ct={tab.label === "Regressed"}>{countFor(tab.label)}</span>{/if}
      </button>
    {/each}
  </div>
  <div class="tools">
    <form class="field q" class:bad={!!queryError} onsubmit={applyQuery}><Icon name="search" size={14} /><input class="mono" bind:this={queryInput} bind:value={query} placeholder="ISS-1042 service:api area:billing version:1.8.2 text" aria-label="Filter issues" aria-invalid={!!queryError} /></form>
    <div class="menu-wrap">
      <button class="btn" class:set={!!activeService} aria-haspopup="menu" aria-expanded={menu === "service"} onclick={() => (menu = menu === "service" ? null : "service")}>
        Service{activeService ? `: ${activeService}` : ""}<Icon name="chevron-down" size={12} />
      </button>
      {#if menu === "service"}
        <div class="panel pop" role="menu">
          <button class="item" role="menuitem" class:on={!activeService} onclick={() => pick("service", null)}>Any service</button>
          {#each serviceOptions as svc (svc.id)}
            <button class="item mono" role="menuitem" class:on={activeService === svc.name} onclick={() => pick("service", svc.name)}>{svc.name}</button>
          {:else}
            <p class="muted none">No services seen yet.</p>
          {/each}
        </div>
      {/if}
    </div>
    <div class="menu-wrap">
      <button class="btn" class:set={!!activeArea} aria-haspopup="menu" aria-expanded={menu === "area"} onclick={() => (menu = menu === "area" ? null : "area")}>
        Area{activeArea ? `: ${activeArea}` : ""}<Icon name="chevron-down" size={12} />
      </button>
      {#if menu === "area"}
        <div class="panel pop" role="menu">
          <button class="item" role="menuitem" class:on={!activeArea} onclick={() => pick("area", null)}>Any area</button>
          {#each areaOptions as area (area)}
            <button class="item mono" role="menuitem" class:on={activeArea === area} onclick={() => pick("area", area)}>{area}</button>
          {:else}
            <p class="muted none">No areas yet. Tag an issue with an area, or set a service's <span class="mono">service.namespace</span>.</p>
          {/each}
        </div>
      {/if}
    </div>
    <button class="btn" onclick={cycleSort}>Sort: {SORT_LABEL[sortBy]}</button>
  </div>
</div>
{#if queryError}<p class="qerr" role="alert">{queryError}</p>{/if}
{#if searching}
  <div class="hints" aria-label="Query terms">
    {#each SEARCH_HINTS as h (h)}<button class="btn mono" onclick={() => hint(h)}>{h}</button>{/each}
  </div>
{/if}

<div class="mob-hide">
  <BulkActions {projectId} {selected} {canEdit} onfinished={bulkFinished} />
</div>

<section class="panel table">
  {#if loading}
    <LoadingState rows={6} />
  {:else if error}
    <ErrorState message={`Could not load issues (${error}).`} onretry={load} />
  {:else if issues.length === 0}
    <EmptyState message={applied.trim() ? "No issues match this query." : `No ${activeTab.toLowerCase()} issues.`} />
  {:else}
    <div class="scroll-x"><div class="grid-wrap">
      <div class="tr th">
        <span></span><span>Issue</span><span>Last 24h <UnscopedTag /></span><span class="num">Events</span>
        <span class="num">Sessions</span><span>Last / first seen</span><span>Versions</span>
      </div>
      {#each issues as issue (issue.id)}
        {@const label = issueStatusLabel(issue.status)}
        <a class="tr row" href={router.projectHref(projectId, issuePath(issue))} onclick={(e) => openRow(e, issue)}>
          <input class="mob-hide" type="checkbox" aria-label="Select issue" checked={!!issue.id && selected.has(issue.id)} disabled={!canEdit} onclick={(e) => { e.preventDefault(); e.stopPropagation(); toggle(issue.id); }} />
          <div class="issue">
            <div class="issue-line">
              <StatusPill status={label} />
              <span class="muted tiny ago mob-only">{timeAgo(issue.lastSeenAtUtc)}</span>
              <strong class="type">{issue.errorType ?? "Error"}</strong>
              <span class="muted msg">{issue.title}</span>
            </div>
            <div class="issue-meta">
              <IssueKey id={issue.id} shortId={issue.shortId} class="muted" />
              <span class="mono svc">{services.name(projectId, issue.serviceId)}</span>
              {#if label === "Regressed"}<span class="n-regr">regressed in {versionText(issue.lastSeenVersion, issue.lastSeenVersionSequence)}</span>{/if}
              {#if label === "Resolved" && issue.resolvedInVersionSequence != null}<span class="n-res">resolved in {versionText(issue.resolvedInVersion, issue.resolvedInVersionSequence)}</span>{/if}
            </div>
          </div>
          <span class="spark mob-hide"><Sparkline values={seriesMap[issue.fingerprint]?.buckets?.map((n) => int64(n)) ?? []} color={sparkColor[label]} /></span>
          <span class="num mono">{int64(issue.count).toLocaleString()}<span class="mob-only"> ev</span></span>
          <span class="num mono mob-hide" class:muted={!seriesMap[issue.fingerprint]?.sessions}>{seriesMap[issue.fingerprint]?.sessions ?? "-"}</span>
          <span class="seen mob-hide"><span>{timeAgo(issue.lastSeenAtUtc)}</span><span class="muted tiny">{timeAgo(issue.firstSeenAtUtc)}</span></span>
          <span class="mono vers">{versionRange(issue)}</span>
        </a>
      {/each}
    </div></div>
    <div class="foot">
      <p class="muted">Showing {issues.length}{applied.trim() ? " matching" : ""}{counts && !applied.trim() ? ` of ${counts.total}` : ""} · grouped by fingerprint.</p>
      {#if hasMore}<button class="btn" onclick={loadMore}>Load more</button>{/if}
    </div>
  {/if}
</section>

{#if sheet}
  <IssueSheet
    {projectId}
    issue={sheet}
    sessions={seriesMap[sheet.fingerprint]?.sessions != null ? int64(seriesMap[sheet.fingerprint].sessions) : null}
    {canEdit}
    onclose={() => (sheet = null)}
    onchanged={load}
  />
{/if}

<style>
  .surface-head { display: flex; align-items: flex-end; justify-content: space-between; gap: var(--gap-4); flex-wrap: wrap; }
  .surface-head h1 { margin: 0; }
  .callout { display: flex; flex-wrap: wrap; align-items: center; gap: var(--gap-3) var(--gap-4); padding: 12px 16px; border: 1px solid var(--regr-border); border-radius: var(--r-panel); background: var(--regr-wash); }
  .callout .msg { margin: 0; flex: 1 1 320px; color: #f1dcc8; }
  .tabbar { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 8px 16px; border-bottom: 1px solid var(--border); }
  .tabs { display: flex; flex-wrap: wrap; gap: 2px; }
  .regr-ct { background: var(--regr-bg); color: var(--regr-fg); }
  .tools { display: flex; flex-wrap: wrap; gap: var(--gap-2); padding-bottom: 8px; }
  .q { width: 280px; max-width: 100%; }
  .table { background: var(--table-bg); }
  .grid-wrap { min-width: 960px; }
  .tr { display: grid; grid-template-columns: 20px minmax(0, 1fr) 124px 72px 72px 108px 116px; gap: 14px; align-items: center; padding: 10px 14px; border-top: 1px solid var(--divider); }
  .tr.row { color: var(--text); }
  .tr.row:hover { background: var(--surface-hover); }
  .th { border-top: 0; padding: 8px 14px; font-size: var(--fs-label); color: var(--muted); text-transform: uppercase; letter-spacing: 0.06em; font-weight: 600; }
  .issue { min-width: 0; display: flex; flex-direction: column; gap: 5px; }
  .issue-line { display: flex; gap: 8px; align-items: center; min-width: 0; }
  .type { white-space: nowrap; }
  .msg { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; min-width: 0; }
  .issue-meta { display: flex; gap: 8px; flex-wrap: wrap; align-items: center; font-size: 12px; }
  .svc { color: var(--text-2); }
  .n-regr { color: var(--regr-fg); }
  .n-res { color: var(--res-fg); }
  .spark { display: block; }
  .seen { display: flex; flex-direction: column; }
  .tiny { font-size: 11px; }
  .vers { color: var(--text-2); }
  .foot { display: flex; align-items: center; justify-content: space-between; gap: var(--gap-3); padding: 10px 14px; border-top: 1px solid var(--divider); font-size: 12px; }
  .foot p { margin: 0; }
  .q.bad { border-color: var(--err); }
  .qerr { margin: 0; color: var(--err); font-size: 12px; }
  .menu-wrap { position: relative; }
  .btn.set { border-color: var(--accent); color: var(--text); }
  .pop { position: absolute; left: 0; top: calc(100% + 6px); min-width: 220px; max-height: 320px; overflow-y: auto; padding: var(--gap-1); display: flex; flex-direction: column; gap: 1px; z-index: 20; }
  .item { display: block; width: 100%; padding: var(--gap-2) var(--gap-3); border: 0; border-radius: var(--r-ctl); background: none; color: var(--text-nav); font: inherit; text-align: left; cursor: pointer; }
  .item:hover { background: var(--surface-hover); color: var(--text); }
  .item.on { background: var(--surface-sel); color: var(--text); font-weight: 600; }
  .none { margin: 0; padding: var(--gap-2) var(--gap-3); font-size: 12px; }
  .mob-only { display: none; }
  .hints { display: flex; flex-wrap: wrap; gap: var(--gap-2); }
  /* Mobile triage cards (README 7.7): status + last seen, type, two-line message, service and event count. */
  @media (max-width: 640px) {
    .mob-hide { display: none; }
    .mob-only { display: inline; }
    .q { width: 100%; }
    .tools { width: 100%; }
    .tools .btn, .hints .btn, .callout .btn { min-height: 44px; }
    .callout .btn { flex: 1 1 100%; justify-content: center; }
    .table { background: none; border: 0; }
    .grid-wrap { min-width: 0; display: flex; flex-direction: column; gap: 10px; }
    .tr.th { display: none; }
    .tr.row { grid-template-columns: minmax(0, 1fr) auto; gap: 6px 10px; align-items: end; padding: 12px 14px; border: 1px solid var(--border); border-radius: 10px; background: var(--surface); }
    .issue-line { flex-wrap: wrap; }
    .ago { margin-left: auto; }
    .type { flex-basis: 100%; font-size: 15px; }
    .msg { flex-basis: 100%; white-space: normal; display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; }
    .vers { display: none; }
    .foot { border-top: 0; padding: 4px 0; }
  }
</style>
