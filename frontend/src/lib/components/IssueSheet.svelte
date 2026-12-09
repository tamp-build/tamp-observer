<script lang="ts">
  // Mobile card detail view (README 7.7, TOBS-31): tapping an issue card at phone width opens this bottom sheet
  // instead of the full desktop issue page. It carries what triage needs (status, type, message, service,
  // counts, versions, assignee) and the triage actions: Resolve / Reopen, Mute and Assign (TOBS-72). Viewers see the
  // actions disabled with the reason. Assign picks from the admitted identities in a list inside the sheet (a
  // dropdown would be clipped by the sheet's scroll). Replay and the full walk are one tap away.
  import { api } from "../api/client";
  import type { components } from "../api/schema";
  import { router, link } from "../router.svelte";
  import { services } from "../stores/services.svelte";
  import StatusPill from "./ui/StatusPill.svelte";
  import Icon from "./ui/Icon.svelte";
  import LockedReason from "./access/LockedReason.svelte";
  import { issueStatusLabel, int64, timeAgo } from "../format";
  import { issuePath } from "../issueKey";
  import IssueKey from "./issue/IssueKey.svelte";
  import { EDITOR_REASON, assignIssue, assigneeLabel, loadAssignees, setIssueStatus, triageGate, type Triage } from "../triage";

  type Issue = components["schemas"]["Issue"];

  interface Props {
    projectId: string;
    issue: Issue;
    sessions: number | null;
    canEdit: boolean;
    onclose: () => void;
    /** Called after a status change or assignment lands, so the list can refresh. */
    onchanged: () => void;
  }
  let { projectId, issue, sessions, canEdit, onclose, onchanged }: Props = $props();

  let busy = $state(false);
  let failed = $state<string | null>(null);
  let triage = $state<Triage | null>(null);
  let picking = $state(false);
  let people = $state<string[] | null>(null);
  const label = $derived(issueStatusLabel(issue.status));
  const open = $derived(label === "Unresolved" || label === "Regressed");
  const gate = $derived(triageGate(canEdit, { busy }));

  // The current assignee, read whenever the sheet opens on an issue. A failed read leaves it unknown (a dash).
  $effect(() => {
    const id = issue.id;
    triage = null;
    picking = false;
    if (!id) return;
    api.GET("/api/projects/{projectId}/issues/{issueId}/triage", { params: { path: { projectId, issueId: id } } })
      .then(({ data }) => { if (issue.id === id) triage = data ?? null; });
  });

  async function setStatus(status: string) {
    if (!issue.id || gate.disabled) return;
    busy = true;
    failed = null;
    const r = await setIssueStatus(projectId, issue.id, status);
    busy = false;
    if (r.ok) {
      onchanged();
      onclose();
    } else {
      failed = `Could not update the issue (${r.reason}).`;
    }
  }

  async function togglePicker() {
    if (gate.disabled) return;
    picking = !picking;
    failed = null;
    if (picking && people === null) {
      people = await loadAssignees(projectId);
      if (people === null) failed = "Could not load the people to assign.";
    }
  }

  async function assign(email: string | null) {
    if (!issue.id || gate.disabled) return;
    busy = true;
    failed = null;
    const r = await assignIssue(projectId, issue.id, email);
    busy = false;
    if (r.ok) {
      triage = r.triage;
      picking = false;
      onchanged();
    } else {
      failed = `Could not assign the issue (${r.reason}).`;
    }
  }
</script>

<svelte:window onkeydown={(e) => { if (e.key === "Escape") onclose(); }} />

