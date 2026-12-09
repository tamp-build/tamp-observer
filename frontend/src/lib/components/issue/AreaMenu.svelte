<script lang="ts">
  // Tag an issue with Areas (README 7.2 action, ADR 0007): toggle tags from the project's managed vocabulary, or add
  // a new name to it. Editor+ only.
  import { api } from "../../api/client";
  import type { components } from "../../api/schema";
  import { areaCreateFailure } from "../../triage";
  import Icon from "../ui/Icon.svelte";

  type Triage = components["schemas"]["IssueTriageView"];
  type Area = components["schemas"]["AreaView"];

  interface Props {
    projectId: string;
    issueId: string;
    triage: Triage | null;
    canEdit: boolean;
    onchange: (t: Triage) => void;
  }
  let { projectId, issueId, triage, canEdit, onchange }: Props = $props();

  let open = $state(false);
  let busy = $state(false);
  let error = $state<string | null>(null);
  // Why the API refused the name being added, shown beside the input.
  let nameError = $state<string | null>(null);
  let areas = $state<Area[] | null>(null);
  let newName = $state("");
  let wrap: HTMLDivElement | undefined = $state();

  const tagged = $derived(new Set((triage?.areas ?? []).map((a) => a.id)));

  async function loadAreas() {
    const { data } = await api.GET("/api/projects/{projectId}/areas", { params: { path: { projectId } } });
    areas = data ?? [];
  }

  async function toggle() {
    open = !open;
    error = null;
    nameError = null;
    if (open && areas === null) await loadAreas();
  }

  async function setTag(areaId: string, on: boolean) {
    busy = true;
    error = null;
    const params = { params: { path: { projectId, issueId, areaId } } };
    const { data, response } = on
      ? await api.PUT("/api/projects/{projectId}/issues/{issueId}/areas/{areaId}", params)
      : await api.DELETE("/api/projects/{projectId}/issues/{issueId}/areas/{areaId}", params);
    busy = false;
    if (data) onchange(data);
    else error = `Could not update the tag (${response.status}).`;
  }

  async function create(e: SubmitEvent) {
    e.preventDefault();
    if (!newName.trim()) return;
    busy = true;
    error = null;
    nameError = null;
    const { data, error: problem, response } = await api.POST("/api/projects/{projectId}/areas", {
      params: { path: { projectId } },
      body: { name: newName },
    });
    busy = false;
    if (!data) {
      // A refused name is a validation problem keyed `name` (TOBS-160); its message is shown beside the input.
      nameError = areaCreateFailure(response.status, problem);
      return;
    }
    newName = "";
    await loadAreas();
    if (!tagged.has(data.id)) await setTag(data.id, true);
  }

  function outside(e: MouseEvent) {
    if (open && wrap && !wrap.contains(e.target as Node)) open = false;
  }
</script>

<svelte:window onclick={outside} />

<div class="wrap" bind:this={wrap}>
  <button class="btn" disabled={!canEdit} onclick={toggle} aria-haspopup="true" aria-expanded={open}>
    Tag area<Icon name="chevron-down" size={12} />
  </button>
  {#if open}
    <div class="panel pop">
      {#if areas === null}
        <p class="muted note">Loading…</p>
      {:else}
        {#each areas as a (a.id)}
          <label class="item">
            <input type="checkbox" checked={tagged.has(a.id)} disabled={busy} onchange={(e) => setTag(a.id, e.currentTarget.checked)} />
            <span class="mono">{a.name}</span>
          </label>
        {/each}
        {#if areas.length === 0}<p class="muted note">No areas yet. Add the first one below.</p>{/if}
      {/if}
      <form class="add" onsubmit={create}>
        <input
          class="mono"
          name="name"
          placeholder="new area, e.g. billing"
          maxlength="64"
          bind:value={newName}
          disabled={busy}
          aria-label="New area name"
          aria-invalid={nameError ? "true" : undefined}
          aria-describedby={nameError ? "err-area-name" : undefined}
        />
        <button class="btn" type="submit" disabled={busy || !newName.trim()}>Add</button>
      </form>
      {#if nameError}<p class="err note" id="err-area-name" data-field-error="name">{nameError}</p>{/if}
      {#if error}<p class="err note">{error}</p>{/if}
    </div>
  {/if}
</div>

<style>
  .wrap { position: relative; }
  .pop { position: absolute; right: 0; top: calc(100% + 6px); min-width: 240px; max-height: 360px; overflow-y: auto; padding: var(--gap-1); display: flex; flex-direction: column; gap: 1px; z-index: 20; }
  .item { display: flex; align-items: center; gap: var(--gap-2); padding: var(--gap-2) var(--gap-3); border-radius: var(--r-ctl); color: var(--text-nav); cursor: pointer; }
  .item:hover { background: var(--surface-hover); color: var(--text); }
  .add { display: flex; gap: var(--gap-2); padding: var(--gap-2); border-top: 1px solid var(--divider); margin-top: var(--gap-1); }
  .add input[aria-invalid="true"] { border-color: var(--err); }
  .add input { flex: 1; min-width: 0; height: var(--ctl-h); padding: 0 var(--gap-2); background: var(--bg-sunken); border: 1px solid var(--border-ctl); border-radius: var(--r-ctl); color: var(--text); }
  .note { margin: 0; padding: var(--gap-2) var(--gap-3); font-size: 12px; }
  .err { color: var(--err); }
</style>
