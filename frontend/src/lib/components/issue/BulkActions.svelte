<script lang="ts">
  // The Issues list bulk bar (README 7.1, TOBS-72): Resolve, Assign, Tag area and Mute over the selected issues. Each
  // action is a loop of the per-issue call (every one idempotent), and reports one line: everything landed, or how
  // many did and which failed and why. On any failure the selection is kept, so running the action again retries
  // it. Viewers see every action disabled with the reason; the server refuses them anyway.
  import { api } from "../../api/client";
  import type { components } from "../../api/schema";
  import Icon from "../ui/Icon.svelte";
  import LockedReason from "../access/LockedReason.svelte";
  import {
    EDITOR_REASON,
    areaCreateFailure,
    bulkAssign,
    bulkStatus,
    bulkSummary,
    bulkTag,
    loadAssignees,
    selectionAfter,
    triageGate,
    type BulkOutcome,
  } from "../../triage";

  type Area = components["schemas"]["AreaView"];

  interface Props {
    projectId: string;
    selected: Set<string>;
    canEdit: boolean;
    /** Called once a bulk action finishes, with the selection to keep; the list refreshes from here. */
    onfinished: (next: Set<string>) => void | Promise<void>;
  }
  let { projectId, selected, canEdit, onfinished }: Props = $props();

  let busy = $state(false);
  let menu = $state<"assign" | "tag" | null>(null);
  let people = $state<string[] | null>(null);
  let peopleFailed = $state(false);
  let areas = $state<Area[] | null>(null);
  let newArea = $state("");
  let areaError = $state<string | null>(null);
  let summary = $state<{ text: string; failed: boolean } | null>(null);
  let wrap: HTMLDivElement | undefined = $state();

  const gate = $derived(triageGate(canEdit, { selected: selected.size, busy }));

  async function loadAreas() {
    const { data } = await api.GET("/api/projects/{projectId}/areas", { params: { path: { projectId } } });
    areas = data ?? [];
  }

  async function openMenu(which: "assign" | "tag") {
    menu = menu === which ? null : which;
    areaError = null;
    if (menu === "assign" && people === null) {
      people = await loadAssignees(projectId);
      peopleFailed = people === null;
    }
    if (menu === "tag" && areas === null) await loadAreas();
  }

  async function run(action: string, target: string, work: (ids: string[]) => Promise<BulkOutcome>) {
    if (gate.disabled) return;
    menu = null;
    busy = true;
    summary = null;
    const before = new Set(selected);
    const outcome = await work([...before]);
    summary = { text: bulkSummary(action, outcome, target), failed: outcome.failed.length > 0 };
    busy = false;
    await onfinished(selectionAfter(before, outcome));
  }

  const assign = (email: string | null) =>
    email
      ? run("Assigned", ` to ${email}`, (ids) => bulkAssign(projectId, ids, email))
      : run("Unassigned", "", (ids) => bulkAssign(projectId, ids, null));

  const tag = (area: Area, on: boolean) =>
    on
      ? run("Tagged", ` with ${area.name}`, (ids) => bulkTag(projectId, ids, area.id, true))
      : run(`Removed ${area.name} from`, "", (ids) => bulkTag(projectId, ids, area.id, false));

  const status = (value: string, verb: string) => run(verb, "", (ids) => bulkStatus(projectId, ids, value));

  async function createAndTag(e: SubmitEvent) {
    e.preventDefault();
    if (!newArea.trim() || gate.disabled) return;
    areaError = null;
    const { data, error: problem, response } = await api.POST("/api/projects/{projectId}/areas", {
      params: { path: { projectId } },
      body: { name: newArea },
    });
    if (!data) {
      // A refused name says why (TOBS-160).
      areaError = areaCreateFailure(response.status, problem);
      return;
    }
    newArea = "";
    await loadAreas();
    await tag(data, true);
  }

  function outside(e: MouseEvent) {
    if (menu && wrap && !wrap.contains(e.target as Node)) menu = null;
  }
</script>

<svelte:window onclick={outside} onkeydown={(e) => { if (e.key === "Escape") menu = null; }} />

