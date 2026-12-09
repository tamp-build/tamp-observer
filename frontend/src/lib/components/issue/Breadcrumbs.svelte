<script lang="ts">
  // Breadcrumbs (README 7.2): what led up to the latest occurrence, browser and server on one timeline. Built only
  // from telemetry already captured: the spans and logs on the occurrence's trace, and the logs carrying its session
  // id (the browser's captured errors arrive as such logs). Clicks and navigation are not captured by the browser
  // SDK, so they cannot appear here and the panel says so rather than implying a complete trail.
  import { api } from "../../api/client";
  import { buildBreadcrumbs, crumbOffset, type Breadcrumb } from "../../issueDetail";
  import { addMs, nanos } from "../../nanos";
  import Panel from "../ui/Panel.svelte";

  interface Props {
    projectId: string;
    issueId: string;
  }
  let { projectId, issueId }: Props = $props();

  // How far before the occurrence to look for session logs.
  const LOOKBACK_MS = 10 * 60_000;

  let crumbs = $state<Breadcrumb[]>([]);
  let loading = $state(true);
  let anchored = $state(false);

  const origin = $derived(crumbs.length > 0 ? crumbs[0].atNanos : 0n);

  async function load() {
    loading = true;
    const { data: corr } = await api.GET("/api/projects/{projectId}/issues/{issueId}/correlation", {
      params: { path: { projectId, issueId } },
    });
    const at = nanos(corr?.atUnixNano);
    anchored = !!corr && at > 0n && !!(corr.traceId || corr.sessionId);
    if (!corr || !anchored) {
      crumbs = [];
      loading = false;
      return;
    }

    const [trace, session] = await Promise.all([
      corr.traceId
        ? api.GET("/api/projects/{projectId}/traces/{traceId}", { params: { path: { projectId, traceId: corr.traceId } } })
        : Promise.resolve(null),
      corr.sessionId
        ? api.GET("/api/projects/{projectId}/logs", {
            params: {
              path: { projectId },
              query: { start: addMs(at, -LOOKBACK_MS), end: addMs(at, 60_000), sessionId: corr.sessionId, limit: 200 },
            },
          })
        : Promise.resolve(null),
    ]);

    crumbs = buildBreadcrumbs({
      occurrenceNanos: at,
      occurrenceSpanId: corr.spanId ?? null,
      spans: trace?.data?.spans ?? [],
      traceLogs: trace?.data?.logs ?? [],
      sessionLogs: session?.data?.logs ?? [],
    });
    loading = false;
  }

  $effect(() => {
    void issueId;
    load();
  });
</script>

<Panel label="Breadcrumbs · browser and server, one timeline">
  {#if loading}
    <p class="muted small">Loading…</p>
  {:else if !anchored}
    <p class="muted small">The latest occurrence carries no trace id or session id, so there is nothing to thread a timeline through.</p>
  {:else if crumbs.length === 0}
    <p class="muted small">No spans or logs were captured around the latest occurrence.</p>
  {:else}
    <p class="muted small cap">Times relative to the first event. Built from the occurrence's trace and session telemetry; browser clicks and navigation are not captured yet.</p>
    <div class="list">
      {#each crumbs as c, i (i)}
        <div class="bc" class:current={c.current}>
          <span class="mono muted">{crumbOffset(c.atNanos, origin)}</span>
          <span class="tag src">{c.source}</span>
          <span class="mono kind {c.tone}">{c.kind}</span>
          <span class="mono msg" title={c.message}>{c.message}</span>
        </div>
      {/each}
    </div>
  {/if}
</Panel>

<style>
  .small { font-size: 12px; margin: 0; }
  .cap { margin-bottom: var(--gap-2); }
  .list { display: flex; flex-direction: column; }
  .bc { display: grid; grid-template-columns: 64px 64px 96px minmax(0, 1fr); gap: var(--gap-2); align-items: center; padding: 6px 8px; border-radius: var(--r-tag); }
  .bc.current { background: var(--regr-wash); }
  .src { justify-self: start; }
  .kind { color: var(--text-2); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .kind.exception { color: var(--regr-fg); }
  .kind.error { color: var(--err); }
  .kind.warn { color: var(--warn); }
  .msg { color: var(--text-2); min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
</style>
