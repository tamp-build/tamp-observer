<script lang="ts">
  // One small-multiple line for the Storage & health history (TOBS-33). A single series on its own scale (never
  // combined or dual-axis), an optional dashed threshold, gaps where the API has no samples (null), and a
  // crosshair + tooltip on hover. Inline SVG, no chart library, so it stays offline-safe.
  import { bucketAt, bucketStartMs, chartMax, hasValues, latest, num, segments, thresholdY } from "../../health";

  interface Props {
    label: string;
    values: (number | string | null)[];
    startUnixNano: number | string;
    bucketSeconds: number | string;
    format: (v: number | string | null | undefined) => string;
    threshold?: number | null;
    thresholdLabel?: string;
    color?: string;
    empty?: string;
  }
  let {
    label,
    values,
    startUnixNano,
    bucketSeconds,
    format,
    threshold = null,
    thresholdLabel = "",
    color = "var(--accent)",
    empty = "No samples in this window",
  }: Props = $props();

  const W = 300;
  const H = 64;
  const PAD = 3;

  const max = $derived(chartMax(values, threshold));
  const lines = $derived(segments(values, W, H, max, PAD));
  const ty = $derived(threshold != null ? thresholdY(threshold, H, max, PAD) : null);
  const current = $derived(latest(values));
  const any = $derived(hasValues(values));

  let hover = $state<number | null>(null);
  let hoverX = $state(0);

  function move(e: PointerEvent) {
    const el = e.currentTarget as SVGSVGElement;
    const rect = el.getBoundingClientRect();
    if (rect.width <= 0) return;
    const x = ((e.clientX - rect.left) / rect.width) * W;
    hover = bucketAt(x, W, values.length, PAD);
    hoverX = values.length > 1 ? PAD + hover * ((W - PAD * 2) / (values.length - 1)) : PAD;
  }
  function leave() {
    hover = null;
  }
  function at(i: number): string {
    return new Date(bucketStartMs(startUnixNano, bucketSeconds, i)).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
  }
</script>

<figure class="chart">
  <figcaption>
    <span class="name">{label}</span>
    <span class="now mono">{current != null ? format(current) : "n/a"}</span>
  </figcaption>
  <div class="plot">
    <svg viewBox="0 0 {W} {H}" preserveAspectRatio="none" role="img" aria-label={`${label}, latest ${current != null ? format(current) : "not collected"}`} onpointermove={move} onpointerleave={leave}>
      <line x1={PAD} y1={H - PAD} x2={W - PAD} y2={H - PAD} class="base" vector-effect="non-scaling-stroke" />
      {#if ty != null}
        <line x1={PAD} y1={ty} x2={W - PAD} y2={ty} class="thr" vector-effect="non-scaling-stroke" />
      {/if}
      {#each lines as pts, i (i)}
        {#if pts.includes(" ")}
          <polyline points={pts} fill="none" stroke={color} stroke-width="2" stroke-linejoin="round" stroke-linecap="round" vector-effect="non-scaling-stroke" />
        {:else}
          {@const [x, y] = pts.split(",")}
          <line x1={x} y1={y} x2={x} y2={y} stroke={color} stroke-width="4" stroke-linecap="round" vector-effect="non-scaling-stroke" />
        {/if}
      {/each}
      {#if hover != null}
        <line x1={hoverX} y1={PAD} x2={hoverX} y2={H - PAD} class="cross" vector-effect="non-scaling-stroke" />
      {/if}
    </svg>
    {#if hover != null}
      <div class="tip" style="left:{(hoverX / W) * 100}%">
        <span class="muted">{at(hover)}</span>
        <span class="mono">{num(values[hover]) != null ? format(values[hover]) : "no samples"}</span>
      </div>
    {/if}
    {#if !any}
      <span class="empty muted">{empty}</span>
    {/if}
  </div>
  <div class="axis muted">
    <span>{values.length ? at(0) : ""}</span>
    {#if threshold != null}<span class="thr-label"><i class="swatch"></i>{thresholdLabel}</span>{/if}
    <span>{values.length ? at(values.length - 1) : ""}</span>
  </div>
</figure>

<style>
  .chart { margin: 0; display: flex; flex-direction: column; gap: 4px; min-width: 0; }
  figcaption { display: flex; justify-content: space-between; gap: var(--gap-2); align-items: baseline; font-size: var(--fs-label); }
  .name { color: var(--text-2); }
  .now { color: var(--text); }
  .plot { position: relative; }
  svg { display: block; width: 100%; height: 64px; cursor: crosshair; }
  .base { stroke: var(--divider); stroke-width: 1; }
  .thr { stroke: var(--warn); stroke-width: 1; stroke-dasharray: 4 3; }
  .cross { stroke: var(--muted); stroke-width: 1; }
  .tip { position: absolute; top: -6px; transform: translate(-50%, -100%); display: flex; flex-direction: column; gap: 1px; padding: 4px 8px; background: var(--surface-2); border: 1px solid var(--border); border-radius: 6px; font-size: 11px; white-space: nowrap; pointer-events: none; z-index: 2; }
  .empty { position: absolute; inset: 0; display: flex; align-items: center; justify-content: center; font-size: 11px; pointer-events: none; }
  .axis { display: flex; justify-content: space-between; font-size: 11px; }
  .thr-label { color: var(--text-2); }
  .swatch { display: inline-block; width: 14px; margin-right: 4px; vertical-align: middle; border-top: 1px dashed var(--warn); }
</style>