<div class="bulk" bind:this={wrap}>
  <span class="muted">{selected.size} selected</span>
  <button class="btn" disabled={gate.disabled} title={gate.reason ?? undefined} onclick={() => status("Resolved", "Resolved")}>Resolve</button>

  <div class="menu">
    <button class="btn" disabled={gate.disabled} title={gate.reason ?? undefined} aria-haspopup="listbox" aria-expanded={menu === "assign"} onclick={() => openMenu("assign")}>
      Assign<Icon name="chevron-down" size={12} />
    </button>
    {#if menu === "assign"}
      <div class="panel pop" role="listbox" aria-label="Assign selected issues to">
        {#if people === null && !peopleFailed}
          <p class="muted note">Loading…</p>
        {:else if peopleFailed}
          <p class="err note">Could not load the people to assign.</p>
        {:else}
          <button class="item" role="option" aria-selected="false" onclick={() => assign(null)}><span class="muted">Unassigned</span></button>
          {#each people ?? [] as p (p)}
            <button class="item mono" role="option" aria-selected="false" onclick={() => assign(p)}>{p}</button>
          {/each}
          {#if people && people.length === 0}<p class="muted note">No admitted users to assign.</p>{/if}
        {/if}
      </div>
    {/if}
  </div>

  <div class="menu">
    <button class="btn" disabled={gate.disabled} title={gate.reason ?? undefined} aria-haspopup="true" aria-expanded={menu === "tag"} onclick={() => openMenu("tag")}>
      Tag area<Icon name="chevron-down" size={12} />
    </button>
    {#if menu === "tag"}
      <div class="panel pop" aria-label="Tag selected issues">
        {#if areas === null}
          <p class="muted note">Loading…</p>
        {:else}
          {#each areas as a (a.id)}
            <div class="item row">
              <span class="mono">{a.name}</span>
              <span class="pair">
                <button class="btn mini" onclick={() => tag(a, true)} aria-label={`Tag ${a.name}`}>Add</button>
                <button class="btn mini" onclick={() => tag(a, false)} aria-label={`Remove ${a.name}`}>Remove</button>
              </span>
            </div>
          {/each}
          {#if areas.length === 0}<p class="muted note">No areas yet. Add the first one below.</p>{/if}
        {/if}
        <form class="add" onsubmit={createAndTag}>
          <input
            class="mono"
            name="name"
            placeholder="new area, e.g. billing"
            maxlength="64"
            bind:value={newArea}
            aria-label="New area name"
            aria-invalid={areaError ? "true" : undefined}
            aria-describedby={areaError ? "err-bulk-area-name" : undefined}
          />
          <button class="btn" type="submit" disabled={!newArea.trim()}>Add</button>
        </form>
        {#if areaError}<p class="err note" id="err-bulk-area-name" data-field-error="name">{areaError}</p>{/if}
      </div>
    {/if}
  </div>

  <button class="btn" disabled={gate.disabled} title={gate.reason ?? undefined} onclick={() => status("Ignored", "Muted")}>Mute</button>

  {#if !canEdit}
    <LockedReason reason={EDITOR_REASON} />
  {:else if busy}
    <span class="muted" role="status">Working…</span>
  {:else if summary}
    <span class="summary" class:err={summary.failed} role={summary.failed ? "alert" : "status"}>{summary.text}</span>
  {/if}
</div>

<style>
  .bulk { display: flex; flex-wrap: wrap; align-items: center; gap: var(--gap-2); }
  .menu { position: relative; }
  .pop { position: absolute; left: 0; top: calc(100% + 6px); min-width: 260px; max-height: 360px; overflow-y: auto; padding: var(--gap-1); display: flex; flex-direction: column; gap: 1px; z-index: 20; }
  .item { display: flex; align-items: center; justify-content: space-between; gap: var(--gap-3); padding: var(--gap-2) var(--gap-3); border: 0; border-radius: var(--r-ctl); background: none; color: var(--text-nav); font: inherit; text-align: left; cursor: pointer; }
  .item:hover { background: var(--surface-hover); color: var(--text); }
  .item.row { cursor: default; }
  .pair { display: flex; gap: var(--gap-1); }
  .btn.mini { min-height: 24px; padding: 0 var(--gap-2); font-size: 12px; }
  .add { display: flex; gap: var(--gap-2); padding: var(--gap-2); border-top: 1px solid var(--divider); margin-top: var(--gap-1); }
  .add input { flex: 1; min-width: 0; height: var(--ctl-h); padding: 0 var(--gap-2); background: var(--bg-sunken); border: 1px solid var(--border-ctl); border-radius: var(--r-ctl); color: var(--text); }
  .note { margin: 0; padding: var(--gap-2) var(--gap-3); font-size: 12px; }
  .summary { font-size: 12px; color: var(--text-2); }
  .err { color: var(--err); }
</style>
