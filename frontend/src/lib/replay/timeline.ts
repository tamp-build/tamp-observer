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
