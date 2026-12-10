// Replay timeline geometry (README 7.4, TOBS-30): the marker row, the activity histogram, and the hatched idle
// stretches the player skips. Pure functions over the rrweb event stream and the event-list rows, so the
// layout is unit tested without a DOM.
import { EventType, Source, type EventRow, type RrEvent } from "./events";

/** rrweb's default inactivity threshold before skip-idle fast-forwards (Replayer inactivePeriodThreshold). */
export const IDLE_THRESHOLD_MS = 10_000;

export type MarkerTone = "nav" | "click" | "warn" | "failed" | "server";

export interface Marker {
  pct: number;
  tone: MarkerTone;
  /** Correlated server errors are drawn taller. */
  tall: boolean;
}

export interface IdleStretch {
  startMs: number;
  endMs: number;
  leftPct: number;
  widthPct: number;
  label: string;
}

function pct(ms: number, totalMs: number): number {
  if (totalMs <= 0) return 0;
  return Math.max(0, Math.min(100, (ms / totalMs) * 100));
}

/** Timeline ticks for the kinds the legend names: navigation, click, console warning/error, failed request,
 *  correlated server error. Successful requests and info-level console lines stay in the list only. */
export function markersFromRows(rows: EventRow[], totalMs: number): Marker[] {
  const out: Marker[] = [];
  for (const r of rows) {
    let tone: MarkerTone | null = null;
    if (r.kind === "nav") tone = "nav";
    else if (r.kind === "click") tone = "click";
    else if (r.kind === "console" && (r.tone === "warn" || r.tone === "error")) tone = "warn";
    else if (r.kind === "network" && r.isError) tone = "failed";
    else if (r.kind === "server") tone = "server";
    if (tone) out.push({ pct: pct(r.atMs, totalMs), tone, tall: tone === "server" || tone === "failed" });
  }
  return out;
}

/** rrweb's own definition of user activity: an incremental snapshot from a source after Mutation up to Input
 *  (mouse move, mouse interaction, scroll, viewport resize, input). Matching it keeps the hatched stretches in
 *  step with what the Replayer actually skips. */
export function isUserActivity(e: RrEvent): boolean {
  const src = e.data?.source;
  return e.type === EventType.IncrementalSnapshot && typeof src === "number" && src > Source.Mutation && src <= Source.Input;
}

/** Gaps between consecutive user-activity events longer than thresholdMs: the stretches skip-idle jumps over. */
export function idleStretches(events: RrEvent[], startMs: number, totalMs: number, thresholdMs = IDLE_THRESHOLD_MS): IdleStretch[] {
  const times = events.filter(isUserActivity).map((e) => e.timestamp - startMs).sort((a, b) => a - b);
  const out: IdleStretch[] = [];
  for (let i = 1; i < times.length; i++) {
    const gap = times[i] - times[i - 1];
    if (gap <= thresholdMs) continue;
    const startAt = times[i - 1];
    const endAt = times[i];
    out.push({
      startMs: startAt,
      endMs: endAt,
      leftPct: pct(startAt, totalMs),
      widthPct: pct(endAt, totalMs) - pct(startAt, totalMs),
      label: `${Math.round(gap / 1000)} s idle · skipped`,
    });
  }
  return out;
}

/** Event density in `buckets` equal slices of the session, normalized to 0..1 against the busiest slice. */
export function activityHistogram(events: RrEvent[], startMs: number, totalMs: number, buckets = 80): number[] {
  const n = Math.max(1, Math.floor(buckets));
  const counts = new Array<number>(n).fill(0);
  if (totalMs <= 0) return counts;
  for (const e of events) {
    // Full snapshots and meta are bookkeeping, not activity.
    if (e.type !== EventType.IncrementalSnapshot && e.type !== EventType.Custom && e.type !== EventType.Plugin) continue;
    const off = e.timestamp - startMs;
    if (off < 0 || off > totalMs) continue;
    counts[Math.min(n - 1, Math.floor((off / totalMs) * n))]++;
  }
  const max = Math.max(...counts);
  return max === 0 ? counts : counts.map((c) => c / max);
}

/** Correlated-error offsets sorted, for previous/next error stepping. */
export function nextErrorOffset(offsets: number[], currentMs: number, dir: 1 | -1, slackMs = 50): number | null {
  const sorted = [...offsets].sort((a, b) => a - b);
  const hit = dir === 1 ? sorted.find((o) => o > currentMs + slackMs) : sorted.reverse().find((o) => o < currentMs - slackMs);
  return hit ?? null;
}

/** rrweb's Replayer applies only the events strictly before the offset it is given (TOBS-240). */
export const END_NUDGE_MS = 1;

/** A playhead offset kept on the track: 0 to the total length. */
export function clampOffset(ms: number, totalMs: number): number {
  return Math.max(0, Math.min(totalMs, ms));
}

/** The offset to hand the Replayer for a playhead at `ms`. rrweb applies only the events strictly before the offset,
 *  and the recording's last event sits exactly at the total length, so a seek to the end goes one millisecond past
 *  it: otherwise the final frame is never shown. Everywhere else the offset is the playhead's own. */
export function replayerOffset(ms: number, totalMs: number): number {
  const t = clampOffset(ms, totalMs);
  return t >= totalMs ? totalMs + END_NUDGE_MS : t;
}

/** Where Play starts from a playhead at `ms`: from the start once playback has reached the end, as a video player
 *  replays, else from the playhead. */
export function playOffset(ms: number, totalMs: number): number {
  return clampOffset(ms, totalMs) >= totalMs ? 0 : replayerOffset(ms, totalMs);
}

/** The seek slider's small step: Left/Right (and Down/Up) move the playhead this far, as the back and forward buttons do. */
export const SEEK_STEP_MS = 5_000;
/** The seek slider's large step for PageUp/PageDown: six small steps. A fixed time rather than a share of the recording,
 *  so each press moves the time readout by the same predictable 0:30 whatever the session's length, and far enough
 *  to cross a minute of activity in two presses while still landing near a moment. */
export const SEEK_PAGE_MS = 30_000;

/** Where a seek-slider key sends the playhead, following the WAI-ARIA slider pattern for a horizontal slider
 *  (TOBS-241, TOBS-242): Right and Up step forward and Left and Down step back by SEEK_STEP_MS, PageUp and PageDown
 *  by SEEK_PAGE_MS, Home goes to the start and End to the total length (whose seek applies the recording's last
 *  event through replayerOffset). The result stays on the track. Any other key is not the slider's: null. */
export function sliderKeyTarget(key: string, currentMs: number, totalMs: number): number | null {
  let to: number;
  switch (key) {
    case "ArrowRight":
    case "ArrowUp":
      to = currentMs + SEEK_STEP_MS;
      break;
    case "ArrowLeft":
    case "ArrowDown":
      to = currentMs - SEEK_STEP_MS;
      break;
    case "PageUp":
      to = currentMs + SEEK_PAGE_MS;
      break;
    case "PageDown":
      to = currentMs - SEEK_PAGE_MS;
      break;
    case "Home":
      to = 0;
      break;
    case "End":
      to = totalMs;
      break;
    default:
      return null;
  }
  return clampOffset(to, totalMs);
}
