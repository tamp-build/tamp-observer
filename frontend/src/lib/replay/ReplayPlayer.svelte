<script lang="ts">
  // Custom session-replay player (README 7.4 / TOBS-30). Drives rrweb's Replayer directly (not rrweb-player) so
  // we own the controller: a marker row (nav, click, console warning, failed request, correlated server error),
  // an activity histogram track with hatched idle stretches, a draggable playhead, play/pause, back/forward 5s,
  // speed, skip-idle, fullscreen, prev/next error, a time readout, an overlay that says what the frame is and
  // warns when a correlated server error is near, and an event list that follows the playhead. The geometry and
  // row logic are pure (events.ts, timeline.ts) and unit tested; this file wires them to the Replayer.
  import { onMount, onDestroy } from "svelte";
  import { Replayer } from "rrweb";
  import { router, link } from "../router.svelte";
  import EventList from "./EventList.svelte";
  import { buildRows, fmtOffset, recordingProblem, serverErrorIssuePath, sessionStart, upcomingServerError, upcomingText, type RrEvent, type ServerError } from "./events";
  import { activityHistogram, clampOffset, idleStretches, markersFromRows, nextErrorOffset, playOffset, replayerOffset, sliderKeyTarget, IDLE_THRESHOLD_MS, SEEK_STEP_MS } from "./timeline";

  interface Props {
    projectId: string;
    events: unknown[];
    /** Correlated server errors for this session (from the session detail endpoint). */
    serverErrors?: ServerError[];
    /** What masking the capture applied, for the overlay label. */
    maskingNote?: string;
    /** Offset (ms from session start) to jump to on load, e.g. the moment a correlated trace occurred (TOBS-28). */
    seekToMs?: number;
  }
  let { projectId, events, serverErrors = [], maskingNote = "", seekToMs }: Props = $props();

  const HIST_BUCKETS = 80;
  const SPEEDS = [1, 2, 4, 8];

  let stage = $state<HTMLDivElement>();
  let frame = $state<HTMLDivElement>();
  let track = $state<HTMLDivElement>();
  let replayer: Replayer | null = null;
  let current = $state(0);
  let playing = $state(false);
  let speed = $state(1);
  let skipIdle = $state(true);
  let dragging = $state(false);

  const evs = $derived((events ?? []) as RrEvent[]);
  const start = $derived(sessionStart(evs));
  // A recording the player cannot rebuild says why instead of throwing (TOBS-147): checked up front, and set from any
  // failure the player still raises while it builds or seeks.
  let failure = $state<string | null>(null);
  const problem = $derived(recordingProblem(evs) ?? failure);
  // The Replayer's own total once it is up; the event span until then.
  let replayerTotal = $state(0);
  const total = $derived.by(() => {
    if (replayerTotal > 0) return replayerTotal;
    let max = start;
    for (const e of evs) if (e.timestamp > max) max = e.timestamp;
    return Math.max(1, max - start);
  });

  const rows = $derived(buildRows(evs, serverErrors, start));
  const markers = $derived(markersFromRows(rows, total));
  const histogram = $derived(activityHistogram(evs, start, total, HIST_BUCKETS));
  // rrweb scales its inactivity threshold by playback speed, so the stretches it skips do too.
  const idle = $derived(skipIdle ? idleStretches(evs, start, total, IDLE_THRESHOLD_MS * speed) : []);
  const errorOffsets = $derived(rows.filter((r) => r.isError).map((r) => r.atMs));
  const upcoming = $derived(upcomingServerError(serverErrors, start, current));
  const playedPct = $derived(Math.max(0, Math.min(100, (current / total) * 100)));

  // The playhead (current) stays on the track; the Replayer gets replayerOffset, which goes one millisecond past the
  // end for a seek to the end so the recording's last event is applied (TOBS-240).
  function goto(ms: number, play = true) {
    const t = clampOffset(ms, total);
    current = t;
    if (!replayer) return;
    try {
      if (play) {
        replayer.play(replayerOffset(t, total));
        playing = true;
      } else {
        replayer.pause(replayerOffset(t, total));
        playing = false;
      }
    } catch (e) {
      fail(e);
    }
  }
  function toggle() {
    if (!replayer) return;
    if (playing) {
      replayer.pause();
      playing = false;
    } else {
      // From the start again once playback has reached the end.
      const from = playOffset(current, total);
      current = clampOffset(from, total);
      replayer.play(from);
      playing = true;
    }
  }
  function setSpeed(s: number) {
    speed = s;
    replayer?.setConfig({ speed: s });
  }
  function toggleIdle() {
    skipIdle = !skipIdle;
    replayer?.setConfig({ skipInactive: skipIdle });
  }

  // Click or drag anywhere on the track to seek; the playhead follows the pointer while dragging.
  let resumeAfterDrag = false;
  function msAt(clientX: number): number {
    if (!track) return current;
    const rect = track.getBoundingClientRect();
    return ((clientX - rect.left) / Math.max(1, rect.width)) * total;
  }
  function onPointerDown(e: PointerEvent) {
    if (e.button !== 0) return;
    dragging = true;
    resumeAfterDrag = playing;
    if (playing) {
      replayer?.pause();
      playing = false;
    }
    (e.currentTarget as HTMLElement).setPointerCapture?.(e.pointerId);
    current = clampOffset(msAt(e.clientX), total);
  }
  function onPointerMove(e: PointerEvent) {
    if (dragging) current = clampOffset(msAt(e.clientX), total);
  }
  function onPointerUp(e: PointerEvent) {
    if (!dragging) return;
    dragging = false;
    goto(msAt(e.clientX), resumeAfterDrag);
  }

  function jumpError(dir: 1 | -1) {
    const next = nextErrorOffset(errorOffsets, current, dir);
    if (next != null) goto(next, false);
  }
  function fullscreen() {
    frame?.requestFullscreen?.().catch(() => {});
  }
  // The seek slider's keys, only while it has focus (WAI-ARIA slider pattern, TOBS-241, TOBS-242), so arrows, Page
  // Up/Down, Home/End and Space typed into a field, a select or another control, or used to scroll the page, never
  // seek the recording. sliderKeyTarget maps the steps (5 s arrows, 30 s Page keys, Home/End); Space plays or pauses.
  // Keys with Alt, Ctrl or Meta stay the browser's (Alt+Left is Back). A step that reaches the end lands on the finished
  // recording, paused, with its last event applied (goto hands the Replayer one millisecond past the end, TOBS-240);
  // any other step keeps playing if it was.
  function onSliderKey(e: KeyboardEvent) {
    if (e.altKey || e.ctrlKey || e.metaKey) return;
    if (e.key === " ") {
      e.preventDefault();
      toggle();
      return;
    }
    const to = sliderKeyTarget(e.key, current, total);
    if (to === null) return;
    e.preventDefault();
    goto(to, playing && to < total);
  }

  function fail(e: unknown) {
    const message = e instanceof Error ? e.message : String(e);
    failure = `the player could not rebuild it (${message}).`;
    try {
      replayer?.pause();
    } catch {
      /* already broken */
    }
    playing = false;
  }

  // The Replayer reports no playback time of its own, so while it plays the playhead follows getCurrentTime() once a
  // frame, clamped to the track (a seek to the end hands it one millisecond past the total length).
  $effect(() => {
    if (!playing) return;
    let id = requestAnimationFrame(function step() {
      if (replayer && !dragging) current = clampOffset(replayer.getCurrentTime(), total);
      id = requestAnimationFrame(step);
    });
    return () => cancelAnimationFrame(id);
  });

  onMount(() => {
    if (!stage || evs.length < 2 || problem) return;
    try {
      replayer = new Replayer(evs as unknown as ConstructorParameters<typeof Replayer>[0], {
        root: stage,
        speed,
        skipInactive: skipIdle,
        mouseTail: false,
      });
      const m = replayer.getMetaData();
      replayerTotal = m.totalTime || Math.max(1, m.endTime - m.startTime);
      // At the natural end the playhead lands on the total length. The Replayer also finishes shortly after a seek to
      // the end applies the last event; its time is then the seek's own, so a later seek elsewhere is not undone.
      replayer.on("finish", () => {
        playing = false;
        if (replayer && !dragging) current = clampOffset(replayer.getCurrentTime(), total);
      });
      // Jump to a correlated moment (e.g. the trace's time), paused, so the operator lands on the event (TOBS-28).
      if (typeof seekToMs === "number" && seekToMs > 0) goto(seekToMs, false);
      else replayer.pause(0);
    } catch (e) {
      fail(e);
    }
  });
  onDestroy(() => {
    try {
      replayer?.pause();
      replayer?.destroy?.();
    } catch {
      /* ignore */
    }
  });
