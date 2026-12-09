<script lang="ts">
  // Alerts (README section 9: not designed yet), wired to GET /api/projects/{id}/alerts. The built-in
  // new-issue / regressed-issue rules show here with the recorded alert history (TOBS-99): what fired, when, for which
  // Issue, service and version, and what each enabled channel did with it. History pages newest first through the
  // endpoint's cursor. The rule builder is a follow-up.
  import { api } from "../api/client";
  import type { components } from "../api/schema";
  import { router, link } from "../router.svelte";
  import LoadingState from "../components/ui/LoadingState.svelte";
  import EmptyState from "../components/ui/EmptyState.svelte";
  import ErrorState from "../components/ui/ErrorState.svelte";
  import Panel from "../components/ui/Panel.svelte";
  import { int64, timeAgo } from "../format";
  import { issueKey, issuePath } from "../issueKey";
  import { alertKindLabel, deliveryTitle, outcomeLabel, outcomeTone } from "../alerts";
  import IssueKey from "../components/issue/IssueKey.svelte";
  import { guard, timeout } from "../net";

  interface Props {
    projectId: string;
  }
  let { projectId }: Props = $props();

  type Alerts = components["schemas"]["AlertsView"];
  type AlertEvent = components["schemas"]["AlertEventView"];

  const PAGE = 50;

  let data = $state<Alerts | null>(null);
  let history = $state<AlertEvent[]>([]);
  let next = $state<string | null>(null);
  let loading = $state(true);
  let loadingMore = $state(false);
  let error = $state<string | null>(null);
  let moreError = $state<string | null>(null);

  async function load() {
    loading = true;
    error = null;
    moreError = null;
    error = await guard("load alerts", async () => {
      const res = await api.GET("/api/projects/{projectId}/alerts", {
        params: { path: { projectId }, query: { limit: PAGE } },
        ...timeout(),
      });
      if (res.data) {
        data = res.data;
        history = res.data.history;
        next = res.data.nextCursor ?? null;
      }
      return res.response;
    });
    loading = false;
  }

  async function loadOlder() {
    const cursor = next;
    if (!cursor) return;
    loadingMore = true;
    moreError = await guard("load older alerts", async () => {
      const res = await api.GET("/api/projects/{projectId}/alerts", {
        params: { path: { projectId }, query: { limit: PAGE, cursor } },
        ...timeout(),
      });
      if (res.data) {
        history = [...history, ...res.data.history];
        next = res.data.nextCursor ?? null;
      }
      return res.response;
    });
    loadingMore = false;
  }

  function version(ev: AlertEvent): string {
    return ev.version ?? `v${int64(ev.versionSequence)}`;
  }

  $effect(() => {
    void projectId;
    load();
  });
</script>

<header class="surface-head"><h1>Alerts</h1></header>

{#if loading}
  <LoadingState rows={4} />
{:else if error}
  <ErrorState message={`Could not load alerts (${error}).`} onretry={load} />
{:else if data}
  <Panel label="Rules">
    {#if data.rules.length === 0}
      <EmptyState message="No alert rules configured." />
    {:else}
      {#each data.rules as rule (rule.id)}
        <div class="rule">
          <span>{rule.name}</span>
          <span class="pill {rule.enabled ? 'res' : 'muted-pill'}">{rule.enabled ? "Enabled" : "Off"}</span>
        </div>
      {/each}
    {/if}
  </Panel>

  <Panel label="Recent alerts">
    {#if history.length === 0}
      <EmptyState message="No alerts recorded yet." />
    {:else}
      {#each history as ev (ev.id)}
        <a class="event" href={router.projectHref(projectId, issuePath({ id: ev.issueId, shortId: ev.issueShortId }))} use:link data-keep-filters="true">
          <span class="tag">{alertKindLabel(ev.kind)}</span>
          <span class="main">
            <span class="title">{#if issueKey(ev.issueShortId)}<IssueKey id={ev.issueId} shortId={ev.issueShortId} />{" · "}{/if}{ev.title}</span>
            <span class="meta muted small"><span class="mono">{ev.serviceName ?? "unknown service"}</span> · <span class="mono">{version(ev)}</span></span>
            <span class="deliveries">
              {#if ev.deliveries.length === 0}
                <span class="delivery muted" title="No notification channel was enabled when this alert fired.">No channel enabled</span>
              {:else}
                {#each ev.deliveries as d (d.channel)}
                  <span class="delivery {outcomeTone(d.outcome)}" title={deliveryTitle(d)} data-outcome={d.outcome}>{d.channel}: {outcomeLabel(d.outcome)}</span>
                {/each}
              {/if}
            </span>
          </span>
          <span class="muted when" title={new Date(ev.atUtc).toLocaleString()}>{timeAgo(ev.atUtc)}</span>
        </a>
      {/each}
      {#if next}
        <div class="more">
          <button class="btn" onclick={loadOlder} disabled={loadingMore}>{loadingMore ? "Loading..." : "Load older"}</button>
          {#if moreError}<span class="muted small">Could not load older alerts ({moreError}).</span>{/if}
        </div>
      {/if}
    {/if}
  </Panel>
{/if}

<style>
  .surface-head h1 {
    margin: 0;
  }
  .rule {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: var(--gap-2) 0;
    border-top: 1px solid var(--divider);
  }
  .rule:first-child {
    border-top: 0;
  }
  .event {
    display: grid;
    grid-template-columns: 120px minmax(0, 1fr) 90px;
    gap: var(--gap-3);
    align-items: start;
    padding: var(--gap-2) 0;
    border-top: 1px solid var(--divider);
    color: var(--text);
  }
  .event:hover {
    background: var(--surface-hover);
  }
  .main {
    display: flex;
    flex-direction: column;
    gap: 2px;
    min-width: 0;
  }
  .title {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .deliveries {
    display: flex;
    flex-wrap: wrap;
    gap: var(--gap-2);
    font-size: var(--fs-label);
  }
  .delivery.ok {
    color: var(--res-fg);
  }
  .delivery.err {
    color: var(--err);
  }
  .delivery.warn {
    color: var(--warn);
  }
  .delivery.muted {
    color: var(--muted);
  }
  .when {
    text-align: right;
  }
  .small {
    font-size: 12px;
  }
  .more {
    display: flex;
    align-items: center;
    gap: var(--gap-3);
    padding-top: var(--gap-2);
    border-top: 1px solid var(--divider);
  }
</style>
