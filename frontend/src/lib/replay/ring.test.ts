import { describe, expect, it } from "vitest";
import { CaptureRing } from "./ring";

// The capture ring (ADR 0011 section 1, TOBS-225): memory-only, bounded by age and by size, and always playable from
// its head (every segment opens with a full snapshot).

const WINDOW = 30_000;

function ring(maxBytes = 10_000) {
  const clock = { t: 0 };
  const r = new CaptureRing({ windowMs: WINDOW, maxBytes, now: () => clock.t });
  return { r, clock };
}

const ev = (name: string, pad = 0) => JSON.stringify({ name, pad: "x".repeat(pad) });

describe("CaptureRing", () => {
  it("keeps everything inside the window, in order, and drains it once", () => {
    const { r, clock } = ring();
    r.push(ev("meta"));
    r.push(ev("snapshot"));
    clock.t = 10_000;
    r.push(ev("click"));

    expect(r.size).toBe(3);
    expect(r.drain()).toEqual([[ev("meta"), ev("snapshot"), ev("click")]]);
    expect(r.size).toBe(0);
    expect(r.bytes).toBe(0);
    expect(r.drain()).toEqual([]);
  });

  it("asks for a checkout once the newest segment is a window old, and only then", () => {
    const { r, clock } = ring();
    expect(r.checkoutDue()).toBe(false); // nothing recorded yet: rrweb's first snapshot opens the ring
    r.push(ev("meta"));
    clock.t = WINDOW - 1;
    expect(r.checkoutDue()).toBe(false);
    clock.t = WINDOW;
    expect(r.checkoutDue()).toBe(true);
    r.push(ev("meta-2"), true);
    expect(r.checkoutDue()).toBe(false);
    expect(r.segmentCount).toBe(2);
  });

  it("drops a whole old segment once the next one alone covers the window, never part of one", () => {
    const { r, clock } = ring();
    r.push(ev("s1"));
    r.push(ev("s1-click"));
    clock.t = WINDOW;
    r.push(ev("s2"), true);
    clock.t = WINDOW + 5_000;
    r.push(ev("s2-click"));
    // The cutoff (5 s) is before s2 began (30 s): s1 is still needed for the first 25 s of the window.
    expect(r.segmentCount).toBe(2);

    clock.t = 2 * WINDOW;
    r.trim();
    // Now s2 began exactly at the cutoff: it covers the window alone, and s1 goes in one piece.
    expect(r.drain()).toEqual([[ev("s2"), ev("s2-click")]]);
  });

  it("never holds more than its byte cap, dropping the oldest segments first", () => {
    const { r, clock } = ring(2_000);
    for (let n = 0; n < 50; n++) {
      clock.t = n * 1_000; // well inside the window: only the size bound can be acting
      r.push(ev(`e${n}`, 150), n % 5 === 0);
      expect(r.bytes).toBeLessThanOrEqual(2_000);
    }
    const kept = r.drain();
    expect(kept.length).toBeGreaterThan(0);
    // What is left is the newest capture, each segment starting at a checkout.
    const names = kept.flat().map((e) => (JSON.parse(e) as { name: string }).name);
    expect(names[names.length - 1]).toBe("e49");
    for (const segment of kept) expect(Number((JSON.parse(segment[0]) as { name: string }).name.slice(1)) % 5).toBe(0);
  });

  it("discards a segment over the cap on its own and keeps nothing until the next checkout", () => {
    const { r } = ring(1_000);
    r.push(ev("meta"));
    r.push(ev("snapshot", 100));
    r.push(ev("burst", 2_000));

    expect(r.bytes).toBe(0);
    expect(r.checkoutDue()).toBe(true);
    // Events with no snapshot before them could not be replayed: they are not kept.
    r.push(ev("orphan"));
    expect(r.size).toBe(0);

    r.push(ev("meta-2"), true);
    r.push(ev("snapshot-2"));
    expect(r.drain()).toEqual([[ev("meta-2"), ev("snapshot-2")]]);
  });

  it("stops asking for checkouts when the bare snapshot alone is over the cap", () => {
    const { r } = ring(1_000);
    r.push(ev("meta"));
    r.push(ev("snapshot", 2_000));

    expect(r.bytes).toBe(0);
    expect(r.overflowed).toBe(true);
    expect(r.checkoutDue()).toBe(false);
  });

  it("once anchored at the trigger keeps the lead-up while capture goes on, and asks for no more checkouts", () => {
    const { r, clock } = ring(100_000);
    r.push(ev("s1"));
    clock.t = WINDOW;
    r.push(ev("s2"), true);
    clock.t = WINDOW + 10_000;
    r.push(ev("lead-up"));
    r.anchorAt(clock.t);

    // Long after the trigger the window is still measured back from it, so nothing of the lead-up goes.
    clock.t = 10 * WINDOW;
    r.push(ev("after"));
    r.trim();
    expect(r.checkoutDue()).toBe(false);
    expect(r.drain()).toEqual([[ev("s1")], [ev("s2"), ev("lead-up"), ev("after")]]);
  });

  it("is still bounded by size once anchored", () => {
    const { r, clock } = ring(1_000);
    r.push(ev("meta"));
    r.anchorAt(0);
    for (let n = 0; n < 20; n++) {
      clock.t = n;
      r.push(ev(`after-${n}`, 100));
      expect(r.bytes).toBeLessThanOrEqual(1_000);
    }
  });
});