<div class="scrim" role="presentation" onclick={onclose}></div>
<div class="sheet panel" role="dialog" aria-modal="true" aria-labelledby="sheet-title">
  <div class="grip" aria-hidden="true"></div>
  <div class="row">
    <StatusPill status={label} />
    <IssueKey id={issue.id} shortId={issue.shortId} class="muted small" />
    <span class="muted small">{timeAgo(issue.lastSeenAtUtc)}</span>
  </div>
  <h2 id="sheet-title" class="type">{issue.errorType ?? "Error"}</h2>
  <p class="msg">{issue.title}</p>
  <dl class="facts">
    <div><dt>Service</dt><dd class="mono">{services.name(projectId, issue.serviceId)}</dd></div>
    <div><dt>Events</dt><dd class="mono">{int64(issue.count).toLocaleString()}</dd></div>
    <div><dt>Sessions</dt><dd class="mono">{sessions ?? "-"}</dd></div>
    <div><dt>First seen</dt><dd>{timeAgo(issue.firstSeenAtUtc)}</dd></div>
    <div><dt>Versions</dt><dd class="mono">{int64(issue.firstSeenVersionSequence)} → {int64(issue.lastSeenVersionSequence)}</dd></div>
    <div><dt>Assignee</dt><dd class="mono">{triage ? assigneeLabel(triage.assigneeEmail) : "-"}</dd></div>
  </dl>

  <div class="actions">
    {#if open}
      <button class="btn pri" disabled={gate.disabled} onclick={() => setStatus("Resolved")}>Resolve</button>
    {:else}
      <button class="btn" disabled={gate.disabled} onclick={() => setStatus("Unresolved")}>Reopen</button>
    {/if}
    {#if label !== "Muted"}<button class="btn" disabled={gate.disabled} onclick={() => setStatus("Ignored")}>Mute</button>{/if}
    <button class="btn" disabled={gate.disabled} aria-expanded={picking} aria-controls="sheet-assignees" onclick={togglePicker}>
      Assign<Icon name="chevron-down" size={12} />
    </button>
  </div>
  {#if !canEdit}<p class="small"><LockedReason reason={EDITOR_REASON} /></p>{/if}
  {#if picking && people}
    <div id="sheet-assignees" class="people" role="listbox" aria-label="Assignee">
      <button class="person" role="option" aria-selected={!triage?.assigneeEmail} class:on={!triage?.assigneeEmail} disabled={busy} onclick={() => assign(null)}>
        <span class="muted">Unassigned</span>
      </button>
      {#each people as p (p)}
        <button class="person mono" role="option" aria-selected={triage?.assigneeEmail === p} class:on={triage?.assigneeEmail === p} disabled={busy} onclick={() => assign(p)}>
          <span>{p}</span>
          {#if triage?.assigneeEmail === p}<Icon name="check" size={12} />{/if}
        </button>
      {/each}
      {#if people.length === 0}<p class="muted small">No admitted users to assign.</p>{/if}
    </div>
  {/if}
  {#if failed}<p class="err small" role="alert">{failed}</p>{/if}

  <a class="btn full" href={router.projectHref(projectId, issuePath(issue))} use:link data-keep-filters="true">Open full issue</a>
  <p class="muted small note">Session replay opens on a larger screen.</p>
</div>

<style>
  .scrim {
    position: fixed;
    inset: 0;
    z-index: 60;
    background: rgba(0, 0, 0, 0.55);
  }
  .sheet {
    position: fixed;
    left: 0;
    right: 0;
    bottom: 0;
    z-index: 61;
    max-height: 85vh;
    overflow-y: auto;
    display: flex;
    flex-direction: column;
    gap: var(--gap-3);
    padding: var(--gap-3) var(--gap-4) calc(var(--gap-4) + env(safe-area-inset-bottom, 0px));
    border-radius: 14px 14px 0 0;
  }
  .grip {
    align-self: center;
    width: 40px;
    height: 4px;
    border-radius: 2px;
    background: var(--border);
  }
  .row {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: var(--gap-2);
  }
  .type {
    margin: 0;
    font-size: 17px;
  }
  .msg {
    margin: 0;
    color: var(--text-2);
    overflow-wrap: anywhere;
  }
  .facts {
    margin: 0;
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: var(--gap-2) var(--gap-4);
  }
  .facts div {
    display: flex;
    flex-direction: column;
    gap: 2px;
    min-width: 0;
  }
  .facts dt {
    font-size: var(--fs-label);
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: var(--muted);
    font-weight: 600;
  }
  .facts dd {
    margin: 0;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .actions {
    display: grid;
    grid-auto-flow: column;
    grid-auto-columns: 1fr;
    gap: var(--gap-2);
  }
  .actions .btn,
  .full {
    min-height: 44px;
    justify-content: center;
  }
  .small {
    margin: 0;
    font-size: 12px;
  }
  .people {
    display: flex;
    flex-direction: column;
    gap: 2px;
    max-height: 40vh;
    overflow-y: auto;
  }
  .person {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: var(--gap-3);
    min-height: 44px;
    padding: 0 var(--gap-3);
    border: 1px solid var(--border);
    border-radius: var(--r-ctl);
    background: none;
    color: var(--text-nav);
    font: inherit;
    text-align: left;
    cursor: pointer;
  }
  .person.on {
    background: var(--surface-sel);
    color: var(--text);
  }
  .err {
    margin: 0;
    color: var(--err);
  }
  .note {
    margin: 0;
    text-align: center;
  }
</style>
