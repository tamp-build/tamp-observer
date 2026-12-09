<script lang="ts">
  // Where an issue happens (README 7.2 side column): one bar per environment the project knows, scaled to the
  // largest, zero rows kept so "never seen in qa" is visible.
  import type { EnvRow } from "../../issueDetail";

  interface Props {
    rows: EnvRow[];
  }
  let { rows }: Props = $props();
</script>

{#if rows.length === 0}
  <p class="muted small">No environments discovered for this project yet.</p>
{:else}
  <div class="envs">
    {#each rows as r, i (r.id ?? "none")}
      <span class="name" class:muted={r.id === null} title={r.name}>{r.name}</span>
      <div class="track"><div class="fill" class:top={i === 0 && r.count > 0} style="width:{r.pct}%"></div></div>
      <span class="mono count">{r.count.toLocaleString()}</span>
    {/each}
  </div>
{/if}

<style>
  .envs { display: grid; grid-template-columns: minmax(56px, auto) minmax(0, 1fr) 56px; gap: var(--gap-2); align-items: center; }
  .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 140px; }
  .track { height: 6px; background: var(--divider); border-radius: 3px; }
  .fill { height: 6px; background: var(--muted); border-radius: 3px; }
  .fill.top { background: var(--regr-fg); }
  .count { text-align: right; }
  .small { font-size: 12px; }
</style>