</script>

{#if evs.length < 2}
  <p class="muted">Not enough events to replay this session yet.</p>
{:else if problem}
  <div class="layout">
    <section class="player" aria-label="Player">
      <div class="panel unplayable" role="status">
        <strong>This recording cannot be replayed</strong>
        <p class="muted">The recording is malformed: {problem} Its events are still listed.</p>
      </div>
    </section>
    <EventList {projectId} {rows} currentMs={0} onseek={() => {}} />
  </div>
{:else}
  <div class="layout">
    <section class="player" aria-label="Player">
      <div class="frame" bind:this={frame}>
        <div class="stage" bind:this={stage}></div>
        <span class="note mono">reconstructed DOM, not video{#if maskingNote} · {maskingNote}{/if}</span>
        {#if upcoming}
          {@const issueHref = serverErrorIssuePath(upcoming.error)}
          {#if issueHref}
            <a class="pill regr soon" href={router.projectHref(projectId, issueHref)} use:link data-keep-filters="true">{upcomingText(upcoming)}</a>
          {:else}
            <span class="pill regr soon">{upcomingText(upcoming)}</span>
          {/if}
        {/if}
      </div>

      <div class="panel timeline">
        <div class="markers" aria-hidden="true">
          {#each markers as m, i (i)}<span class="mk {m.tone}" class:tall={m.tall} style="left:{m.pct}%"></span>{/each}
        </div>
        <div
          class="track"
          class:dragging
          bind:this={track}
          role="slider"
          tabindex="0"
          aria-label="Seek"
          aria-valuemin={0}
          aria-valuemax={Math.round(total / 1000)}
          aria-valuenow={Math.round(current / 1000)}
          aria-valuetext={fmtOffset(current)}
          onpointerdown={onPointerDown}
          onpointermove={onPointerMove}
          onpointerup={onPointerUp}
          onpointercancel={() => (dragging = false)}
          onkeydown={onSliderKey}
        >
          <div class="bars" aria-hidden="true">
            {#each histogram as h, i (i)}
              <span class="bar" class:played={((i + 0.5) / histogram.length) * 100 <= playedPct} style="height:{Math.max(2, h * 100)}%"></span>
            {/each}
          </div>
          {#each idle as s (s.startMs)}
            <div class="idle" style="left:{s.leftPct}%;width:{s.widthPct}%" title={s.label}>
              {#if s.widthPct > 8}<span class="idle-label mono">{s.label}</span>{/if}
            </div>
          {/each}
          <span class="played" style="width:{playedPct}%"></span>
          <span class="playhead" style="left:{playedPct}%"><span class="knob"></span></span>
        </div>

        <div class="controls">
          <button class="btn icon" onclick={() => goto(current - SEEK_STEP_MS, playing)} aria-label="Back 5 seconds">«</button>
          <button class="btn pri icon" onclick={toggle} aria-label={playing ? "Pause" : "Play"}>{playing ? "❚❚" : "▶"}</button>
          <button class="btn icon" onclick={() => goto(current + SEEK_STEP_MS, playing)} aria-label="Forward 5 seconds">»</button>
          <span class="time mono"><strong>{fmtOffset(current)}</strong> <span class="muted">/ {fmtOffset(total)}</span></span>
          <div class="seg speeds" role="group" aria-label="Playback speed">
            {#each SPEEDS as s (s)}<button class:on={speed === s} onclick={() => setSpeed(s)}>{s}×</button>{/each}
          </div>
          <label class="chk"><input type="checkbox" checked={skipIdle} onchange={toggleIdle} /> Skip idle</label>
          <div class="spacer"></div>
          {#if errorOffsets.length > 0}
            <button class="btn err-btn" onclick={() => jumpError(-1)}>Previous error</button>
            <button class="btn err-btn" onclick={() => jumpError(1)}>Next error</button>
          {/if}
          <button class="btn" onclick={fullscreen}>Fullscreen</button>
        </div>

        <div class="legend muted">
          <span><i class="sw nav"></i>navigation</span>
          <span><i class="sw click"></i>click</span>
          <span><i class="sw warn"></i>console warning</span>
          <span><i class="sw failed"></i>failed request</span>
          <span><i class="sw server"></i>server error (correlated)</span>
        </div>
      </div>
    </section>

    <EventList {projectId} {rows} currentMs={current} onseek={(ms) => goto(ms, false)} />
  </div>
{/if}

<style>
  .unplayable { display: flex; flex-direction: column; gap: var(--gap-1); padding: var(--gap-4); border-style: dashed; }
  .unplayable p { margin: 0; }
  .layout { display: flex; flex-wrap: wrap; gap: var(--gap-3); align-items: stretch; }
  .player { flex: 999 1 560px; min-width: 0; display: flex; flex-direction: column; gap: var(--gap-2); }
  .layout > :global(.events) { flex: 1 1 300px; max-height: 860px; }

  .frame {
    position: relative;
    background: #05070a;
    border: 1px solid var(--border);
    border-radius: var(--r-panel, 8px);
    overflow: hidden;
    min-height: 320px;
    display: grid;
    place-items: center;
    padding: 36px 12px 12px;
  }
  .stage { max-width: 100%; overflow: auto; }
  .stage :global(iframe) { border: 0; background: #fff; }
  .note {
    position: absolute;
    left: 10px;
    top: 8px;
    padding: 2px 8px;
    border-radius: 4px;
    background: rgba(9, 11, 13, 0.82);
    color: var(--text-2);
    font-size: 11px;
  }
  .soon { position: absolute; right: 10px; top: 8px; }

  .timeline { padding: var(--gap-3) var(--gap-3); display: flex; flex-direction: column; gap: var(--gap-2); }
  .markers { position: relative; height: 18px; }
  .mk { position: absolute; top: 6px; width: 2px; height: 12px; border-radius: 1px; transform: translateX(-1px); }
  .mk.tall { top: 0; height: 18px; }
  .mk.nav, .sw.nav { background: var(--muted); }
  .mk.click, .sw.click { background: var(--accent); }
  .mk.warn, .sw.warn { background: var(--warn); }
  .mk.failed, .sw.failed { background: var(--err); }
  .mk.server, .sw.server { background: var(--regr-fg); }

  .track {
    position: relative;
    height: 40px;
    background: var(--bg-nav);
    border-radius: 4px;
    cursor: pointer;
    touch-action: none;
    user-select: none;
  }
  .track:focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
  .bars { position: absolute; inset: 0 2px; display: flex; align-items: flex-end; gap: 2px; }
  .bar { flex: 1 1 0; background: #2a3439; border-radius: 1px; }
  .bar.played { background: #3e6a72; }
  .idle {
    position: absolute;
    top: 0;
    bottom: 0;
    background: repeating-linear-gradient(135deg, #1a2125 0 4px, #12171a 4px 8px);
    border-radius: 3px;
  }
  .idle-label { position: absolute; left: 6px; top: 4px; font-size: 11px; color: var(--muted); white-space: nowrap; }
  .played { position: absolute; left: 0; bottom: 0; height: 3px; background: var(--accent); border-radius: 2px; }
  .playhead { position: absolute; top: -22px; bottom: -4px; width: 2px; background: var(--text); transform: translateX(-1px); pointer-events: none; }
  .knob {
    position: absolute;
    left: -6px;
    bottom: -4px;
    width: 14px;
    height: 14px;
    border-radius: 50%;
    background: var(--text);
    border: 3px solid var(--bg);
  }

  .controls { display: flex; flex-wrap: wrap; align-items: center; gap: var(--gap-2); margin-top: 4px; }
  .btn.icon { min-width: 36px; justify-content: center; }
  .time { font-size: 13px; padding: 0 6px; }
  .speeds button { min-height: 30px; padding: 0 8px; border: 0; background: var(--surface); color: var(--text-nav); cursor: pointer; }
  .speeds button + button { border-left: 1px solid var(--border-ctl); }
  .speeds button.on { background: var(--surface-sel); color: var(--text); font-weight: 600; }
  .chk { display: inline-flex; align-items: center; gap: var(--gap-1); color: var(--text-2); }
  .err-btn { color: var(--regr-fg); border-color: var(--regr-border); }
  .spacer { flex: 1; }
  .legend { display: flex; flex-wrap: wrap; gap: 14px; font-size: 12px; }
  .sw { display: inline-block; width: 8px; height: 8px; margin-right: 6px; }
</style>
