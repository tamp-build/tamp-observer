<script lang="ts">
  // Mobile card detail view (README 7.7, TOBS-31): tapping an issue card at phone width opens this bottom sheet
  // instead of the full desktop issue page. It carries what triage needs (status, type, message, service,
  // counts, versions) and the triage actions: Resolve / Reopen and Mute, shown only to callers who may edit.
  // Assign is not offered until per-issue assignment exists. Replay and the full walk are one tap away.
  import { api } from "../api/client";
  import type { components } from "../api/schema";
  import { router, link } from "../router.svelte";
  import { services } from "../stores/services.svelte";
  import StatusPill from "./ui/StatusPill.svelte";
  import { issueStatusLabel, int64, timeAgo } from "../format";

  type Issue = components["schemas"]["Issue"];

  interface Props {
    projectId: string;
    issue: Issue;
    sessions: number | null;
    canEdit: boolean;
    onclose: () => void;
    /** Called after a status change lands, so the list can refresh. */
    onchanged: () => void;
  }
  let { projectId, issue, sessions, canEdit, onclose, onchanged }: Props = $props();

  let busy = $state(false);
  let failed = $state<string | null>(null);
  const label = $derived(issueStatusLabel(issue.status));
  const open = $derived(label === "Unresolved" || label === "Regressed");

  async function setStatus(status: string) {
    if (!issue.id) return;
    busy = true;
    failed = null;
    const r = await api.POST("/api/projects/{projectId}/issues/{issueId}/status", {
      params: { path: { projectId, issueId: issue.id } },
      body: { status, resolvedInVersionSequence: null },
    });
    busy = false;
    if (r.response.ok) {
      onchanged();
      onclose();
    } else {
      failed = `Could not update the issue (${r.response.status}).`;
    }
  }
</script>

<svelte:window onkeydown={(e) => { if (e.key === "Escape") onclose(); }} />

<div class="scrim" role="presentation" onclick={onclose}></div>
<div class="sheet panel" role="dialog" aria-modal="true" aria-labelledby="sheet-title">
  <div class="grip" aria-hidden="true"></div>
  <div class="row">
    <StatusPill status={label} />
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
  </dl>

  {#if canEdit}
    <div class="actions">
      {#if open}
        <button class="btn pri" disabled={busy} onclick={() => setStatus("Resolved")}>Resolve</button>
      {:else}
        <button class="btn" disabled={busy} onclick={() => setStatus("Unresolved")}>Reopen</button>
      {/if}
      {#if label !== "Muted"}<button class="btn" disabled={busy} onclick={() => setStatus("Ignored")}>Mute</button>{/if}
    </div>
    {#if failed}<p class="err small" role="alert">{failed}</p>{/if}
  {/if}

  <a class="btn full" href={router.projectHref(projectId, `/issues/${issue.id}`)} use:link data-keep-filters="true">Open full issue</a>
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
    font-size: 12px;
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
