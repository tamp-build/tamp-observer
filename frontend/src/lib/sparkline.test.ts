import { describe, expect, it } from "vitest";
import { sparkLayout } from "./sparkline";

// A 10 x 10 box with no inset, so x is the bucket index scaled to 10 and y is 10 at the minimum, 0 at the maximum.
const layout = (values: (number | null | undefined)[]) => sparkLayout(values, 10, 10, 0);

describe("sparkLayout", () => {
  it("draws a dense series as one line", () => {
    const l = layout([0, 1, 0.5]);
    expect(l.hasData).toBe(true);
    expect(l.lines).toEqual([{ points: "0.0,10.0 5.0,0.0 10.0,5.0", x0: 0, x1: 10 }]);
    expect(l.dots).toEqual([]);
  });

  it("leaves a gap for a bucket with no data instead of drawing a 0 (TOBS-155)", () => {
    const l = layout([1, 1, null, 1, 1]);
    expect(l.lines.map((x) => x.points)).toEqual(["0.0,0.0 2.5,0.0", "7.5,0.0 10.0,0.0"]);
    expect(l.dots).toEqual([]);
  });

  it("draws a lone bucket between gaps as a dot", () => {
    const l = layout([null, 1, null, 0.5, 0.5]);
    expect(l.dots).toEqual([{ x: 2.5, y: 0 }]);
    expect(l.lines.map((x) => x.points)).toEqual(["7.5,5.0 10.0,5.0"]);
  });

  it("draws real zeros when the series has gaps, since 0 then is a reading and not an absence", () => {
    const l = layout([0, null, 0]);
    expect(l.hasData).toBe(true);
    expect(l.dots).toEqual([
      { x: 0, y: 10 },
      { x: 10, y: 10 },
    ]);
  });

  it("treats non-finite values as gaps", () => {
    const l = layout([1, Number.NaN, 1, Number.POSITIVE_INFINITY]);
    expect(l.lines).toEqual([]);
    expect(l.dots.map((d) => d.x)).toEqual([0, 20 / 3]);
  });

  it("draws negative values, which are data, not an empty series", () => {
    expect(layout([-2, -1]).hasData).toBe(true);
  });

  it("reads all zeros, all gaps, or fewer than two buckets as no data", () => {
    expect(layout([0, 0, 0]).hasData).toBe(false);
    expect(layout([null, null]).hasData).toBe(false);
    expect(layout([5]).hasData).toBe(false);
    expect(sparkLayout(undefined, 10, 10, 0)).toEqual({ hasData: false, lines: [], dots: [] });
  });
});
