import { describe, expect, it } from "vitest";
import { activityHistogram, clampOffset, idleStretches, isUserActivity, markersFromRows, nextErrorOffset, playOffset, replayerOffset, sliderKeyTarget, END_NUDGE_MS, IDLE_THRESHOLD_MS, SEEK_PAGE_MS, SEEK_STEP_MS } from "./timeline";
import type { EventRow, RrEvent } from "./events";

function row(atMs: number, kind: EventRow["kind"], extra: Partial<EventRow> = {}): EventRow {
  return { atMs, kind, label: kind, text: "", tone: "info", isError: false, ...extra };
}

describe("markersFromRows", () => {
  it("keeps the legend kinds and drops quiet rows", () => {
    const rows = [
      row(0, "nav"),
      row(100, "click"),
      row(200, "console", { tone: "warn" }),
      row(250, "console", { tone: "info" }),
      row(300, "network", { isError: true }),
      row(350, "network"),
      row(400, "server", { isError: true }),
      row(450, "custom"),
    ];
    expect(markersFromRows(rows, 1000)).toEqual([
      { pct: 0, tone: "nav", tall: false },
      { pct: 10, tone: "click", tall: false },
      { pct: 20, tone: "warn", tall: false },
      { pct: 30, tone: "failed", tall: true },
      { pct: 40, tone: "server", tall: true },
    ]);
  });
  it("clamps to the track and tolerates a zero-length session", () => {
    expect(markersFromRows([row(5000, "nav"), row(-5, "click")], 1000).map((m) => m.pct)).toEqual([100, 0]);
    expect(markersFromRows([row(10, "nav")], 0)[0].pct).toBe(0);
  });
});

describe("idle stretches", () => {
  const T0 = 1000;
  const move = (t: number): RrEvent => ({ type: 3, timestamp: T0 + t, data: { source: 1 } });
  const events: RrEvent[] = [
    { type: 4, timestamp: T0, data: {} },
    move(0),
    move(2000),
    { type: 3, timestamp: T0 + 20_000, data: { source: 0 } }, // a mutation is not user activity
    move(36_000),
    { type: 3, timestamp: T0 + 37_000, data: { source: 5 } }, // input
    move(40_000),
  ];

  it("matches rrweb's user-activity definition", () => {
    expect(isUserActivity(move(0))).toBe(true);
    expect(isUserActivity({ type: 3, timestamp: 0, data: { source: 0 } })).toBe(false);
    expect(isUserActivity({ type: 3, timestamp: 0, data: { source: 8 } })).toBe(false);
    expect(isUserActivity({ type: 5, timestamp: 0, data: { source: 1 } })).toBe(false);
    expect(isUserActivity({ type: 3, timestamp: 0 })).toBe(false);
  });

  it("finds gaps longer than the threshold between user activity", () => {
    const s = idleStretches(events, T0, 40_000);
    expect(s).toHaveLength(1);
    expect(s[0]).toMatchObject({ startMs: 2000, endMs: 36_000, leftPct: 5, widthPct: 85, label: "34 s idle · skipped" });
  });

  it("scales with the threshold", () => {
    expect(idleStretches(events, T0, 40_000, 40_000)).toEqual([]);
    expect(idleStretches(events, T0, 40_000, 2500).map((s) => s.startMs)).toEqual([2000, 37_000]);
    expect(IDLE_THRESHOLD_MS).toBe(10_000);
  });
});

describe("activityHistogram", () => {
  it("buckets activity and normalizes to the busiest slice", () => {
    const events: RrEvent[] = [
      { type: 2, timestamp: 0, data: {} }, // snapshot: ignored
      { type: 3, timestamp: 0, data: { source: 1 } },
      { type: 3, timestamp: 1, data: { source: 1 } },
      { type: 5, timestamp: 60, data: {} },
      { type: 6, timestamp: 100, data: {} }, // the end lands in the last bucket
      { type: 3, timestamp: 500, data: {} }, // past the end: ignored
    ];
    expect(activityHistogram(events, 0, 100, 4)).toEqual([1, 0, 0.5, 0.5]);
  });
  it("is flat for an empty or zero-length session", () => {
    expect(activityHistogram([], 0, 100, 3)).toEqual([0, 0, 0]);
    expect(activityHistogram([{ type: 3, timestamp: 0 }], 0, 0, 2)).toEqual([0, 0]);
    expect(activityHistogram([], 0, 10, 0)).toEqual([0]);
  });
});

