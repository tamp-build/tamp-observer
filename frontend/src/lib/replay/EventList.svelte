<script lang="ts">
  // The replay event list (README 7.4, TOBS-30): filter chips with counts, rows that follow the playhead (current
  // row highlighted, future rows dimmed), click a row to seek. Network and server rows link to their trace, server
  // rows to their issue. The row logic lives in events.ts; this is presentation only.
  import { router, link } from "../router.svelte";
  import { currentRowIndex, filterCounts, filterRows, fmtOffset, traceLink, type EventRow, type Filter } from "./events";

  interface Props {
    projectId: string;
    rows: EventRow[];
    currentMs: number;
    onseek: (ms: number) => void;
  }
  let { projectId, rows, currentMs, onseek }: Props = $props();

  const FILTERS: { id: Filter; label: string }[] = [
    { id: "all", label: "All" },
    { id: "console", label: "Console" },
    { id: "network", label: "Network" },
    { id: "errors", label: "Errors" },
  ];

  let filter = $state<Filter>("all");
  let listEl = $state<HTMLOListElement>();

  const counts = $derived(filterCounts(rows));
  const shown = $derived(filterRows(rows, filter));
  const currentIdx = $derived(currentRowIndex(shown, currentMs));

  // Keep the current row in view as the playhead moves, scrolling only the list (never the page).
  $effect(() => {
    const idx = currentIdx;
    const list = listEl;
    if (!list || idx < 0) return;
    const el = list.children[idx] as HTMLElement | undefined;
    if (!el) return;
    const top = el.offsetTop;
    if (top < list.scrollTop || top + el.offsetHeight > list.scrollTop + list.clientHeight) {
      list.scrollTop = Math.max(0, top - list.clientHeight / 3);
    }
  });
</script>

<aside class="panel events" aria-label="Session events">
  <div class="chips" role="group" aria-label="Filter events">
    {#each FILTERS as f (f.id)}
      <button class="chip" class:on={filter === f.id} aria-pressed={filter === f.id} onclick={() => (filter = f.id)}>
        {f.label}{#if f.id !== "all"} <span class="n">{counts[f.id]}</span>{/if}
      </button>
    {/each}
  </div>
  <p class="hint muted">Follows the playhead. Click a row to seek.</p>

  {#if shown.length === 0}
    <p class="empty muted">
      {#if rows.length === 0}
        No navigation, clicks, console or network events were captured for this session.
      {:else}
        No {filter} events in this session.
      {/if}
    </p>
  {:else}
    <ol class="list" bind:this={listEl}>
      {#each shown as r, i (i)}
        <li class="ev tone-{r.tone}" class:current={i === currentIdx} class:future={r.atMs > currentMs} class:server={r.kind === "server"}>
          <button class="seek" onclick={() => onseek(r.atMs)} title="Seek to {fmtOffset(r.atMs)}">
            <span class="t mono muted">{fmtOffset(r.atMs)}</span>
            <span class="k mono">{r.label}</span>
            <span class="m mono">{r.text}</span>
          </button>
          {#if r.issuePath || traceLink(r.traceId)}
            <span class="links mono">
              {#if r.issuePath}<a href={router.projectHref(projectId, r.issuePath)} use:link data-keep-filters="true">{r.issueKey ?? "issue"}</a>{/if}
              {#if traceLink(r.traceId)}{@const t = traceLink(r.traceId)!}<a href={router.projectHref(projectId, t.path)} use:link data-keep-filters="true">trace {t.id.slice(0, 8)}</a>{/if}
            </span>
          {/if}
        </li>
      {/each}
    </ol>
  {/if}
</aside>

<style>
  .events { display: flex; flex-direction: column; min-width: 0; min-height: 0; overflow: hidden; }
  .chips { display: flex; flex-wrap: wrap; gap: 6px; padding: var(--gap-3); }
  .chip {
    min-height: 30px;
    padding: 0 10px;
    border: 1px solid var(--border-ctl);
    border-radius: var(--r-pill);
    background: var(--surface-2);
    color: var(--text-nav);
    cursor: pointer;
  }
  .chip.on { background: var(--surface-sel); color: var(--text); border-color: var(--accent); }
  .chip .n { color: var(--muted); margin-left: 2px; }
  .hint { margin: 0; padding: 0 var(--gap-3) var(--gap-2); font-size: 12px; }
  .empty { margin: 0; padding: var(--gap-3); font-size: 12px; }
  .list { list-style: none; margin: 0; padding: 0; overflow-y: auto; position: relative; flex: 1 1 auto; max-height: 640px; }
  .ev { border-top: 1px solid var(--divider); }
  .ev.current { background: var(--surface-sel); }
  .ev.server { background: var(--regr-wash); }
  .ev.current.server { background: var(--surface-sel); }
  .ev.future { opacity: 0.6; }
  .seek {
    display: grid;
    grid-template-columns: 64px 76px minmax(0, 1fr);
    gap: var(--gap-2);
    width: 100%;
    padding: 8px var(--gap-3);
    border: 0;
    background: transparent;
    color: inherit;
    text-align: left;
    cursor: pointer;
    font: inherit;
  }
  .seek:hover { background: var(--surface-hover); }
  .m { color: var(--text); min-width: 0; overflow-wrap: anywhere; }
  .links { display: flex; gap: var(--gap-2); padding: 0 var(--gap-3) 8px calc(64px + 76px + 2 * var(--gap-2) + var(--gap-3)); }
  .tone-nav .k { color: var(--muted); }
  .tone-click .k { color: var(--accent); }
  .tone-info .k { color: var(--text-2); }
  .tone-warn .k { color: var(--warn); }
  .tone-error .k { color: var(--err); }
  .tone-ok .k { color: var(--res-fg); }
  .tone-server .k { color: var(--regr-fg); }
</style>
