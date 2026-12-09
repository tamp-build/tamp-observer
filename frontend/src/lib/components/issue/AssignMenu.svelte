<script lang="ts">
  // Assign an issue (README 7.2 action): a picker over the admitted identities, never free text. Editor+ only;
  // the backend refuses anyone else, so a viewer just sees the button disabled.
  import { api } from "../../api/client";
  import type { components } from "../../api/schema";
  import { assignFailure } from "../../triage";
  import Icon from "../ui/Icon.svelte";

  type Triage = components["schemas"]["IssueTriageView"];

  interface Props {
    projectId: string;
    issueId: string;
    triage: Triage | null;
    canEdit: boolean;
    /** Button text; defaults to "Assign". */
    label?: string;
    compact?: boolean;
    onchange: (t: Triage) => void;
  }
  let { projectId, issueId, triage, canEdit, label = "Assign", compact = false, onchange }: Props = $props();

  let open = $state(false);
  let busy = $state(false);
  let error = $state<string | null>(null);
  let people = $state<string[] | null>(null);
  let wrap: HTMLDivElement | undefined = $state();

  async function toggle() {
    open = !open;
    error = null;
    if (open && people === null) {
      const { data } = await api.GET("/api/projects/{projectId}/assignees", { params: { path: { projectId } } });
      people = (data ?? []).map((p) => p.email);
    }
  }

  async function assign(email: string | null) {
    busy = true;
    error = null;
    const { data, error: problem, response } = await api.PUT("/api/projects/{projectId}/issues/{issueId}/assignee", {
      params: { path: { projectId, issueId } },
      body: { email },
    });
    busy = false;
    if (data) {
      onchange(data);
      open = false;
    } else {
      // A refused assignee is a validation problem keyed `email` (TOBS-160): say why, not just the status.
      error = assignFailure(response.status, problem);
    }
  }

  function outside(e: MouseEvent) {
    if (open && wrap && !wrap.contains(e.target as Node)) open = false;
  }
</script>

<svelte:window onclick={outside} />

<div class="wrap" bind:this={wrap}>
  <button class="btn" class:compact disabled={!canEdit || busy} onclick={toggle} aria-haspopup="listbox" aria-expanded={open}>
    {label}<Icon name="chevron-down" size={12} />
  </button>
  {#if open}
    <div class="panel pop" class:start={compact} role="listbox" aria-label="Assignee">
      {#if people === null}
        <p class="muted note">Loading…</p>
      {:else}
        <button class="item" class:on={!triage?.assigneeEmail} onclick={() => assign(null)} role="option" aria-selected={!triage?.assigneeEmail}>
          <span class="muted">Unassigned</span>
        </button>
        {#each people as p (p)}
          <button class="item" class:on={triage?.assigneeEmail === p} onclick={() => assign(p)} role="option" aria-selected={triage?.assigneeEmail === p}>
            <span class="mono">{p}</span>
            {#if triage?.assigneeEmail === p}<Icon name="check" size={12} />{/if}
          </button>
        {/each}
        {#if people.length === 0}<p class="muted note">No admitted users to assign.</p>{/if}
      {/if}
      {#if error}<p class="err note" role="alert">{error}</p>{/if}
    </div>
  {/if}
</div>

<style>
  .wrap { position: relative; }
  .btn.compact { min-height: 28px; }
  .pop { position: absolute; right: 0; top: calc(100% + 6px); min-width: 240px; max-height: 320px; overflow-y: auto; padding: var(--gap-1); display: flex; flex-direction: column; gap: 1px; z-index: 20; }
  .pop.start { right: auto; left: 0; }
  .item { display: flex; align-items: center; justify-content: space-between; gap: var(--gap-3); padding: var(--gap-2) var(--gap-3); border: 0; border-radius: var(--r-ctl); background: none; color: var(--text-nav); font: inherit; cursor: pointer; text-align: left; }
  .item:hover { background: var(--surface-hover); color: var(--text); }
  .item.on { background: var(--surface-sel); color: var(--text); }
  .note { margin: 0; padding: var(--gap-2) var(--gap-3); font-size: 12px; }
  .err { color: var(--err); }
</style>
