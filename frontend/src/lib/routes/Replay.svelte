<script lang="ts">
  // Session replay (README 7.4, TOBS-30). The session list is the "which session is worth replaying?" index:
  // duration, browser, start URL, events, how many Issues the session hit, plus a search and a with-errors filter.
  // A chosen session shows its metadata header (masking and identity pills read from what the session actually
  // carries, links to the correlated issue and trace), the correlation walk, and the custom player with its
  // event list. Presentation logic lives in ../replay/*.ts and is unit tested. The filter bar's environment and version
  // narrow the list on the server to the sessions whose capture stamped them (TOBS-141); there is no time window.
  // A session is buffered in the browser and sent only once recording is requested and the host consents (ADR 0011), so
  // the page also carries the operator's recording requests and, on a session, "Record this session" (TOBS-230).
  import { api } from "../api/client";
  import type { components } from "../api/schema";
  import { router, link } from "../router.svelte";
  import ReplayPlayer from "../replay/ReplayPlayer.svelte";
  import CorrelationWalk from "../components/CorrelationWalk.svelte";
  import LoadingState from "../components/ui/LoadingState.svelte";
  import EmptyState from "../components/ui/EmptyState.svelte";
  import ErrorState from "../components/ui/ErrorState.svelte";
  import NotFoundState from "../components/ui/NotFoundState.svelte";
  import Icon from "../components/ui/Icon.svelte";
  import FilterBar from "../components/shell/FilterBar.svelte";
  import { filters } from "../stores/filters.svelte";
  import { int64, timeAgo } from "../format";
  import { nanos, nanosToMs } from "../nanos";
  import { guard, timeout } from "../net";
  import { loadSessionDetail } from "../replay/detail";
  import RecordSession from "../replay/RecordSession.svelte";
  import RecordingRequests from "../replay/RecordingRequests.svelte";
  import { session } from "../stores/session.svelte";
  import { fmtOffset, serverErrorIssuePath, serverErrorOffset, sessionStart, traceLink, type RrEvent, type ServerError } from "../replay/events";
  import { issueKey } from "../issueKey";
  import {
    fmtClock,
    filterSessions,
    headerFacts,
    identityPill,
    issueCountLabel,
    maskingNote,
    maskingPill,
    sessionDurationMs as sessionDurationMsOf,
    sessionUser,
    spanMs,
    summarizeUserAgent,
    viewportOf,
    Attr,
  } from "../replay/session-meta";

  interface Props {
    projectId: string;
    sessionId?: string;
  }
  let { projectId, sessionId }: Props = $props();

  // Requesting a recording is an Editor action (EditCapturePolicy, TOBS-230).
  const canRecord = $derived(session.can("EditCapturePolicy", { project: projectId }));

  type Session = components["schemas"]["SessionListItem"];
  type Detail = components["schemas"]["SessionDetailView"];

  let sessions = $state<Session[]>([]);
  let events = $state<unknown[] | null>(null);
  let detail = $state<Detail | null>(null);
  let detailError = $state<string | null>(null);
  let loading = $state(true);
  let error = $state<string | null>(null);
  // The API answers 404 for a session with nothing stored (or an id no session can have, TOBS-146): not a retry.
  let notFound = $state(false);
  let query = $state("");
  let errorsOnly = $state(false);

  const rr = $derived((events ?? []) as RrEvent[]);
  const start = $derived(sessionStart(rr));

  // Optional ?at=<unixNano> deep-link (e.g. from a trace): jump the player to that moment (TOBS-28).
  // Read exactly (TOBS-139): the link carries the trace's decimal startUnixNano.
  const seekAtMs = $derived.by(() => {
    const at = nanos(new URLSearchParams(window.location.search).get("at"));
    return at > 0n ? nanosToMs(at) : null;
  });
  const seekToMs = $derived(seekAtMs == null || rr.length === 0 ? undefined : Math.max(0, seekAtMs - start));

  const attrs = $derived((detail?.attributes ?? null) as Record<string, string> | null);
  const serverErrors = $derived((detail?.serverErrors ?? []) as ServerError[]);
  const masking = $derived(maskingPill(attrs));
  const identity = $derived(identityPill(attrs));
  const user = $derived(sessionUser(attrs));
  const sessionDurationMs = $derived(sessionDurationMsOf(rr, detail?.startedAtUtc, detail?.lastEventAtUtc));
  const sessionStartUrl = $derived(
    (rr.find((x) => x?.type === 4)?.data?.href as string | undefined) ?? detail?.startUrl ?? "",
  );
  const facts = $derived(
    headerFacts({
      attrs,
      userAgent: detail?.userAgent,
      viewport: viewportOf(rr, attrs),
      startUrl: sessionStartUrl,
      durationMs: sessionDurationMs,
      eventCount: events ? events.length : detail ? int64(detail.eventCount) : undefined,
    }),
  );
  // Header links: the first correlated error that resolved to an Issue, and the first one carrying a trace.
  const primaryIssue = $derived(serverErrors.find((e) => e.issueId));
  // A server-supplied id only becomes a link when it is a real trace id, so the first error with a valid one is used.
  const primaryTrace = $derived(traceLink(primaryIssue?.traceId) ?? traceLink(serverErrors.find((e) => traceLink(e.traceId))?.traceId));

  const visible = $derived(filterSessions(sessions, { query, errorsOnly }));

  async function loadList() {
    loading = true;
    error = null;
    error = await guard("load sessions", async () => {
      const { data, response } = await api.GET("/api/projects/{projectId}/sessions", {
        params: { path: { projectId }, query: { ...filters.scope } },
        ...timeout(),
      });
      if (data) sessions = data;
      return response;
    });
    loading = false;
  }

  async function loadDetail(id: string) {
    // Metadata is an enrichment: a session without it (404) still replays, just without the header extras.
    // Any other failure is surfaced (detailError) instead of reading as "not recorded".
    const out = await loadSessionDetail(() =>
      api.GET("/api/projects/{projectId}/sessions/{sessionId}", {
        params: { path: { projectId, sessionId: id } },
        ...timeout(),
      }),
    );
    detail = out.detail;
    detailError = out.error;
  }

  async function loadSession(id: string) {
    loading = true;
    error = null;
    events = null;
    detail = null;
    detailError = null;
    notFound = false;
    const meta = loadDetail(id);
    error = await guard("load session events", async () => {
      const { data, response } = await api.GET("/api/projects/{projectId}/sessions/{sessionId}/events", {
        params: { path: { projectId, sessionId: id } },
        parseAs: "json",
        ...timeout(),
      });
      if (response.ok) events = (data as unknown as unknown[]) ?? [];
      notFound = response.status === 404;
      return response;
    });
    if (notFound) error = null;
    await meta;
    loading = false;
  }

  $effect(() => {
    if (sessionId) loadSession(sessionId);
    else {
      void filters.env;
      void filters.version;
      loadList();
    }
  });

  function offsetOf(e: ServerError | undefined): string | null {
    if (!e || rr.length === 0) return null;
    return fmtOffset(Math.max(0, serverErrorOffset(e, start)));
  }
