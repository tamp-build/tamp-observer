<script lang="ts">
  // "Record this session" (TOBS-230): where one session's recording request stands, and the action that asks for it.
  // Editor+ may ask; everyone else sees the action disabled with the reason. Asking is allowed while nothing is asked
  // for or the ask expired; an open or recording request stands (the server would return it unchanged).
  import Icon from "../components/ui/Icon.svelte";
  import LockedReason from "../components/access/LockedReason.svelte";
  import {
    canRequest,
    loadRecordingRequest,
    RECORD_EDITOR_REASON,
    requestRecording,
    requestState,
    stateBadge,
    type RecordingRequest,
  } from "./recordingRequest";

  interface Props {
    projectId: string;
    sessionId: string;
    canEdit: boolean;
    /** A request already loaded by the caller (the requests list), so no fetch is made for it. */
    initial?: RecordingRequest | null;
    /** Called with the request once one is made. */
    onrequested?: (request: RecordingRequest) => void;
  }
  let { projectId, sessionId, canEdit, initial, onrequested }: Props = $props();

  let request = $state<RecordingRequest | null>(null);
  let loaded = $state(false);
  let loadError = $state<string | null>(null);
  let busy = $state(false);
  let failure = $state<string | null>(null);

  const standing = $derived(requestState(request));
  const badge = $derived(stateBadge(request));
  const actionable = $derived(canRequest(standing));

  $effect(() => {
    const id = sessionId;
    failure = null;
    if (initial !== undefined) {
      request = initial;
      loaded = true;
      return;
    }
    loaded = false;
    void loadRecordingRequest(projectId, id).then((out) => {
      if (id !== sessionId) return;
      request = out.request;
      loadError = out.error;
      loaded = true;
    });
  });

  async function record() {
    if (!canEdit || busy || !actionable) return;
    busy = true;
    failure = null;
    const out = await requestRecording(projectId, sessionId);
    busy = false;
    if (out.ok) {
      request = out.request;
      onrequested?.(out.request);
    } else {
      failure = `Could not request recording (${out.reason}).`;
    }
  }
</script>

<span class="record" data-recording-state={loaded ? standing : "loading"}>
  {#if loaded}
    {#if standing !== "none"}
      <span class="pill {badge.tone}" title={badge.detail}>{badge.label}</span>
    {/if}
    {#if actionable}
      <button class="btn" disabled={!canEdit || busy} onclick={record} title={canEdit ? badge.detail : RECORD_EDITOR_REASON}>
        <Icon name="activity" size={13} />{standing === "expired" ? "Request again" : "Record this session"}
      </button>
      {#if !canEdit}<LockedReason reason={RECORD_EDITOR_REASON} />{/if}
    {/if}
    {#if loadError}<span class="muted small" role="status">Recording state unavailable ({loadError}).</span>{/if}
    {#if failure}<span class="fail small" role="alert">{failure}</span>{/if}
  {/if}
</span>

<style>
  .record { display: inline-flex; flex-wrap: wrap; align-items: center; gap: var(--gap-2); }
  .small { font-size: 12px; }
  .fail { color: var(--regr-fg); }
</style>
