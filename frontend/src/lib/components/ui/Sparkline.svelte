<script lang="ts">
  // A tiny inline-SVG sparkline from a dense bucket array (TOBS-25). Offline-safe, no chart lib. Scales to its
  // own min/max; renders a flat baseline when there is no variation or no data. A null bucket is a gap in the line,
  // not a 0 (TOBS-155): a run of one bucket between gaps is drawn as a dot. The geometry is sparkLayout.
  import { sparkLayout, type SparkValue } from "../../sparkline";

  interface Props {
    values: readonly SparkValue[];
    color?: string;
    width?: number;
    height?: number;
    fill?: boolean;
  }
  let { values, color = "var(--accent)", width = 120, height = 28, fill = false }: Props = $props();

  const pad = 2;
  const layout = $derived(sparkLayout(values, width, height, pad));
</script>

<svg {width} {height} viewBox="0 0 {width} {height}" preserveAspectRatio="none" aria-hidden="true">
  {#if layout.hasData}
    {#each layout.lines as line, i (i)}
      {#if fill}
        <polygon points="{line.x0.toFixed(1)},{height - pad} {line.points} {line.x1.toFixed(1)},{height - pad}" fill={color} opacity="0.12" />
      {/if}
      <polyline points={line.points} fill="none" stroke={color} stroke-width="1.5" stroke-linejoin="round" stroke-linecap="round" vector-effect="non-scaling-stroke" />
    {/each}
    {#each layout.dots as dot, i (i)}
      <circle cx={dot.x.toFixed(1)} cy={dot.y.toFixed(1)} r="1.5" fill={color} />
    {/each}
  {:else}
    <line x1={pad} y1={height - pad * 2} x2={width - pad} y2={height - pad * 2} stroke="var(--divider)" stroke-width="1.5" />
  {/if}
</svg>
