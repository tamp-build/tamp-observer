import { describe, expect, it } from "vitest";
import { addMs, compareNanos, msToNanos, nanos, nanosBetween, nanosParam, nanosRange, nanosToMs } from "./nanos";

// TOBS-139. These values sit above 2^53 (9007199254740992), where a JS Number cannot hold every integer: it steps
// by 256 here, so Number("1796822528155327100") is 1796822528155326976. EDGE and PREV are 100 ns apart and collapse
// to that same Number, which is exactly how the logs tail re-sent a row and "load older" skipped one.
const EDGE = "1796822528155327100";
const PREV = "1796822528155327000";
const NEXT = "1796822528155327200";

describe("nanos", () => {
  it("keeps a decimal string above 2^53 exact", () => {
    expect(Number(EDGE)).toBe(Number(PREV)); // the bug: two distinct instants, one Number
    expect(BigInt(Number(EDGE))).toBe(1796822528155326976n);
    expect(nanos(EDGE)).toBe(1796822528155327100n);
    expect(nanos(EDGE) - nanos(PREV)).toBe(100n);
    expect(nanosParam(EDGE)).toBe(EDGE);
  });

  it("accepts the shapes an int64 arrives in and reads junk or absence as zero", () => {
    expect(nanos(42)).toBe(42n);
    expect(nanos(42.9)).toBe(42n);
    expect(nanos(7n)).toBe(7n);
    expect(nanos(" 12 ")).toBe(12n);
    expect(nanos("-5")).toBe(-5n);
    expect(nanos(null)).toBe(0n);
    expect(nanos(undefined)).toBe(0n);
    expect(nanos("1e18")).toBe(0n);
    expect(nanos(Number.NaN)).toBe(0n);
  });
});

describe("compareNanos", () => {
  it("orders instants 100 ns apart above 2^53", () => {
    expect(compareNanos(PREV, EDGE)).toBeLessThan(0);
    expect(Number(PREV) - Number(EDGE)).toBe(0); // what the old Number comparator saw
    expect(compareNanos(EDGE, NEXT)).toBeLessThan(0);
    expect(compareNanos(NEXT, EDGE)).toBeGreaterThan(0);
    expect(compareNanos(EDGE, 1796822528155327100n)).toBe(0);
    expect([NEXT, EDGE].sort(compareNanos)).toEqual([EDGE, NEXT]);
  });
});

describe("nanosBetween", () => {
  it("subtracts exactly before converting the gap", () => {
    expect(nanosBetween(EDGE, NEXT)).toBe(100);
    expect(nanosBetween(NEXT, EDGE)).toBe(-100);
    expect(nanosBetween(EDGE, "1796822528156327100")).toBe(1_000_000);
  });
});

describe("nanosRange", () => {
  it("finds the exact earliest and latest", () => {
    expect(nanosRange([NEXT, EDGE, "1796822528155327150"])).toEqual({ min: 1796822528155327100n, max: 1796822528155327200n });
    expect(nanosRange([])).toBeNull();
  });
});

describe("millisecond conversions", () => {
  it("goes from a millisecond clock to exact nanoseconds and back", () => {
    const ms = 1_796_822_528_155;
    expect(msToNanos(ms)).toBe("1796822528155000000");
    expect(nanosToMs(msToNanos(ms))).toBe(ms);
    expect(nanosToMs(EDGE)).toBe(1796822528155.327);
    expect(nanosToMs(1_500_000)).toBe(1.5);
    expect(nanosToMs(null)).toBe(0);
  });

  it("moves an instant by whole milliseconds without rounding it", () => {
    expect(addMs(EDGE, 60_000)).toBe("1796822588155327100");
    expect(addMs(EDGE, -600_000)).toBe("1796821928155327100");
  });
});
