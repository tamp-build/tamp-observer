<script lang="ts">
  // The project's recording requests (TOBS-230), on the session replay page. A session is buffered in the browser and
  // sends nothing until recording is requested and the host consents (ADR 0011), so a live session that has not been
  // recorded is not in the session list below: it is reached from where its id shows up (an issue's correlation walk, a
  // trace, a log line), or asked for here by id. Each request shows where it stands; an expired one can be asked again.
  import { router, link } from "../router.svelte";
  import { timeAgo } from "../format";
  import LockedReason from "../components/access/LockedReason.svelte";
  import RecordSession from "./RecordSession.svelte";
  import {
    loadRecordingRequests,
    normalizeSessionId,
    RECORD_EDITOR_REASON,
    requestRecording,
    stateBadge,
    type RecordingRequest,
  } from "./recordingRequest";

  interface Props {
    projectId: string;
    canEdit: boolean;
  }
  let { projectId, canEdit }: Props = $props();

  let requests = $state<RecordingRequest[]>([]);
  let loading = $state(true);
  let error = $state<string | null>(null);
  let draft = $state("");
  let draftError = $state<string | null>(null);
  let busy = $state(false);

  async function load() {
    loading = true;
    const out = await loadRecordingRequests(projectId);
    requests = out.requests;
    error = out.error;
    loading = false;
  }

  $effect(() => {
    void projectId;
    void load();
  });

  /** Put a request (new or renewed) at the top, replacing the session's older row. */
  function upsert(request: RecordingRequest) {
    requests = [request, ...requests.filter((r) => r.sessionId !== request.sessionId)];
  }

  async function submit(e: Event) {
    e.preventDefault();
    if (!canEdit || busy) return;
    const id = normalizeSessionId(draft);
    if (!id) {
      draftError = "Enter a session id (a UUID, as the browser stamps it on tamp.session.id).";
      return;
    }
    busy = true;
    draftError = null;
    const out = await requestRecording(projectId, id);
    busy = false;
    if (out.ok) {
      upsert(out.request);
      draft = "";
    } else {
      draftError = `Could not request recording (${out.reason}).`;
    }
  }
</script>

<section class="panel requests" aria-labelledby="recording-requests-h">
  <div class="head">
    <h2 class="h" id="recording-requests-h">Recording requests</h2>
    <form class="ask" onsubmit={submit}>
      <input
        class="search mono"
        name="sessionId"
        placeholder="Session id to record"
        aria-label="Session id to record"
        aria-invalid={draftError ? "true" : undefined}
        aria-describedby={draftError ? "record-draft-error" : undefined}
        disabled={!canEdit}
        bind:value={draft}
      />
      <button class="btn" type="submit" disabled={!canEdit || busy}>Record this session</button>
      {#if !canEdit}<LockedReason reason={RECORD_EDITOR_REASON} />{/if}
    </form>
  </div>
  {#if draftError}<p class="fail small" id="record-draft-error" role="alert">{draftError}</p>{/if}
  {#if loading}
    <p class="muted small">Loading requests…</p>
  {:else if error}
    <p class="muted small" role="status">Could not load recording requests ({error}).</p>
  {:else if requests.length === 0}
    <p class="muted small">No session has been asked for. Sessions are buffered in the browser and sent only once recording is requested here (or from a session's page) and the host app consents.</p>
  {:else}
    <ul class="rows">
      {#each requests as r (r.sessionId)}
        {@const badge = stateBadge(r)}
        <li class="row" data-session={r.sessionId}>
          <a class="mono id" href={router.projectHref(projectId, `/replay/${encodeURIComponent(r.sessionId)}`)} use:link data-keep-filters="true">{r.sessionId}</a>
          <span class="muted small" title={badge.detail}>{r.requestedBy ?? "rule"} · {timeAgo(r.requestedAtUtc)}</span>
          <RecordSession {projectId} sessionId={r.sessionId} {canEdit} initial={r} onrequested={upsert} />
        </li>
      {/each}
    </ul>
  {/if}
</section>

<style>
  .requests { padding: var(--gap-3) var(--gap-4); display: flex; flex-direction: column; gap: var(--gap-2); }
  .head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--gap-3); }
  .head .h { margin: 0; }
  .ask { display: flex; flex-wrap: wrap; align-items: center; gap: var(--gap-2); }
  .search {
    min-width: 300px;
    min-height: 30px;
    padding: 4px 8px;
    background: var(--surface);
    color: var(--text);
    border: 1px solid var(--border-ctl);
    border-radius: var(--r-ctl);
  }
  .rows { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; }
  .row { display: flex; flex-wrap: wrap; align-items: center; gap: var(--gap-3); padding: 6px 0; border-top: 1px solid var(--divider); }
  .id { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .small { font-size: 12px; margin: 0; }
  .fail { color: var(--regr-fg); }
</style>
