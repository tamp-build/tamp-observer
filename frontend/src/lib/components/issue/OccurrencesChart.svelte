<script lang="ts">
  // Occurrences over the window (README 7.2): one bar per bucket, a dashed deploy marker labelled with the version
  // and when it was first seen, and the bars after it tinted so a deploy-driven spike reads at a glance.
  import type { DeployMarker } from "../../issueDetail";

  interface Props {
    buckets: number[];
    marker: DeployMarker | null;
    total: number;
  }
  let { buckets, marker, total }: Props = $props();

  const max = $derived(Math.max(1, ...buckets));
  const markerTime = $derived(
    marker ? new Date(marker.atMs).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }) : "",
  );
</script>

{#if buckets.some((b) => b > 0)}
  <div class="chart">
    <div class="bars">
      {#each buckets as b, i (i)}
        <span class="barcol" title={`${b.toLocaleString()} occurrence${b === 1 ? "" : "s"}`}>
          <span class="barfill" class:post={marker !== null && i >= marker.firstPostBucket} style="height:{Math.max(2, (b / max) * 100)}%"></span>
        </span>
      {/each}
    </div>
    {#if marker}
      <div class="deploy" style="left:{marker.fraction * 100}%" aria-hidden="true"></div>
      <span class="deploy-label mono" class:flip={marker.fraction > 0.7} style="left:{marker.fraction * 100}%">
        {marker.version} first seen {markerTime}
      </span>
    {/if}
  </div>
  <div class="axis mono muted"><span>window start</span><span>{total.toLocaleString()} total</span><span>now</span></div>
{:else}
  <p class="muted small">No occurrences in this window.</p>
{/if}

<style>
  .chart { position: relative; padding-top: 16px; }
  .bars { display: flex; align-items: flex-end; gap: 3px; height: 90px; }
  .barcol { flex: 1; display: flex; align-items: flex-end; height: 100%; }
  .barfill { width: 100%; background: var(--unres-fg); border-radius: 2px 2px 0 0; }
  .barfill.post { background: var(--regr-fg); }
  .deploy { position: absolute; top: 0; bottom: 0; border-left: 1px dashed var(--regr-fg); }
  .deploy-label { position: absolute; top: 0; margin-left: 6px; color: var(--regr-fg); font-size: 11px; white-space: nowrap; }
  .deploy-label.flip { transform: translateX(-100%); margin-left: -6px; }
  .axis { display: flex; justify-content: space-between; margin-top: 6px; font-size: 11px; }
  .small { font-size: 12px; }
</style>