</script>

{#if sessionId}
  <nav class="crumbs mono muted">
    <a href={router.projectHref(projectId, "/replay")} use:link data-keep-filters="true">Session replay</a>
    <Icon name="chevron-right" size={12} />
    <span>{sessionId}</span>
  </nav>

  <section class="session-head">
    <div class="sh-main">
      <h1 class="sid">Session <span class="mono">{sessionId}</span></h1>
      {#if facts.length > 0}<p class="muted small facts">{facts.join(" · ")}</p>{/if}
    </div>
    <div class="sh-pills">
      <RecordSession {projectId} {sessionId} canEdit={canRecord} />
      <span class="pill mask" class:unknown={!masking.known} title={masking.title}><Icon name="lock" size={11} />Masking: {masking.value}</span>
      <span class="pill mask" class:unknown={!identity.known} title={identity.title}>Identity: {identity.value}{#if user} · {user}{/if}</span>
      {#if primaryIssue?.issueId}
        <a class="btn" href={router.projectHref(projectId, serverErrorIssuePath(primaryIssue)!)} use:link data-keep-filters="true" title={primaryIssue.errorType ?? undefined}>
          <span class="pill regr tight">{issueKey(primaryIssue.issueShortId) ?? primaryIssue.errorType ?? "Issue"}</span>{#if offsetOf(primaryIssue)}at {offsetOf(primaryIssue)}{/if}
        </a>
      {/if}
      {#if primaryTrace}
        <a class="btn mono" href={router.projectHref(projectId, primaryTrace.path)} use:link data-keep-filters="true">Trace {primaryTrace.id.slice(0, 8)}</a>
      {/if}
    </div>
  </section>

  <section class="panel walk-panel">
    <h2 class="h">Correlation walk</h2>
    <CorrelationWalk {projectId} current="replay" {sessionId} />
  </section>

  {#if loading}
    <section class="panel pad"><LoadingState rows={3} /></section>
  {:else if notFound}
    <section class="panel pad">
      <NotFoundState
        title="Session not found"
        message={`No replay is stored for session ${sessionId} in this project. It may be older than the retention window, or was never recorded: a session is sent only once recording is requested (Record this session, above) and the host app consents.`}
        href={router.projectHref(projectId, "/replay")}
        linkLabel="All sessions"
      />
    </section>
  {:else if error}
    <section class="panel pad"><ErrorState message={`Could not load session (${error}).`} onretry={() => loadSession(sessionId)} /></section>
  {:else if events}
    {#if detailError}
      <section class="panel pad" role="alert">
        <ErrorState message={`Could not load session details (${detailError}). Masking, identity and server errors are unavailable.`} onretry={() => loadDetail(sessionId)} />
      </section>
    {/if}
    <ReplayPlayer {projectId} {events} {serverErrors} maskingNote={maskingNote(attrs)} {seekToMs} />
  {/if}
{:else}
  <header class="surface-head"><h1>Session replay</h1><FilterBar {projectId} showWindow={false} /></header>
  <RecordingRequests {projectId} canEdit={canRecord} />
  <div class="toolbar">
    <input class="search" type="search" placeholder="Search id, URL, browser, environment…" aria-label="Search sessions" bind:value={query} />
    <button class="chip" class:on={errorsOnly} aria-pressed={errorsOnly} onclick={() => (errorsOnly = !errorsOnly)}>With errors</button>
    {#if !loading && sessions.length > 0}<span class="muted small">{visible.length} of {sessions.length}</span>{/if}
  </div>
  <section class="panel list">
    {#if loading}
      <LoadingState rows={6} />
    {:else if error}
      <ErrorState message={`Could not load sessions (${error}).`} onretry={loadList} />
    {:else if sessions.length === 0}
      <EmptyState message="No replay sessions captured yet." />
    {:else if visible.length === 0}
      <EmptyState message="No sessions match this filter." />
    {:else}
      <div class="tr th"><span>Session</span><span>Started</span><span class="num">Duration</span><span class="num">Events</span><span>Errors</span><span>Browser</span></div>
      {#each visible as s (s.sessionId)}
        {@const a = (s.attributes ?? {}) as Record<string, string>}
        {@const who = sessionUser(a)}
        <a class="tr row" href={router.projectHref(projectId, `/replay/${encodeURIComponent(s.sessionId)}`)} use:link data-keep-filters="true">
          <span class="who">
            <span class="mono id">{s.sessionId}</span>
            <span class="muted sub">
              {#if s.startUrl}<span class="mono">{s.startUrl}</span>{/if}
              {#if a[Attr.Environment]}<span class="tag">{a[Attr.Environment]}</span>{/if}
              {#if who}<span class="tag">{who}</span>{/if}
            </span>
          </span>
          <span class="muted">{timeAgo(s.startedAtUtc)}</span>
          <span class="num mono">{fmtClock(spanMs(s.startedAtUtc, s.lastEventAtUtc))}</span>
          <span class="num mono">{int64(s.eventCount).toLocaleString()}</span>
          <span>
            {#if int64(s.issueCount ?? 0) > 0}<span class="pill regr">{issueCountLabel(s)}</span>{:else}<span class="muted">{issueCountLabel(s)}</span>{/if}
          </span>
          <span class="muted ua" title={s.userAgent ?? ""}>{summarizeUserAgent(s.userAgent)}</span>
        </a>
      {/each}
    {/if}
  </section>
{/if}

<style>
  .crumbs { display: flex; align-items: center; gap: var(--gap-1); }
  .surface-head { display: flex; align-items: flex-end; justify-content: space-between; gap: var(--gap-4); flex-wrap: wrap; }
  .surface-head h1 { margin: 0; }
  .walk-panel { padding: var(--gap-3) var(--gap-4); display: flex; flex-direction: column; gap: var(--gap-3); }
  .pad { padding: var(--gap-3); }
  .session-head { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: var(--gap-3); }
  .sh-main { display: flex; flex-direction: column; gap: 6px; min-width: 0; }
  .sid { font-size: 20px; font-weight: 650; margin: 0; word-break: break-all; }
  .sid .mono { font-size: 18px; }
  .facts { margin: 0; }
  .small { font-size: 12px; }
  .sh-pills { display: flex; flex-wrap: wrap; gap: var(--gap-2); align-items: center; }
  .pill.unknown { border-style: dashed; opacity: 0.85; }
  .pill.tight { padding: 0 6px; }

  .toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: var(--gap-2); }
  .search {
    flex: 1 1 240px;
    min-width: 180px;
    max-width: 420px;
    min-height: 30px;
    padding: 4px 8px;
    background: var(--surface);
    color: var(--text);
    border: 1px solid var(--border-ctl);
    border-radius: var(--r-ctl);
  }
  .chip {
    min-height: 30px;
    padding: 0 10px;
    border: 1px solid var(--border-ctl);
    border-radius: var(--r-pill);
    background: var(--surface-2);
    color: var(--text-nav);
    cursor: pointer;
  }
  .chip.on { background: var(--surface-sel); color: var(--text); border-color: var(--accent); }

  .list { overflow-x: auto; }
  .tr {
    display: grid;
    grid-template-columns: minmax(0, 1fr) 90px 80px 80px 100px 190px;
    gap: var(--gap-3);
    align-items: center;
    padding: 8px var(--gap-4);
    min-width: 760px;
  }
  .tr.row { border-top: 1px solid var(--divider); color: var(--text); }
  .tr.row:hover { background: var(--surface-hover); }
  .th { font-size: var(--fs-label); text-transform: uppercase; letter-spacing: 0.06em; color: var(--muted); font-weight: 600; }
  .num { text-align: right; }
  .who { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
  .id { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .sub { display: flex; flex-wrap: wrap; gap: var(--gap-1); align-items: center; font-size: 12px; min-width: 0; }
  .sub .mono { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 100%; }
  .ua { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
</style>
