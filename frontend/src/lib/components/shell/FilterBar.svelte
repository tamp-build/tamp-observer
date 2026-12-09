<script lang="ts">
  // Per-surface filter bar (README section 4): environment segmented control, time window, version. Global
  // state in the filters store, round-tripped through the URL query string. The environments and versions offered
  // are the project's discovered ones (TOBS-141), never a fixed list: "All" plus each environment the project has
  // reported, and every service version newest first. A selection the project does not list (an old link, another
  // project's id) is dropped once the lists load, so it is never sent to be refused.
  import { filters, WINDOWS, type TimeWindow } from "../../stores/filters.svelte";
  import { entities } from "../../stores/entities.svelte";
  import { services } from "../../stores/services.svelte";
  import { isStale, versionLabel } from "../../scope";

  interface Props {
    projectId: string;
    /** False on surfaces the time window does not apply to (the session list). */
    showWindow?: boolean;
  }
  let { projectId, showWindow = true }: Props = $props();

  const envs = $derived(entities.environments(projectId));
  const versions = $derived(entities.versions(projectId));
  const loaded = $derived(entities.loaded(projectId));

  $effect(() => {
    void entities.loadFor(projectId);
    void services.loadFor(projectId);
  });

  $effect(() => {
    if (!loaded) return;
    if (isStale(filters.env, envs)) filters.setEnv(null);
    if (isStale(filters.version, versions)) filters.setVersion(null);
  });

  function pickVersion(e: Event) {
    const v = (e.currentTarget as HTMLSelectElement).value;
    filters.setVersion(v || null);
  }
</script>

<div class="filter-bar">
  <div class="seg" role="group" aria-label="Environment">
    <button class:on={filters.env === null} aria-pressed={filters.env === null} onclick={() => filters.setEnv(null)}>All</button>
    {#each envs as env (env.id)}
      <button class:on={filters.env === env.id} aria-pressed={filters.env === env.id} data-env={env.id} onclick={() => filters.setEnv(env.id)}>{env.name}</button>
    {/each}
  </div>

  {#if showWindow}
    <div class="seg" role="group" aria-label="Time window">
      {#each WINDOWS as w (w)}
        <button class:on={filters.window === w} onclick={() => filters.setWindow(w as TimeWindow)}>{w}</button>
      {/each}
    </div>
  {/if}

  <select class="field version" aria-label="Version filter" value={filters.version ?? ""} onchange={pickVersion} disabled={versions.length === 0}>
    <option value="">All versions</option>
    {#each versions as v (v.id)}
      <option value={v.id}>{versionLabel(v, services.name(projectId, v.serviceId))}</option>
    {/each}
  </select>
</div>

<style>
  .filter-bar {
    display: flex;
    flex-wrap: wrap;
    gap: var(--gap-2);
    align-items: center;
  }
  .version {
    width: 160px;
  }

  /* Mobile triage (README 7.7, TOBS-31): the environment segmented control leads, full width with 44px
     targets; the window stays one tap away and the version picker yields to the issue query. */
  @media (max-width: 640px) {
    .filter-bar {
      width: 100%;
    }
    .seg {
      display: grid;
      grid-auto-flow: column;
      grid-auto-columns: 1fr;
      width: 100%;
    }
    .seg button {
      min-height: 44px;
    }
    .version {
      display: none;
    }
  }
</style>