describe("nextErrorOffset", () => {
  const offsets = [5000, 1000, 9000];
  it("steps forward and back past a small slack", () => {
    expect(nextErrorOffset(offsets, 0, 1)).toBe(1000);
    expect(nextErrorOffset(offsets, 1020, 1)).toBe(5000);
    expect(nextErrorOffset(offsets, 9000, 1)).toBeNull();
    expect(nextErrorOffset(offsets, 9000, -1)).toBe(5000);
    expect(nextErrorOffset(offsets, 1000, -1)).toBeNull();
  });
});

describe("seek offsets (TOBS-240)", () => {
  it("keeps the playhead on the track", () => {
    expect(clampOffset(-50, 8000)).toBe(0);
    expect(clampOffset(4000, 8000)).toBe(4000);
    expect(clampOffset(9000, 8000)).toBe(8000);
  });
  it("hands the Replayer one millisecond past the end, so the last event (at the total length) is applied", () => {
    expect(replayerOffset(8000, 8000)).toBe(8000 + END_NUDGE_MS);
    // Past the end clamps to the end first, then nudges once.
    expect(replayerOffset(8000 + 60_000, 8000)).toBe(8001);
  });
  it("leaves every other seek alone", () => {
    expect(replayerOffset(0, 8000)).toBe(0);
    expect(replayerOffset(-10, 8000)).toBe(0);
    expect(replayerOffset(3500, 8000)).toBe(3500);
    expect(replayerOffset(7999, 8000)).toBe(7999);
  });
  it("applies the last event exactly when the playhead is at the end, matching rrweb's strictly-before rule", () => {
    const first = 1_000_000;
    const stamps = [first, first + 2500, first + 8000];
    const applied = (ms: number) => stamps.filter((t) => t < first + replayerOffset(ms, 8000)).length;
    expect(applied(8000)).toBe(3);
    expect(applied(7999)).toBe(2);
    expect(applied(2500)).toBe(1);
  });
  it("plays from the playhead, and from the start once playback has reached the end", () => {
    expect(playOffset(3500, 8000)).toBe(3500);
    expect(playOffset(0, 8000)).toBe(0);
    expect(playOffset(8000, 8000)).toBe(0);
    expect(playOffset(9000, 8000)).toBe(0);
  });
});

describe("seek slider keys (TOBS-241, TOBS-242)", () => {
  it("sends Home to the start and End to the total length", () => {
    expect(sliderKeyTarget("Home", 3000, 8000)).toBe(0);
    expect(sliderKeyTarget("End", 3000, 8000)).toBe(8000);
  });
  it("hands the Replayer one millisecond past the end for End, so the last event is applied", () => {
    expect(replayerOffset(sliderKeyTarget("End", 0, 8000)!, 8000)).toBe(8000 + END_NUDGE_MS);
    expect(replayerOffset(sliderKeyTarget("Home", 8000, 8000)!, 8000)).toBe(0);
  });
  it("steps 5 s forward on Right and Up and back on Left and Down, as a horizontal slider does", () => {
    expect(SEEK_STEP_MS).toBe(5000);
    expect(sliderKeyTarget("ArrowRight", 60_000, 120_000)).toBe(65_000);
    expect(sliderKeyTarget("ArrowUp", 60_000, 120_000)).toBe(65_000);
    expect(sliderKeyTarget("ArrowLeft", 60_000, 120_000)).toBe(55_000);
    expect(sliderKeyTarget("ArrowDown", 60_000, 120_000)).toBe(55_000);
  });
  it("steps a larger 30 s on PageUp and PageDown", () => {
    expect(SEEK_PAGE_MS).toBe(30_000);
    expect(SEEK_PAGE_MS).toBeGreaterThan(SEEK_STEP_MS);
    expect(sliderKeyTarget("PageUp", 60_000, 120_000)).toBe(90_000);
    expect(sliderKeyTarget("PageDown", 60_000, 120_000)).toBe(30_000);
  });
  it("keeps every step on the track", () => {
    expect(sliderKeyTarget("ArrowLeft", 2000, 8000)).toBe(0);
    expect(sliderKeyTarget("PageDown", 2000, 8000)).toBe(0);
    expect(sliderKeyTarget("ArrowRight", 6000, 8000)).toBe(8000);
    expect(sliderKeyTarget("PageUp", 6000, 8000)).toBe(8000);
  });
  it("leaves every other key alone", () => {
    for (const key of [" ", "Enter", "Tab", "a", "home", "end", "arrowleft", "Left", "Right"])
      expect(sliderKeyTarget(key, 3000, 8000)).toBeNull();
  });
});
