<script lang="ts">
  // Marks a panel the filter bar's environment or version cannot narrow (TOBS-141): its reads come from the rollup,
  // which has no environment or version dimension, so it says it covers every environment rather than appear scoped.
  // Shows nothing while no environment or version is selected.
  import { filters } from "../../stores/filters.svelte";
  import { UNSCOPED_LABEL, UNSCOPED_TITLE } from "../../scope";
</script>

{#if filters.scoped}
  <span class="unscoped" data-unscoped title={UNSCOPED_TITLE}>{UNSCOPED_LABEL}</span>
{/if}

<style>
  .unscoped {
    display: inline-block;
    padding: 1px 6px;
    border: 1px dashed var(--border);
    border-radius: 4px;
    color: var(--muted, inherit);
    font-size: 11px;
    white-space: nowrap;
  }
</style>
